using Spectre.Console;
using Spectre.Console.Rendering;

namespace R3Cli.Rendering;

internal sealed partial class PresentationRenderer
{
    private static bool IsHelpSyntax(string kind) => kind is
        "option-name" or "argument-name" or "syntax-sequence" or "optional" or "repeated" or "alternatives";

    private IEnumerable<BlockItem> HelpItems(PortableValue.Record help, int depth, int indentation, int layoutWidth)
    {
        if (OptionalString(help, "description") is { Length: > 0 } prose)
        {
            var record = Description.AsRecord(new Text(prose).ToDescription());
            foreach (var row in InlineLines(record, layoutWidth - indentation))
                yield return AtIndent(row, indentation);
            yield return default;
        }

        foreach (var section in Records(help, "sections"))
            foreach (var item in BlockItems(section, depth, indentation, layoutWidth))
                yield return item;
    }

    private static bool ContainsBanner(PortableValue value) => value switch
    {
        PortableValue.Record record => OptionalString(record, "kind") == "banner" || record.Fields.Values.Any(ContainsBanner),
        PortableValue.Sequence sequence => sequence.Items.Any(ContainsBanner),
        _ => false
    };

    private IEnumerable<Segment[]> SyntaxRows(PortableValue.Record expression, int width) =>
        SplitLogical(SyntaxGlyphs(expression, width, 0))
            .SelectMany(line => StaticLineLayout.Wrap(line, configuration.TextAlignment, availableWidth: width));

    private List<StaticLineLayout.Glyph> SyntaxGlyphs(PortableValue.Record expression, int width, int prefix)
    {
        string kind = StringField(expression, "kind");
        switch (kind)
        {
            case "option-name":
                string name = EscapeDisplay(StringField(expression, "name"));
                string marker = name.Length == 1 ? "-" : "--";
                return AtomicAffix(marker, StaticLineLayout.Text(name, TokenStyle("accent.foreground"), width).ToList(),
                    "", width, TokenStyle("accent.foreground"));
            case "argument-name":
                return AtomicAffix("<", StaticLineLayout.Text(EscapeDisplay(StringField(expression, "name")),
                    TokenStyle("text.foreground"), width).ToList(), ">", width, SecondaryStyle);
            case "optional":
                return AtomicAffix("[", SyntaxGlyphs(SyntaxItem(expression), width, prefix + 1), "]", width, SecondaryStyle);
            case "repeated":
                return AtomicAffix("", SyntaxGlyphs(SyntaxItem(expression), width, prefix), "...", width, SecondaryStyle);
            case "inline":
                return ComposeInlineGlyphs(Records(expression, "items"), width, prefix);
            case "syntax-sequence":
            case "alternatives":
                var glyphs = new List<StaticLineLayout.Glyph>();
                string separator = kind == "alternatives" ? " | " : " ";
                bool first = true;
                foreach (var item in Records(expression, "items"))
                {
                    if (!first)
                    {
                        glyphs.AddRange(StaticLineLayout.Text(separator, SecondaryStyle, width));
                        prefix += separator.Length;
                    }

                    var child = SyntaxGlyphs(item, width, prefix);
                    glyphs.AddRange(child);
                    foreach (var glyph in child)
                        prefix = glyph.Text == "\n" ? 0 : prefix + glyph.Cells;
                    first = false;
                }
                return glyphs;
            case "text":
            case "subtext":
            case "colored-text":
            case "command":
                var textGlyphs = new List<StaticLineLayout.Glyph>();
                Style style = InlineStyle(expression);
                bool firstLine = true;
                foreach (string line in DisplayText(expression).Split('\n'))
                {
                    if (!firstLine)
                        textGlyphs.Add(new StaticLineLayout.Glyph("\n", Style.Plain, 0, false));
                    textGlyphs.AddRange(StaticLineLayout.Text(line, style, width));
                    firstLine = false;
                }
                return textGlyphs;
            case "tab-leader":
                return LeaderGlyphs(expression, prefix, width).ToList();
            case "spinner":
                return [SpinnerGlyph(expression, width)];
            default:
                throw new ArgumentException($"Unsupported usage item '{kind}'.");
        }
    }

    private static PortableValue.Record SyntaxItem(PortableValue.Record expression) =>
        (PortableValue.Record)expression.Fields["item"];

    private static List<StaticLineLayout.Glyph> AtomicAffix(string prefix, List<StaticLineLayout.Glyph> body,
        string suffix, int width, Style style)
    {
        var result = new List<StaticLineLayout.Glyph>();
        AppendDelimiter(prefix);
        result.AddRange(body);
        AppendDelimiter(suffix);
        if (result.Count == 0)
            return result;

        int complete = result.Sum(glyph => glyph.Cells);
        bool hasNewline = result.Any(glyph => glyph.Text == "\n");
        if (!hasNewline && complete <= width)
        {
            // The whole expression can move to a fresh row before we consider folding its pieces.
            for (int index = 0; index < result.Count; index++)
                result[index] = result[index] with { CanBreak = false, PreferredSpan = 0 };
            result[0] = result[0] with { PreferredSpan = complete };
        }
        else if (prefix.Length != 0)
        {
            int beginning = result.TakeWhile(glyph => glyph.Text != "\n" && !glyph.CanBreak).Sum(glyph => glyph.Cells);
            if (beginning <= width)
                result[0] = result[0] with { PreferredSpan = beginning };
        }

        return result;

        void AppendDelimiter(string delimiter)
        {
            int cells = Width(delimiter);
            if (cells > 0 && cells <= width)
                result.Add(new StaticLineLayout.Glyph(delimiter, style, cells, false));
            else
                result.AddRange(StaticLineLayout.Text(delimiter, style, width));
        }
    }

    private static IEnumerable<List<StaticLineLayout.Glyph>> SplitLogical(IEnumerable<StaticLineLayout.Glyph> glyphs)
    {
        var line = new List<StaticLineLayout.Glyph>();
        foreach (var glyph in glyphs)
        {
            if (glyph.Text == "\n")
            {
                yield return line;
                line = [];
            }
            else
            {
                line.Add(glyph);
            }
        }
        yield return line;
    }
}
