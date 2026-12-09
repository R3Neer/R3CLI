using Spectre.Console;
using Spectre.Console.Rendering;

namespace R3Cli.Rendering;

internal sealed partial class PresentationRenderer
{
    private Style TitleStyle => TokenStyle("title.foreground");

    private IEnumerable<Segment[]> ComposeRows(IEnumerable<PortableValue.Record> components, int layoutWidth) =>
        CollapseMargins(components.SelectMany(component => BlockItems(component, 0, 0, layoutWidth)));

    private static IEnumerable<Segment[]> CollapseMargins(IEnumerable<BlockItem> items)
    {
        bool hadContent = false;
        bool pendingGap = false;
        foreach (var item in items)
        {
            if (item.Row is null)
            {
                pendingGap = hadContent;
                continue;
            }

            // Explicit BlankLine stays separate from a pending automatic margin.
            if (item.Row.Length > 0)
            {
                if (pendingGap)
                    yield return [];
                pendingGap = false;
                hadContent = true;
            }
            yield return item.Row;
        }
    }

    private IEnumerable<BlockItem> BlockItems(
        PortableValue.Record component, int depth, int indentation, int layoutWidth)
    {
        string kind = StringField(component, "kind");
        if (kind == "view")
        {
            foreach (var child in Records(component, "children"))
                foreach (var item in BlockItems(child, depth, indentation, layoutWidth))
                    yield return item;
            yield break;
        }

        if (kind == "help")
        {
            foreach (var item in HelpItems(component, depth, indentation, layoutWidth))
                yield return item;
            yield break;
        }

        if (kind is "section" or "help-section")
        {
            if (kind == "help-section" && ContainsBanner(component))
                throw new ArgumentException("Help sections cannot contain a banner.");
            foreach (var item in SectionItems(component, depth, indentation, layoutWidth))
                yield return item;
            yield break;
        }

        int width = layoutWidth - indentation;
        var rows = kind switch
        {
            "text" or "subtext" or "colored-text" or "command" => InlineLines(component, width),
            "warning" or "success" or "info" or "activity" or "failure" =>
                MessageLines(kind, (PortableValue.Record)component.Fields["body"], width),
            "title" => TitleRows(StringField(component, "text"), width),
            "banner" => BannerRows(component, width),
            "literal-block" => LiteralRows(component, width),
            "diagnostic" => DiagnosticRows(component, width),
            "spinner" => SpinnerRows(component, width),
            "progress-bar" => ProgressBarRows(component, width),
            "progress-display" or "activity-display" => TaskRows(component, width),
            "stages-display" => StagesRows(component, width, depth),
            "table" => TableLines(component, width),
            "tree" => TreeLines(component, width),
            "line" or "inline" => LineRows(component, width),
            "tab-leader" => StaticLineLayout.Wrap(
                LeaderGlyphs(component, 0, width).ToList(), "left", availableWidth: width),
            "blank-line" => (IEnumerable<Segment[]>)[[]],
            "field" => FieldRows(component, width),
            _ when IsHelpSyntax(kind) => SyntaxRows(component, width),
            "separator" => RuleRows(OptionalString(component, "symbol") ?? "─", width),
            _ => throw new ArgumentException($"Unsupported component kind '{kind}'.")
        };

        bool hadRows = false;
        foreach (var row in rows)
        {
            hadRows = true;
            yield return AtIndent(row, indentation);
        }

        if (hadRows && kind is ("banner" or "literal-block" or "diagnostic" or "table" or "tree" or "progress-bar" or "progress-display" or "activity-display" or "stages-display"))
            yield return default;
    }

    private IEnumerable<BlockItem> SectionItems(
        PortableValue.Record section, int depth, int indentation, int layoutWidth)
    {
        if (depth > 0)
            yield return default;

        int width = layoutWidth - indentation;
        string? count = section.Fields.TryGetValue("count", out var value) && value is PortableValue.Integer number
            ? FormattableString.Invariant($"{number.Value}. ") : null;
        var title = TitleRows(StringField(section, "title"), width, count).ToArray();
        foreach (var row in title)
            yield return AtIndent(row, indentation);

        var children = Records(section, "children").ToArray();
        string pattern = depth switch
        {
            0 when children.Any(ContainsSection) => "═",
            0 or 1 => "─",
            _ => "-"
        };
        foreach (var row in RuleRows(pattern, HeadingRuleWidth(title, width), pattern == "═" ? "=" : "-"))
            yield return AtIndent(row, indentation);

        int childIndent = Math.Min(indentation + 2, Math.Max(0, layoutWidth - 8));
        foreach (var child in children)
            foreach (var item in BlockItems(child, depth + 1, childIndent, layoutWidth))
                yield return item;

        yield return default;
    }

    private static bool ContainsSection(PortableValue.Record record) =>
        StringField(record, "kind") switch
        {
            "section" or "help-section" => true,
            "help" => Records(record, "sections").Any(),
            "view" => Records(record, "children").Any(ContainsSection),
            _ => false
        };

