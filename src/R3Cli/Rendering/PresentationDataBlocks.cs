using Spectre.Console;
using Spectre.Console.Rendering;
using R3Cli.Configuration;

namespace R3Cli.Rendering;

internal sealed partial class PresentationRenderer
{
    private const int TableGap = 2;

    private IEnumerable<Segment[]> TableLines(PortableValue.Record table, int width)
    {
        var columns = Records(table, "columns").ToArray();
        if (columns.Length == 0)
            yield break;

        var rows = ((PortableValue.Sequence)table.Fields["rows"]).Items.Cast<PortableValue.Sequence>()
            .Select(row => row.Items.Cast<PortableValue.Record>().Select(cell => ReadTableCell(cell, width)).ToArray()).ToArray();
        var headers = columns.Select(column =>
            new DisplayCell([EscapeDisplay(StringField(column, "header"))], SecondaryStyle)).ToArray();
        var natural = headers.Select((header, index) => Math.Max(header.NaturalWidth,
            rows.Max(row => row[index].NaturalWidth))).ToArray();

        int[]? widths = TableWidths(natural, width);
        if (widths is null)
        {
            foreach (var row in VerticalTableRows(headers, rows, width))
                yield return row;
            yield break;
        }

        string[] headerAlignment = Enumerable.Repeat(configuration.HeaderAlignment, columns.Length).ToArray();
        foreach (var row in ComposeTableRow(headers, widths, headerAlignment))
            yield return row;

        int ruleWidth = widths.Sum() + TableGap * (columns.Length - 1);
        foreach (var rule in RuleRows("─", ruleWidth))
            yield return rule;

        string[] alignment = columns.Select(TableAlignment).ToArray();
        foreach (var record in rows)
            foreach (var row in ComposeTableRow(record, widths, alignment))
                yield return row;
    }

    private static int[]? TableWidths(int[] natural, int width)
    {
        int[] widths = [.. natural.Select(value => Math.Min(value, 8))];
        long required = widths.Sum(value => (long)value) + (long)TableGap * (natural.Length - 1);
        if (required > width)
            return null;

        int remaining = width - (int)required;
        while (remaining > 0)
        {
            int before = remaining;
            for (int index = 0; index < widths.Length && remaining > 0; index++)
            {
                if (widths[index] < natural[index])
                {
                    widths[index]++;
                    remaining--;
                }
            }

            if (remaining == before)
                break;
        }

        return widths;
    }

    private string TableAlignment(PortableValue.Record column)
    {
        string alignment = StringField(column, "alignment");
        if (alignment == "auto")
            return configuration.AlignmentFor(TableColumnAlignment.For(column));
        return alignment;
    }

    private IEnumerable<Segment[]> ComposeTableRow(DisplayCell[] cells, int[] widths, string[] alignments)
    {
        var wrapped = cells.Select((cell, index) => cell.LogicalLines(widths[index], LeaderGlyphs).SelectMany(line =>
            StaticLineLayout.Wrap(line, "left", availableWidth: widths[index])).ToArray()).ToArray();

        int height = wrapped.Max(lines => lines.Length);
        var gap = Plain(new string(' ', TableGap));
        for (int index = 0; index < height; index++)
        {
            var row = new List<Segment>();
            for (int column = 0; column < wrapped.Length; column++)
            {
                if (column > 0)
                    row.Add(gap);

                var lines = wrapped[column];
                Segment[] segments = index < lines.Length ? lines[index] : [];
                int slack = widths[column] - RowWidth(segments);
                int left = alignments[column] switch
                {
                    "center" => slack / 2,
                    "right" => slack,
                    _ => 0
                };

                if (left > 0)
                    row.Add(Plain(new string(' ', left)));
                row.AddRange(segments);
                int right = slack - left;
                if (right > 0)
                    row.Add(Plain(new string(' ', right)));
            }

            yield return [.. row];
        }
    }

    private IEnumerable<Segment[]> VerticalTableRows(DisplayCell[] headers, DisplayCell[][] records, int width)
    {
        for (int index = 0; index < records.Length; index++)
        {
            if (index > 0)
                yield return [];

            var record = records[index];
            for (int column = 0; column < headers.Length; column++)
            {
                string label = headers[column].Lines[0] + ": ";
                int prefixWidth = Width(label);
                int indentation = prefixWidth <= width / 2 ? prefixWidth : 0;

                var cell = record[column];
                int cellWidth = cell.Leader is null ? width : Math.Max(1, width - prefixWidth);
                bool first = true;
                foreach (var glyphs in cell.LogicalLines(cellWidth, LeaderGlyphs))
                {
                    if (first)
                        glyphs.InsertRange(0, StaticLineLayout.Text(label, SecondaryStyle, width));

                    foreach (var row in StaticLineLayout.Wrap(glyphs, "left",
                        indentation, first ? 0 : indentation, width))
                        yield return row;
                    first = false;
                }
            }
        }
    }

    private DisplayCell ReadTableCell(PortableValue.Record cell, int width) => StringField(cell, "kind") switch
    {
        "tab-leader" => new([], SecondaryStyle, cell),
        "spinner" => SpinnerCell(cell, width),
        "inline" => ComposedCell(available => ComposeInlineGlyphs(Records(cell, "items"), available), width),
        var kind when IsHelpSyntax(kind) => ComposedCell(available => SyntaxGlyphs(cell, available, 0), width),
        "text" or "subtext" or "colored-text" or "command" => new(DisplayText(cell).Split('\n'), InlineStyle(cell)),
        _ => throw new ArgumentException("Expected static inline table cell content.")
    };

