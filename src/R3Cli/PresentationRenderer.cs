using System.Text;
using System.Collections.Immutable;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace R3Cli;

internal sealed class PresentationRenderer(TextWriter writer, bool color)
{
    private readonly IAnsiConsole? _console = color ? AnsiConsole.Create(new()
    {
        Out = new AnsiConsoleOutput(writer),
        Ansi = AnsiSupport.Detect,
        ColorSystem = ColorSystemSupport.Detect,
        Interactive = InteractionSupport.No
    }) : null;

    internal void Write(ComponentDescription[] components)
    {
        if (components.Length == 0)
            return;

        var lines = components.SelectMany(ComponentLines).ToArray();
        if (_console is not null)
        {
            _console.Write(new ComposedOutput(lines));
        }
        else
        {
            foreach (var line in lines)
                writer.WriteLine(string.Concat(line.Select(part => part.Text)));
        }

        writer.Flush();
    }

    private static IEnumerable<Segment[]> ComponentLines(ComponentDescription component)
    {
        var fields = component.Fields.Fields;
        return component.Kind switch
        {
            "text" or "subtext" => InlineLines(Description.AsRecord(component)),
            "warning" or "success" => MessageLines(component.Kind, (PortableValue.Record)fields["body"]),
            "table" => TableLines(fields),
            _ => throw new ArgumentException($"Unsupported component kind '{component.Kind}'.")
        };
    }

    private static IEnumerable<Segment[]> InlineLines(PortableValue.Record inline)
    {
        foreach (var line in DisplayText(inline).Split('\n'))
            yield return [InlineSegment(inline, line)];
    }

    private static IEnumerable<Segment[]> MessageLines(string kind, PortableValue.Record body)
    {
        var indicator = kind == "warning" ? new Segment("! ", new Style(Color.Yellow))
            : new Segment("✓ ", new Style(Color.Green));
        bool first = true;
        foreach (var line in DisplayText(body).Split('\n'))
        {
            yield return [first ? indicator : Plain("  "), InlineSegment(body, line)];
            first = false;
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
            heading.Add(new(Pad(headers[index], widths[index], "center"), new Style(Color.Aqua)));
        }

        yield return [.. heading];
        yield return [new Segment(new string('─', widths.Sum() + 2 * (widths.Length - 1)), new Style(Color.Grey))];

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
        StringField(record, "kind") == "subtext" ? new Segment(text, new Style(Color.Grey)) : Plain(text);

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
