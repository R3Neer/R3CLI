using R3Cli;
using R3Cli.Rendering;
using Spectre.Console;
using Spectre.Console.Rendering;

internal static class LayoutCases
{
    internal static void Run()
    {
        StyledFragmentsKeepGraphemeBoundaries();
        OneCellWideOutputEscapesWideGraphemes();
        TreeBranchFitUsesTheWholeStyledGrapheme();
        TableWidthRoundsPreserveLeftToRightAllocation();
        WrappedRowsPreserveWhitespaceAndStyles();
        JustificationFillsRowsBeforePreferredSpans();
    }

    private static void StyledFragmentsKeepGraphemeBoundaries()
    {
        var accent = new Style(Color.Fuchsia);
        var glyphs = StaticLineLayout.Text([
            new Segment("a", Style.Plain),
            new Segment("", Style.Plain),
            new Segment("1", accent),
            new Segment("\uFE0F\u20E3\u754C", Style.Plain),
            new Segment("e", accent),
            new Segment("\u0301", Style.Plain),
            new Segment("", accent)
        ]).ToArray();

        Equal(new[] { "a", "1\uFE0F\u20E3", "界", "e\u0301" }, glyphs.Select(glyph => glyph.Text));
        Equal(new[] { 1, 2, 2, 1 }, glyphs.Select(glyph => glyph.Cells));
        Equal(new[] { Style.Plain, accent, Style.Plain, accent }, glyphs.Select(glyph => glyph.Style));
    }

    private static void OneCellWideOutputEscapesWideGraphemes()
    {
        var renderer = new PresentationRenderer(TextWriter.Null, null, 1);
        var rows = renderer.Prepare([new R3Cli.Text("🇺🇸").ToDescription()], isUpdate: false).Rows;
        Equal(@"\U0001F1FA\U0001F1F8".Select(character => character.ToString()), RowText(rows));

        var zero = new PresentationRenderer(TextWriter.Null, null, 0);
        Equal(Array.Empty<string>(), RowText(zero.Prepare([new R3Cli.Text("界").ToDescription()], isUpdate: false).Rows));
    }

    private static void TreeBranchFitUsesTheWholeStyledGrapheme()
    {
        var tree = R3Cli.Tree.From("root",
            _ => new Dictionary<string, object?>(),
            name => name == "root" ? ["child"] : Array.Empty<string>(),
            name => name == "root" ? new Line("root") : new Line("1", new Subtext("\uFE0F\u20E3")));

        foreach (var (width, branch) in new[] { (3, ""), (4, "└ "), (5, "└ "), (6, "└── ") })
        {
            var renderer = new PresentationRenderer(TextWriter.Null, null, width);
            var rows = RowText(renderer.Prepare([tree.ToDescription()], isUpdate: false).Rows);
            Equal(width == 3 ? ["roo", "t", branch + "1\uFE0F\u20E3"] : ["root", branch + "1\uFE0F\u20E3"], rows);
        }
    }

    private static void TableWidthRoundsPreserveLeftToRightAllocation()
    {
        var table = new R3Cli.Table(new[] { "ABCD", "B", "C" },
            new Row("abcd", "123456789012", "abcdefghijklmnopqrstuvwx"));
        var renderer = new PresentationRenderer(TextWriter.Null, null, 29);
        var rows = RowText(renderer.Prepare([table.ToDescription()], isUpdate: false).Rows);
        Equal([
            "ABCD  " + "     B     " + "  " + "    C     ",
            new string('─', 29),
            "abcd  12345678901  abcdefghij",
            "      2            klmnopqrst",
            "                   uvwx      "
        ], rows);
    }

    private static void WrappedRowsPreserveWhitespaceAndStyles()
    {
        var accent = new Style(Color.Fuchsia);
        var glyphs = StaticLineLayout.Text([new Segment("a b", Style.Plain), new Segment("   cd", accent)], 6).ToList();
        var rows = StaticLineLayout.Wrap(glyphs, "justify", availableWidth: 6).ToArray();
        Equal(["a    b", "  cd"], RowText(rows));
        Equal([Style.Plain], rows[0].Select(segment => segment.Style));
        Equal([accent], rows[1].Select(segment => segment.Style));
    }

    private static void JustificationFillsRowsBeforePreferredSpans()
    {
        var glyphs = StaticLineLayout.Text("a b", Style.Plain, 6).ToList();
        glyphs.Add(new StaticLineLayout.Glyph("[", Style.Plain, 1, false, PreferredSpan: 4));
        glyphs.AddRange(StaticLineLayout.Text("xy]", Style.Plain, 6));
        var rows = StaticLineLayout.Wrap(glyphs, "justify", availableWidth: 6).ToArray();
        Equal(["a    b", "[xy]"], RowText(rows));
    }

    private static string[] RowText(Segment[][] rows) =>
        rows.Select(row => string.Concat(row.Select(segment => segment.Text))).ToArray();

    private static void Equal<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException($"Expected {Format(expected)}, got {Format(actual)}.");

        static string Format(IEnumerable<T> values) => string.Join(", ", values.Select(value => $"'{value}'"));
    }
}