    private DisplayCell SpinnerCell(PortableValue.Record cell, int width)
    {
        var glyph = SpinnerGlyph(cell, width);
        return new DisplayCell([glyph.Text], glyph.Style);
    }

    private static DisplayCell ComposedCell(Func<int, List<StaticLineLayout.Glyph>> compose, int width)
    {
        int natural = SplitLogical(compose(width)).Max(line => line.Sum(glyph => glyph.Cells));
        return new DisplayCell([], Style.Plain, ComposedWidth: natural,
            Compose: available => SplitLogical(compose(available)));
    }

    private readonly record struct DisplayCell(string[] Lines, Style Style, PortableValue.Record? Leader = null, int? ComposedWidth = null,
        Func<int, IEnumerable<List<StaticLineLayout.Glyph>>>? Compose = null)
    {
        /// <summary>Gets the unwrapped cell width from its glyphs, fill pattern or widest text line.</summary>
        internal int NaturalWidth => ComposedWidth ?? (Leader is null ? Lines.Max(Width)
            : (int)Math.Max(1, ((PortableValue.Integer)Leader.Fields["width"]).Value));

        /// <summary>Projects cell content into logical glyph lines for the available width.</summary>
        internal IEnumerable<List<StaticLineLayout.Glyph>> LogicalLines(int width, Func<PortableValue.Record, int, int, IEnumerable<StaticLineLayout.Glyph>> leaderGlyphs)
        {
            if (Compose is not null)
            {
                foreach (var logical in Compose(width))
                    yield return logical;
                yield break;
            }

            if (Leader is not null)
            {
                yield return leaderGlyphs(Leader, 0, width).ToList();
                yield break;
            }

            foreach (var line in Lines)
                yield return StaticLineLayout.Text(line, Style, width).ToList();
        }
    }


    private IEnumerable<Segment[]> TreeLines(PortableValue.Record tree, int width)
    {
        var nodes = FlattenTree((PortableValue.Record)tree.Fields["root"], 0, true, []).ToArray();
        int branch = TreeBranchWidth(nodes, width);
        foreach (var node in nodes)
        {
            int nodeWidth = width - branch * node.Depth;
            var rows = LineRows(node.Line, nodeWidth).DefaultIfEmpty([]);
            if (node.Depth == 0 || branch == 0)
            {
                foreach (var row in rows)
                    yield return row;
                continue;
            }

            string vertical = (UseAscii ? "|" : "│") + new string(' ', branch - 1);
            string blank = new(' ', branch);
            string ancestor = string.Concat(node.Ancestors.Select(follows => follows ? vertical : blank));
            string junction = (UseAscii ? (node.Last ? "\x60" : "+") : node.Last ? "└" : "├")
                + new string(UseAscii ? '-' : '─', branch - 2) + " ";
            bool first = true;
            foreach (var row in rows)
            {
                string prefix = ancestor + (first ? junction : node.Last ? blank : vertical);
                yield return [new Segment(prefix, SecondaryStyle), .. row];
                first = false;
            }
        }
    }

    private int TreeBranchWidth(TreeVisualNode[] nodes, int width)
    {
        int branch = 4;
        foreach (var node in nodes)
        {
            if (node.Depth == 0)
                continue;

            int drawable = FirstDrawableWidth(node.Line, width);
            if ((long)node.Depth * 2 + drawable > width)
                return 0;
            if ((long)node.Depth * 4 + drawable > width)
                branch = 2;
        }

        return branch;
    }

    private int FirstDrawableWidth(PortableValue.Record line, int width)
    {
        var fragments = new List<Segment>();
        foreach (var item in FlattenInline(Records(line, "items")))
        {
            string kind = StringField(item, "kind");
            if (IsTextInline(kind))
            {
                fragments.Add(Plain(DisplayText(item)));
                continue;
            }

            if (FirstVisible(StaticLineLayout.Text(fragments, int.MaxValue)) is int cells)
                return cells;
            fragments.Clear();
            if (kind == "tab-leader")
                continue;
            if (kind == "spinner")
                return SpinnerGlyph(item, int.MaxValue).Cells;
            if (FirstVisible(SyntaxGlyphs(item, width, 0)) is int syntaxCells)
                return syntaxCells;
        }

        return FirstVisible(StaticLineLayout.Text(fragments, int.MaxValue)) ?? 1;

        static int? FirstVisible(IEnumerable<StaticLineLayout.Glyph> glyphs)
        {
            foreach (var glyph in glyphs)
                if (glyph.Cells > 0 && !string.IsNullOrWhiteSpace(glyph.Text))
                    return glyph.Cells;
            return null;
        }
    }

    private static IEnumerable<TreeVisualNode> FlattenTree(
        PortableValue.Record node, int depth, bool last, bool[] ancestors)
    {
        yield return new TreeVisualNode((PortableValue.Record)node.Fields["line"], depth, last, ancestors);
        var children = Records(node, "children").ToArray();
        bool[] childAncestors = depth == 0 ? [] : [.. ancestors, !last];
        for (int index = 0; index < children.Length; index++)
            foreach (var child in FlattenTree(children[index], depth + 1, index == children.Length - 1, childAncestors))
                yield return child;
    }

    private readonly record struct TreeVisualNode(PortableValue.Record Line, int Depth, bool Last, bool[] Ancestors);
}
