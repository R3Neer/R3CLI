using System.Globalization;
using System.Text;
using System.Collections.Immutable;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace R3Cli;

internal sealed class PresentationRenderer(TextWriter writer, IAnsiConsole? console)
{
    private static readonly Style SecondaryStyle = TokenStyle("subtext.foreground");

    internal PresentationRenderer(TextWriter writer, bool color)
        : this(writer, color ? AnsiConsole.Create(new()
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.Detect,
            ColorSystem = ColorSystemSupport.Detect,
            Interactive = InteractionSupport.No
        }) : null)
    {
    }

    internal void Write(ComponentDescription[] components)
    {
        if (components.Length == 0)
            return;

        var lines = components.Select(Description.AsRecord).SelectMany(ComponentLines).ToArray();
        if (lines.Length == 0)
            return;
        if (console is not null)
        {
            console.Write(new ComposedOutput(lines));
        }
        else
        {
            foreach (var line in lines)
                writer.WriteLine(string.Concat(line.Select(part => part.Text)));
        }

        writer.Flush();
    }

    private static IEnumerable<Segment[]> ComponentLines(PortableValue.Record component)
    {
        var fields = component.Fields;
        string kind = StringField(component, "kind");
        return kind switch
        {
            "text" or "subtext" or "colored-text" or "command" => InlineLines(component),
            "warning" or "success" or "info" or "activity" or "failure" =>
                MessageLines(kind, (PortableValue.Record)fields["body"]),
            "table" => TableLines(fields),
            "view" => Records(component, "children").SelectMany(ComponentLines),
            "line" => LineRows(component),
            "tab-leader" => StaticLineLayout.Wrap(
                LeaderGlyphs(component, 0, StaticLineLayout.ReferenceWidth).ToList(), "left"),
            "blank-line" => [[]],
            "field" => FieldRows(component),
            "separator" => SeparatorRows(component),
            _ => throw new ArgumentException($"Unsupported component kind '{kind}'.")
        };
    }

    private static IEnumerable<Segment[]> LineRows(PortableValue.Record block)
    {
        var logical = new List<StaticLineLayout.Glyph>();
        var fragments = new List<Segment>();
        string alignment = OptionalString(block, "alignment") ?? "left";
        int prefix = 0;
        bool hadBreak = false;
        foreach (var item in Records(block, "items"))
        {
            switch (StringField(item, "kind"))
            {
                case "text":
                case "subtext":
                case "colored-text":
                case "command":
                    Style style = InlineStyle(item);
                    string[] chunks = DisplayText(item).Split('\n');
                    for (int index = 0; index < chunks.Length; index++)
                    {
                        if (index > 0)
                        {
                            FlushFragments();
                            foreach (var row in StaticLineLayout.Wrap(logical, alignment))
                                yield return row;
                            logical.Clear();
                            prefix = 0;
                            hadBreak = true;
                        }

                        if (chunks[index].Length > 0)
                            fragments.Add(new Segment(chunks[index], style));
                    }
                    break;
                case "tab-leader":
                    FlushFragments();
                    var leader = LeaderGlyphs(item, prefix, StaticLineLayout.ReferenceWidth).ToArray();
                    logical.AddRange(leader);
                    prefix += leader.Sum(glyph => glyph.Cells);
                    break;
                default:
                    throw new ArgumentException($"Unsupported inline component kind '{StringField(item, "kind")}'.");
            }
        }

        FlushFragments();
        if (logical.Count > 0 || hadBreak)
            foreach (var row in StaticLineLayout.Wrap(logical, alignment))
                yield return row;

        void FlushFragments()
        {
            var glyphs = StaticLineLayout.Text(fragments).ToArray();
            logical.AddRange(glyphs);
            prefix += glyphs.Sum(glyph => glyph.Cells);
            fragments.Clear();
        }
    }

    private static IEnumerable<Segment[]> FieldRows(PortableValue.Record block)
    {
        string label = StringField(block, "label");
        string text = StringField(block, "text");
        var logical = StaticLineLayout.Text(label, SecondaryStyle).ToList();
        int prefix = logical.Sum(glyph => glyph.Cells);
        if (block.Fields.TryGetValue("separator", out var separator))
        {
            var valueGlyphs = StaticLineLayout.Text(text, Style.Plain).ToArray();
            int firstSpan = valueGlyphs.TakeWhile(glyph => !glyph.CanBreak).Sum(glyph => glyph.Cells);
            int limit = Math.Max(0, StaticLineLayout.ReferenceWidth - firstSpan);
            logical.AddRange(LeaderGlyphs((PortableValue.Record)separator, prefix, limit));
        }
        else
        {
            logical.AddRange(StaticLineLayout.Text(": ", SecondaryStyle));
        }

        int valueStart = logical.Sum(glyph => glyph.Cells);
        logical.AddRange(StaticLineLayout.Text(text, Style.Plain));
        int continuation = valueStart <= StaticLineLayout.ReferenceWidth / 2 ? valueStart : 0;
        return StaticLineLayout.Wrap(logical, "left", continuation);
    }

    private static IEnumerable<StaticLineLayout.Glyph> LeaderGlyphs(
        PortableValue.Record leader, int prefix, int limit)
    {
        long target = ((PortableValue.Integer)leader.Fields["width"]).Value;
        int remaining = (int)Math.Min(target, limit) - prefix;
        if (remaining <= 0)
            return [new StaticLineLayout.Glyph(" ", SecondaryStyle, 1, false)];

        return StaticLineLayout.Fill(OptionalString(leader, "symbol") ?? " ",
            remaining, SecondaryStyle, padRemainder: true);
    }

    private static IEnumerable<Segment[]> SeparatorRows(PortableValue.Record separator)
    {
        string pattern = OptionalString(separator, "symbol") ?? "─";
        var glyphs = StaticLineLayout.Fill(pattern, StaticLineLayout.ReferenceWidth, SecondaryStyle, padRemainder: false);
        string rule = string.Concat(glyphs.Select(glyph => glyph.Text)).TrimEnd(' ');
        if (rule.Length > 0)
            yield return [new Segment(rule, SecondaryStyle)];
    }

    private static IEnumerable<PortableValue.Record> Records(PortableValue.Record record, string field) =>
        ((PortableValue.Sequence)record.Fields[field]).Items.Cast<PortableValue.Record>();

    private static string? OptionalString(PortableValue.Record record, string field) =>
        record.Fields.TryGetValue(field, out var value) ? ((PortableValue.Text)value).Value : null;

    private static IEnumerable<Segment[]> InlineLines(PortableValue.Record inline)
    {
        Style style = InlineStyle(inline);
        string text = DisplayText(inline);
        if (text.Length == 0)
            yield break;

        string alignment = OptionalString(inline, "alignment") ?? "left";
        foreach (var line in text.Split('\n'))
            foreach (var row in StaticLineLayout.Wrap(StaticLineLayout.Text(line, style).ToList(), alignment))
                yield return row;
    }

    private static IEnumerable<Segment[]> MessageLines(string kind, PortableValue.Record body)
    {
        var (indicator, token) = kind switch
        {
            "info" => ("•", "accent.foreground"),
            "activity" => ("→", "accent.foreground"),
            "success" => ("✓", "success.symbol.foreground"),
            "warning" => ("!", "warning.symbol.foreground"),
            "failure" => ("×", "failure.symbol.foreground"),
            _ => throw new ArgumentException($"Unsupported message kind '{kind}'.")
        };

        Style indicatorStyle = TokenStyle(token);
        Style bodyStyle = InlineStyle(body, indicatorStyle);
        int indent = Width(indicator) + 1;
        string[] lines = DisplayText(body).Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            var glyphs = new List<StaticLineLayout.Glyph>();
            if (index == 0)
            {
                glyphs.Add(new StaticLineLayout.Glyph(indicator, indicatorStyle, indent - 1, false));
                if (lines[index].Length > 0)
                    glyphs.Add(new StaticLineLayout.Glyph(" ", Style.Plain, 1, false));
            }

            var text = StaticLineLayout.Text(lines[index], bodyStyle).ToArray();
            if (index == 0)
            {
                // Initial whitespace belongs to the protected beginning of the message body.
                for (int offset = 0; offset < text.Length && text[offset].Text == " "; offset++)
                    text[offset] = text[offset] with { CanBreak = false };
            }
            glyphs.AddRange(text);

            foreach (var row in StaticLineLayout.Wrap(glyphs, "left", indent, index == 0 ? 0 : indent))
                yield return row;
        }
    }


    private static IEnumerable<Segment[]> TableLines(ImmutableDictionary<string, PortableValue> fields)
    {
        var columns = ((PortableValue.Sequence)fields["columns"]).Items.Cast<PortableValue.Record>().ToArray();
        var rows = ((PortableValue.Sequence)fields["rows"]).Items.Cast<PortableValue.Sequence>()
            .Select(row => row.Items.Cast<PortableValue.Record>().ToArray()).ToArray();
        var headers = columns.Select(column => StringField(column, "header")).ToArray();
        var widths = headers.Select((header, index) => Math.Max(Width(header),
            rows.Max(row => DisplayText(row[index]).Split('\n').Max(Width)))).ToArray();

        var heading = new List<Segment>();
        for (int index = 0; index < headers.Length; index++)
        {
            if (index > 0) heading.Add(Plain("  "));
            heading.Add(new(Pad(headers[index], widths[index], "center"), SecondaryStyle));
        }

        yield return [.. heading];
        yield return [new Segment(new string('─', widths.Sum() + 2 * (widths.Length - 1)), SecondaryStyle)];

        foreach (var row in rows)
        {
            var cells = row.Select(cell => DisplayText(cell).Split('\n')).ToArray();
            for (int line = 0; line < cells.Max(cell => cell.Length); line++)
            {
                var layout = new List<Segment>();
                for (int index = 0; index < row.Length; index++)
                {
                    if (index > 0) layout.Add(Plain("  "));
                    string text = line < cells[index].Length ? cells[index][line] : "";
                    layout.Add(InlineSegment(row[index], Pad(text, widths[index], StringField(columns[index], "alignment"))));
                }
                yield return [.. layout];
            }
        }

        yield return [];
    }

    private static string DisplayText(PortableValue.Record inline)
    {
        string text = StringField(inline, "text").Replace("\r\n", "\n");
        var display = new StringBuilder(text.Length);
        foreach (char character in text)
        {
            if (character == '\t')
                display.Append("\\t");
            else if (character != '\n' && TextValidation.IsUnsafeControl(character))
                display.Append(FormattableString.Invariant($"\\u{(int)character:X4}"));
            else
                display.Append(character);
        }
        return display.ToString();
    }

    private static string StringField(PortableValue.Record record, string key) =>
        ((PortableValue.Text)record.Fields[key]).Value;

    private static Segment InlineSegment(PortableValue.Record record, string text) =>
        new(text, InlineStyle(record));

    private static Style InlineStyle(PortableValue.Record record, Style? inherited = null) =>
        StringField(record, "kind") switch
        {
            "text" => TokenStyle("text.foreground"),
            "subtext" => SecondaryStyle,
            "command" => TokenStyle("accent.foreground"),
            "colored-text" => ExplicitStyle((PortableValue.Record)record.Fields["colour"], inherited),
            _ => throw new ArgumentException("Expected a text component.")
        };

    private static Style ExplicitStyle(PortableValue.Record choice, Style? inherited) =>
        StringField(choice, "mode") switch
        {
            "inherit" => inherited ?? TokenStyle("text.foreground"),
            "literal" => ParseRgb(StringField(choice, "value")),
            "token" => TokenStyle(StringField(choice, "name")),
            _ => throw new ArgumentException("Unsupported colour choice.")
        };

    private static Style ParseRgb(string rgb)
    {
        if (rgb.Length != 7 || rgb[0] != '#'
            || !uint.TryParse(rgb.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint channels))
            throw new ArgumentException("A literal colour must use #RRGGBB.");

        return new Style(new Color((byte)(channels >> 16), (byte)(channels >> 8), (byte)channels));
    }

    private static Style TokenStyle(string name) => name switch
    {
        "text.foreground" or "subtext.foreground" or "title.foreground" or "accent.foreground"
            or "success.symbol.foreground" or "warning.symbol.foreground" or "failure.symbol.foreground"
            or "literal-block.background" => Style.Plain,
        _ => throw new ArgumentException($"Unknown colour token '{name}'.")
    };

    private static Segment Plain(string text) => new(text, Style.Plain);
    private static int Width(string text) => Plain(text).CellCount();

    private static string Pad(string value, int width, string alignment)
    {
        int padding = width - Width(value);
        int start = alignment switch { "center" => padding / 2, "right" => padding, _ => 0 };
        return new string(' ', start) + value + new string(' ', padding - start);
    }

    private sealed class ComposedOutput(Segment[][] lines) : IRenderable
    {
        public Measurement Measure(RenderOptions options, int maxWidth)
        {
            int width = lines.Max(line => line.Sum(segment => segment.CellCount()));
            return new Measurement(0, Math.Min(width, maxWidth));
        }

        public IEnumerable<Segment> Render(RenderOptions options, int maxWidth)
        {
            foreach (var line in lines)
            {
                foreach (var segment in line)
                    yield return segment;
                yield return Segment.LineBreak;
            }
        }
    }
}