    private IEnumerable<Segment[]> TitleRows(string title, int width, string? counter = null)
    {
        if (title.Length == 0 && counter is null)
            return [];

        var content = new List<Segment>();
        if (counter is not null)
            content.Add(new Segment(counter, SecondaryStyle));
        content.Add(new Segment(EscapeDisplay(title), TitleStyle));

        return StaticLineLayout.Wrap(StaticLineLayout.Text(content, width).ToList(), "left", availableWidth: width);
    }

    private IEnumerable<Segment[]> BannerRows(PortableValue.Record banner, int width)
    {
        string pattern = OptionalString(banner, "symbol") ?? "=";
        var title = TitleRows(StringField(banner, "title"), width).ToArray();
        var rule = RuleRows(pattern, HeadingRuleWidth(title, width), asciiFallback: "=").ToArray();
        foreach (var row in rule)
            yield return row;
        foreach (var row in title)
            yield return row;
        foreach (var row in rule)
            yield return row;
    }

    private static int HeadingRuleWidth(Segment[][] title, int availableWidth) =>
        Math.Min(availableWidth, 4 + title.Select(row => row.Sum(part => part.CellCount())).DefaultIfEmpty().Max());

    private IEnumerable<Segment[]> LiteralRows(PortableValue.Record block, int width)
    {
        Color background = TokenColor("literal-block.background");
        var style = new Style(TokenColor("text.foreground"), background);
        var paddingStyle = new Style(background: background);
        int padding = Math.Min(1, (width - 1) / 2);
        int innerWidth = width - 2 * padding;
        string content = EscapeDisplay(StringField(block, "content"), keepTabs: true);
        var rows = new List<Segment[]>();
        foreach (var line in content.Split('\n'))
            rows.AddRange(StaticLineLayout.Wrap(LiteralGlyphs(line, style, innerWidth), "left",
                availableWidth: innerWidth));

        int widest = rows.Max(row => row.Sum(part => part.CellCount()));
        foreach (var row in rows)
        {
            int remainder = widest - row.Sum(part => part.CellCount());
            yield return [new Segment(new string(' ', padding), paddingStyle), .. row,
                new Segment(new string(' ', padding + remainder), paddingStyle)];
        }
    }

    private static List<StaticLineLayout.Glyph> LiteralGlyphs(string line, Style style, int width)
    {
        var result = new List<StaticLineLayout.Glyph>();
        string[] chunks = line.Split('\t');
        int position = 0;
        for (int index = 0; index < chunks.Length; index++)
        {
            if (index > 0)
            {
                int spaces = 4 - (position % 4);
                for (int cell = 0; cell < spaces; cell++)
                    result.Add(new StaticLineLayout.Glyph(" ", style, 1, false));
                position += spaces;
            }

            foreach (var glyph in StaticLineLayout.Text(chunks[index], style, width))
            {
                result.Add(glyph with { CanBreak = false });
                position += glyph.Cells;
            }
        }
        return result;
    }

    private IEnumerable<Segment[]> DiagnosticRows(PortableValue.Record diagnostic, int width)
    {
        string level = StringField(diagnostic, "level");
        var summary = Description.AsRecord(new Text(StringField(diagnostic, "message")).ToDescription());
        foreach (var row in MessageLines(level == "error" ? "failure" : level, summary, width))
            yield return row;

        foreach (var row in DiagnosticDetailRows($"[{StringField(diagnostic, "code")}]", width))
            yield return row;

        if (OptionalString(diagnostic, "details") is { } details)
        {
            var lines = EscapeDisplay(details).Split('\n');
            for (int index = 0; index < lines.Length; index++)
                foreach (var row in DiagnosticDetailRows((index == 0 ? "Details: " : "") + lines[index], width))
                    yield return row;
        }

        if (diagnostic.Fields.TryGetValue("recovery", out var value) && value is PortableValue.Record recovery)
        {
            var recoveryText = new Segment(DisplayText(recovery), InlineStyle(recovery));
            foreach (var row in DiagnosticDetailRows("Try: ", width, recoveryText))
                yield return row;
        }
    }

    private IEnumerable<Segment[]> DiagnosticDetailRows(string line, int width, Segment? suffix = null)
    {
        int indentation = Math.Min(2, width - 1);
        var prefix = new Segment(line, SecondaryStyle);
        var glyphs = suffix is null
            ? StaticLineLayout.Text([prefix], width).ToList()
            : StaticLineLayout.Text([prefix, suffix], width).ToList();
        return StaticLineLayout.Wrap(glyphs, "left", indentation, indentation, width);
    }

    private static BlockItem AtIndent(Segment[] row, int indentation) =>
        new(indentation > 0 && row.Length > 0 ? [Plain(new string(' ', indentation)), .. row] : row);

    private readonly record struct BlockItem(Segment[]? Row);
}
