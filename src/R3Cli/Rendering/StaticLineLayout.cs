using System.Globalization;
using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace R3Cli.Rendering;

/// <summary>Measures graphemes and wraps logical lines in terminal cells.</summary>
internal static class StaticLineLayout
{
    /// <summary>Defines the composition width used when the destination does not report one.</summary>
    internal const int ReferenceWidth = 80;

    /// <summary>Splits plain styled text into measurable graphemes for the available width.</summary>
    internal static IEnumerable<Glyph> Text(string text, Style style, int availableWidth = ReferenceWidth) =>
        Text([new Segment(text, style)], availableWidth);

    /// <summary>Combines styled fragments into graphemes without breaking a text element at a style boundary.</summary>
    internal static IEnumerable<Glyph> Text(IReadOnlyList<Segment> fragments, int availableWidth = ReferenceWidth)
    {
        var elements = StringInfo.GetTextElementEnumerator(string.Concat(fragments.Select(fragment => fragment.Text)));
        int fragmentIndex = 0;
        int fragmentEnd = fragments.Count == 0 ? 0 : fragments[0].Text.Length;
        while (elements.MoveNext())
        {
            while (elements.ElementIndex >= fragmentEnd)
            {
                fragmentIndex++;
                fragmentEnd += fragments[fragmentIndex].Text.Length;
            }

            var style = fragments[fragmentIndex].Style;
            string grapheme = elements.GetTextElement();
            int cells = Cells(grapheme);
            if (cells <= availableWidth)
            {
                yield return new Glyph(grapheme, style, cells, grapheme == " ");
            }
            else
            {
                foreach (var rune in grapheme.EnumerateRunes())
                {
                    string escape = FormattableString.Invariant($@"\U{rune.Value:X8}");
                    foreach (char character in escape)
                        yield return new Glyph(character.ToString(), style, 1, false);
                }
            }
        }
    }

    /// <summary>Repeats whole visible graphemes and optionally fills the remainder with spaces.</summary>
    internal static IEnumerable<Glyph> Fill(string pattern, int width, Style style, bool padRemainder)
    {
        TextValidation.RequireUnicode(pattern);
        if (pattern.Any(TextValidation.IsUnsafeControl))
            throw new ArgumentException("A repeated pattern cannot contain control characters.", nameof(pattern));

        var elements = StringInfo.GetTextElementEnumerator(pattern);
        var cycle = new List<Glyph>();
        while (elements.MoveNext())
        {
            string grapheme = elements.GetTextElement();
            cycle.Add(new Glyph(grapheme, style, Cells(grapheme), false));
        }
        if (cycle.Count == 0 || cycle.Any(glyph => glyph.Cells == 0))
            throw new ArgumentException("A repeated pattern requires visible graphemes.", nameof(pattern));

        for (int index = 0; width >= cycle[index].Cells; index = (index + 1) % cycle.Count)
        {
            var glyph = cycle[index];
            yield return glyph;
            width -= glyph.Cells;
        }

        for (int index = 0; padRemainder && index < width; index++)
            yield return new Glyph(" ", style, 1, false);
    }

    /// <summary>Measures text width in terminal cells.</summary>
    internal static int Cells(string text) => new Segment(text, Style.Plain).CellCount();

    /// <summary>Wraps and aligns logical glyphs, applying indentation for the initial and continuation lines.</summary>
    internal static IEnumerable<Segment[]> Wrap(
        List<Glyph> logical, string alignment, int continuationIndent = 0, int initialIndent = 0, int availableWidth = ReferenceWidth)
    {
        if (logical.Count == 0)
        {
            yield return [];
            yield break;
        }

        int lastContent = logical.FindLastIndex(glyph => glyph.Text != " ");
        int start = 0;
        int indentation = initialIndent;
        while (start < logical.Count)
        {
            if (indentation + logical[start].Cells > availableWidth)
                indentation = 0;

            int width = availableWidth - indentation;
            int end = start;
            int cells = 0;
            int breakAt = -1;
            bool seenContent = false;
            bool preservingSpan = false;
            while (end < logical.Count)
            {
                var glyph = logical[end];
                if (end > start && glyph.PreferredSpan is > 0 && glyph.PreferredSpan <= width
                    && cells + glyph.PreferredSpan > width)
                {
                    preservingSpan = true;
                    break;
                }
                if (glyph.CanBreak && seenContent && !logical[end - 1].CanBreak && end < lastContent)
                    breakAt = end;
                if (cells + glyph.Cells > width)
                    break;
                cells += glyph.Cells;
                seenContent |= glyph.Text != " ";
                end++;
            }

            // A soft break consumes the first ordinary space and keeps the rest of the run.
            bool soft = end < logical.Count && breakAt > start
                && (!preservingSpan || breakAt == end - 1);
            yield return FormatRow(logical, start, soft ? breakAt : end, indentation, alignment, soft, availableWidth);
            start = soft ? breakAt + 1 : end;
            indentation = continuationIndent;
        }
    }

    private static Segment[] FormatRow(
        List<Glyph> glyphs, int start, int end, int indentation, string alignment, bool soft, int availableWidth)
    {
        int width = 0;
        int gaps = 0;
        for (int index = start; index < end; index++)
        {
            width += glyphs[index].Cells;
            if (IsInternalGap(glyphs, start, index, end))
                gaps++;
        }

        int extra = availableWidth - indentation - width;
        int before = indentation + (alignment switch
        {
            "center" => extra / 2,
            "right" => extra,
            _ => 0
        });
        var result = new List<Segment>();
        if (before > 0)
            result.Add(new Segment(new string(' ', before), Style.Plain));

        var run = new StringBuilder();
        Style current = glyphs[start].Style;
        for (int index = start; index < end; index++)
        {
            var glyph = glyphs[index];
            if (!Equals(current, glyph.Style))
            {
                result.Add(new Segment(run.ToString(), current));
                run.Clear();
                current = glyph.Style;
            }

            run.Append(glyph.Text);
            if (alignment == "justify" && soft && IsInternalGap(glyphs, start, index, end))
            {
                int padding = (extra + gaps - 1) / gaps;
                run.Append(' ', padding);
                extra -= padding;
                gaps--;
            }
        }
        result.Add(new Segment(run.ToString(), current));
        return [.. result];
    }

    private static bool IsInternalGap(List<Glyph> glyphs, int start, int index, int end) =>
        index > start && index < end - 1 && glyphs[index].CanBreak
            && glyphs[index - 1].Text != " " && glyphs[index + 1].Text != " ";

    /// <summary>Stores one logical rendering unit and its width and break information.</summary>
    /// <param name="Text">The grapheme, escape text or fill unit to render.</param>
    /// <param name="Style">The style applied to the glyph.</param>
    /// <param name="Cells">The number of terminal cells occupied by the glyph.</param>
    /// <param name="CanBreak">Whether the glyph offers a natural wrap point.</param>
    /// <param name="PreferredSpan">A span measured in cells that should stay together when it fits.</param>
    internal readonly record struct Glyph(string Text, Style Style, int Cells, bool CanBreak, int PreferredSpan = 0);
}
