using System.Globalization;
using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace R3Cli.Rendering;

/// <summary>Composes presentation descriptions into validated rows and writes them to the selected destination.</summary>
/// <param name="writer">The destination used for plain text and styled output.</param>
/// <param name="console">The optional styling console associated with the writer.</param>
/// <param name="readWidth">The current destination width, or null when it cannot be measured.</param>
/// <param name="configuration">The layout, styling and character preferences for the session.</param>
/// <param name="applyOuterSpacing">Whether this renderer supplies the surrounding spacing for multiline replies.</param>
internal sealed partial class PresentationRenderer(
    TextWriter writer,
    IAnsiConsole? console,
    Func<int?> readWidth,
    OutputConfiguration configuration,
    bool applyOuterSpacing)
{
    private Style SecondaryStyle => TokenStyle("subtext.foreground");
    private bool UseAscii => configuration.Characters switch
    {
        "ascii" => true,
        "unicode" => false,
        _ => console?.Profile.Capabilities.Unicode == false
    };

    /// <summary>Creates a renderer with a fixed width and explicit spacing and output preferences.</summary>
    internal PresentationRenderer(
        TextWriter writer, IAnsiConsole? console, int width, OutputConfiguration configuration, bool applyOuterSpacing)
        : this(writer, console, () => width, configuration, applyOuterSpacing)
    {
    }

    /// <summary>Creates a renderer with a fixed width and without surrounding multiline spacing.</summary>
    internal PresentationRenderer(TextWriter writer, IAnsiConsole? console, int width)
        : this(writer, console, width, OutputConfiguration.Default, applyOuterSpacing: false)
    {
    }

    /// <summary>Creates a renderer using the reference width and an optional styling console.</summary>
    internal PresentationRenderer(TextWriter writer, IAnsiConsole? console)
        : this(writer, console, StaticLineLayout.ReferenceWidth)
    {
    }

    /// <summary>Creates a renderer that detects colour support when styling is requested.</summary>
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

    /// <summary>Writes a fresh response using the destination's current width and presentation settings.</summary>
    internal void Write(ComponentDescription[] components) => Write(components, isUpdate: false);

    /// <summary>Renders the supplied descriptions and applies spacing rules for fresh or replacement output.</summary>
    internal void Write(ComponentDescription[] components, bool isUpdate)
    {
        if (components.Length > 0)
            Write(Prepare(components, isUpdate));
    }

    /// <summary>Composes and validates a complete response before the session commits it or writes any rows.</summary>
    internal PreparedOutput Prepare(ComponentDescription[] components, bool isUpdate) =>
        Prepare(components, isUpdate, previewCapacity: null);

    /// <summary>Recompose an already validated animation, keeping one row of overflow to detect clipping.</summary>
    internal PreparedOutput PrepareFrame(ComponentDescription[] components, int? previewCapacity) =>
        Prepare(components, isUpdate: false, previewCapacity);

    private PreparedOutput Prepare(ComponentDescription[] components, bool isUpdate, int? previewCapacity)
    {
        int width = Math.Max(0, readWidth() ?? StaticLineLayout.ReferenceWidth);
        if (components.Length == 0 || width == 0)
            return new PreparedOutput([], width);

        // Only timer ticks may skip unchanged offscreen content. Placement changes and
        // final responses must validate every row before the session writes anything.
        var rows = ComposeRows(components.Select(Description.AsRecord), width);
        if (previewCapacity is { } limit)
            rows = rows.Take(limit + 1);
        var lines = rows.ToArray();
        if (lines.Length > 0 && UsesStyles
            && configuration.Background == "theme" && configuration.ThemeBackground is { } theme)
            lines = PaintRegion(lines, ParseRgb(theme));
        if (applyOuterSpacing && !isUpdate && configuration.MultilineSpacing && lines.Length > 1)
            lines = [[], .. lines, []];

        return new PreparedOutput(lines, width);
    }

    /// <summary>Emits prepared rows to the destination with styles when supported.</summary>
    internal void Write(PreparedOutput prepared)
    {
        if (prepared.Rows.Length == 0)
            return;

        using var mode = TerminalDestination.BeginWindowsWrite(writer);
        if (UsesStyles)
            console!.Write(new ComposedOutput(prepared.Rows, writer.NewLine));
        else
            foreach (var line in prepared.Rows)
                writer.WriteLine(line.Length switch
                {
                    0 => "",
                    1 => line[0].Text,
                    _ => string.Concat(line.Select(part => part.Text))
                });

        writer.Flush();
    }

    private bool UsesStyles => console is not null && configuration.Colour != "never";


    private static Segment[][] PaintRegion(Segment[][] rows, Color background)
    {
        int[] widths = rows.Select(RowWidth).ToArray();
        int width = widths.Max();
        return [.. rows.Select((row, index) =>
        {
            var filled = row.Select(part => part.Style.Background == Color.Default
                ? new Segment(part.Text, new Style(part.Style.Foreground, background, part.Style.Decoration))
                : part).ToList();
            int gap = width - widths[index];
            if (gap > 0)
                filled.Add(new Segment(new string(' ', gap), new Style(background: background)));
            return filled.ToArray();
        })];
    }


    private IEnumerable<Segment[]> LineRows(PortableValue.Record block, int width)
    {
        string alignment = OptionalString(block, "alignment") ?? configuration.TextAlignment;
        var glyphs = ComposeInlineGlyphs(Records(block, "items"), width);
        return glyphs.Count == 0 ? [] : SplitLogical(glyphs)
            .SelectMany(line => StaticLineLayout.Wrap(line, alignment, availableWidth: width));
    }

    private List<StaticLineLayout.Glyph> ComposeInlineGlyphs(
        IEnumerable<PortableValue.Record> items, int width, int prefix = 0)
    {
        var logical = new List<StaticLineLayout.Glyph>();
        var fragments = new List<Segment>();
        foreach (var item in FlattenInline(items))
        {
            string kind = StringField(item, "kind");
            switch (kind)
            {
                case var _ when IsTextInline(kind):
                    Style style = InlineStyle(item);
                    string[] chunks = DisplayText(item).Split('\n');
                    for (int index = 0; index < chunks.Length; index++)
                    {
                        if (index > 0)
                        {
                            FlushFragments();
                            logical.Add(new StaticLineLayout.Glyph("\n", Style.Plain, 0, false));
                            prefix = 0;
                        }

                        if (chunks[index].Length > 0)
                            fragments.Add(new Segment(chunks[index], style));
                    }
                    break;
                case "spinner":
                    FlushFragments();
                    var spinner = SpinnerGlyph(item, width);
                    logical.Add(spinner);
                    prefix += spinner.Cells;
                    break;
                case "tab-leader":
                    FlushFragments();
                    AppendGlyphs(LeaderGlyphs(item, prefix, width));
                    break;
                case var _ when IsHelpSyntax(kind):
                    FlushFragments();
                    foreach (var glyph in SyntaxGlyphs(item, width, prefix))
                    {
                        logical.Add(glyph);
                        prefix = glyph.Text == "\n" ? 0 : prefix + glyph.Cells;
                    }
                    break;
                default:
                    throw new ArgumentException($"Unsupported inline component kind '{kind}'.");
            }
        }

        FlushFragments();
        return logical;

        void FlushFragments()
        {
            AppendGlyphs(StaticLineLayout.Text(fragments, width));
            fragments.Clear();
        }

        void AppendGlyphs(IEnumerable<StaticLineLayout.Glyph> glyphs)
        {
            foreach (var glyph in glyphs)
            {
                logical.Add(glyph);
                prefix += glyph.Cells;
            }
        }
    }

    private static IEnumerable<PortableValue.Record> FlattenInline(IEnumerable<PortableValue.Record> items)
    {
        foreach (var item in items)
        {
            if (StringField(item, "kind") == "inline")
            {
                foreach (var child in FlattenInline(Records(item, "items")))
                    yield return child;
            }
            else
                yield return item;
        }
    }

    private IEnumerable<Segment[]> FieldRows(PortableValue.Record block, int width)
    {
        string label = StringField(block, "label");
        string text = StringField(block, "text");
        var logical = StaticLineLayout.Text(label, SecondaryStyle, width).ToList();
        var valueGlyphs = StaticLineLayout.Text(text, Style.Plain, width);
        if (block.Fields.TryGetValue("separator", out var separator))
        {
            valueGlyphs = valueGlyphs.ToArray();
            int prefix = logical.Sum(glyph => glyph.Cells);
            int firstSpan = valueGlyphs.TakeWhile(glyph => !glyph.CanBreak).Sum(glyph => glyph.Cells);
            int limit = Math.Max(0, width - firstSpan);
            logical.AddRange(LeaderGlyphs((PortableValue.Record)separator, prefix, limit));
        }
        else
        {
            logical.AddRange(StaticLineLayout.Text(": ", SecondaryStyle));
        }

        int valueStart = logical.Sum(glyph => glyph.Cells);
        logical.AddRange(valueGlyphs);
        int continuation = valueStart <= width / 2 ? valueStart : 0;
        return StaticLineLayout.Wrap(logical, "left", continuation, availableWidth: width);
    }

    private IEnumerable<StaticLineLayout.Glyph> LeaderGlyphs(
        PortableValue.Record leader, int prefix, int limit)
    {
        long target = ((PortableValue.Integer)leader.Fields["width"]).Value;
        int remaining = (int)Math.Min(target, limit) - prefix;
        if (remaining <= 0)
            return [new StaticLineLayout.Glyph(" ", SecondaryStyle, 1, false)];

        return StaticLineLayout.Fill(CharacterPattern(OptionalString(leader, "symbol") ?? " ", " "),
            remaining, SecondaryStyle, padRemainder: true);
    }

    private IEnumerable<Segment[]> RuleRows(string pattern, int width, string asciiFallback = "-")
    {
        var glyphs = StaticLineLayout.Fill(CharacterPattern(pattern, asciiFallback), width, SecondaryStyle, padRemainder: false);
        string rule = string.Concat(glyphs.Select(glyph => glyph.Text)).TrimEnd(' ');
        if (rule.Length > 0)
            yield return [new Segment(rule, SecondaryStyle)];
    }

    private static IEnumerable<PortableValue.Record> Records(PortableValue.Record record, string field) =>
        ((PortableValue.Sequence)record.Fields[field]).Items.Cast<PortableValue.Record>();

    private static string? OptionalString(PortableValue.Record record, string field) =>
        record.Fields.TryGetValue(field, out var value) ? ((PortableValue.Text)value).Value : null;

    private IEnumerable<Segment[]> InlineLines(PortableValue.Record inline, int width)
    {
        Style style = InlineStyle(inline);
        string text = DisplayText(inline);
        if (text.Length == 0)
            yield break;

        string alignment = OptionalString(inline, "alignment")
            ?? (StringField(inline, "kind") == "command" ? "left" : configuration.TextAlignment);
        foreach (var line in text.Split('\n'))
            foreach (var row in StaticLineLayout.Wrap(StaticLineLayout.Text(line, style, width).ToList(), alignment, availableWidth: width))
                yield return row;
    }

    private IEnumerable<Segment[]> MessageLines(string kind, PortableValue.Record body, int width)
    {
        var (unicode, ascii, token) = kind switch
        {
            "info" => ("•", "*", "accent.foreground"),
            "activity" => ("→", ">", "accent.foreground"),
            "success" => ("✓", "+", "success.symbol.foreground"),
            "warning" => ("!", "!", "warning.symbol.foreground"),
            "failure" => ("×", "x", "failure.symbol.foreground"),
            _ => throw new ArgumentException($"Unsupported message kind '{kind}'.")
        };

        string indicator = UseAscii ? ascii : unicode;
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

            var text = StaticLineLayout.Text(lines[index], bodyStyle, width).ToArray();
            if (index == 0)
            {
                // Initial whitespace belongs to the protected beginning of the message body.
                for (int offset = 0; offset < text.Length && text[offset].Text == " "; offset++)
                    text[offset] = text[offset] with { CanBreak = false };
            }
            glyphs.AddRange(text);

            foreach (var row in StaticLineLayout.Wrap(glyphs, "left", indent, index == 0 ? 0 : indent, width))
                yield return row;
        }
    }


    private static string DisplayText(PortableValue.Record inline) => EscapeDisplay(StringField(inline, "text"));

    private static bool IsTextInline(string kind) => kind is "text" or "subtext" or "colored-text" or "command";

    private static string EscapeDisplay(string value, bool keepTabs = false)
    {
        StringBuilder? display = null;
        int start = 0;
        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            string? replacement = character switch
            {
                '\n' => null,
                '\t' => keepTabs ? null : "\\t",
                '\r' when index + 1 < value.Length && value[index + 1] == '\n' => "",
                _ when TextValidation.IsUnsafeControl(character) =>
                    FormattableString.Invariant($"\\u{(int)character:X4}"),
                _ => null
            };
            if (replacement is null)
                continue;

            display ??= new StringBuilder(value.Length);
            display.Append(value, start, index - start).Append(replacement);
            start = index + 1;
        }

        return display?.Append(value, start, value.Length - start).ToString() ?? value;
    }

    private static string StringField(PortableValue.Record record, string key) =>
        ((PortableValue.Text)record.Fields[key]).Value;

    private Style InlineStyle(PortableValue.Record record, Style? inherited = null) =>
        StringField(record, "kind") switch
        {
            "text" => TokenStyle("text.foreground"),
            "subtext" => SecondaryStyle,
            "command" => TokenStyle("accent.foreground"),
            "colored-text" => ExplicitStyle((PortableValue.Record)record.Fields["colour"], inherited),
            _ => throw new ArgumentException("Expected a text component.")
        };

    private Style ExplicitStyle(PortableValue.Record choice, Style? inherited) =>
        StringField(choice, "mode") switch
        {
            "inherit" => inherited ?? TokenStyle("text.foreground"),
            "literal" => new Style(ParseRgb(StringField(choice, "value"))),
            "token" => TokenStyle(StringField(choice, "name")),
            _ => throw new ArgumentException("Unsupported colour choice.")
        };

    private static Color ParseRgb(string rgb)
    {
        if (rgb.Length != 7 || rgb[0] != '#'
            || !uint.TryParse(rgb.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint channels))
            throw new ArgumentException("A literal colour must use #RRGGBB.");

        return new Color((byte)(channels >> 16), (byte)(channels >> 8), (byte)channels);
    }

    private Color TokenColor(string name) => configuration.GetToken(name) switch
    {
        null => TerminalTokenColor(name),
        "terminal-default" => Color.Default,
        { } rgb => ParseRgb(rgb)
    };

    private static Color TerminalTokenColor(string name) => name switch
    {
        "title.foreground" => Color.Cyan,
        "accent.foreground" => Color.Blue,
        "success.symbol.foreground" => Color.Green,
        "warning.symbol.foreground" => Color.Yellow,
        "failure.symbol.foreground" => Color.Red,
        _ => Color.Default
    };

    private Style TokenStyle(string name) => new(TokenColor(name));

    private string CharacterPattern(string pattern, string asciiFallback) =>
        UseAscii && pattern.Any(character => !char.IsAscii(character)) ? asciiFallback : pattern;

    private static Segment Plain(string text) => new(text, Style.Plain);
    private static int Width(string text) => StaticLineLayout.Cells(text);
    private static int RowWidth(Segment[] row) => row.Sum(StaticLineLayout.Cells);

    private sealed class ComposedOutput(Segment[][] lines, string newline) : IRenderable
    {
        /// <summary>Measures the widest composed line within the requested width.</summary>
        public Measurement Measure(RenderOptions options, int maxWidth)
        {
            int width = lines.Max(RowWidth);
            return new Measurement(0, Math.Min(width, maxWidth));
        }

        /// <summary>Returns completed rows as Spectre segments with the destination's line break.</summary>
        public IEnumerable<Segment> Render(RenderOptions options, int maxWidth)
        {
            foreach (var line in lines)
            {
                foreach (var segment in line)
                    yield return segment;
                yield return new Segment(newline, Style.Plain);
            }
        }
    }
}

/// <summary>Stores a validated response together with the width used to compose it.</summary>
/// <param name="Rows">The ordered segment rows ready to write.</param>
/// <param name="Width">The destination width in cells measured during preparation.</param>
internal readonly record struct PreparedOutput(Segment[][] Rows, int Width);
