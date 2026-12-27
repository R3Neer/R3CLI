using Spectre.Console.Rendering;

namespace R3Cli.Rendering;

/// <summary>Tracks relative VT rows under the session's exclusive use of the output stream.</summary>
internal sealed class AnsiRegion(StandardChannel channel, TextWriter writer, (int Width, int Height) size) : TerminalRegion
{
    private Segment[][] _previous = [];

    internal override int Capacity => Math.Min(size.Height - 1, MaxOwnedCells / size.Width);
    internal override bool CanRewrite => true;

    internal override bool TryWrite(PreparedOutput visible, Action<PreparedOutput> emit, bool final)
    {
        if (visible.Width != size.Width || TerminalDestination.ReadViewport(channel) != size)
            return false;

        // Static headings and preceding views stay put when a trailing task changes.
        int keep = 0;
        while (keep < _previous.Length && keep < visible.Rows.Length && SameRow(_previous[keep], visible.Rows[keep]))
            keep++;

        // A trailing block can stay where it is only if its screen rows did not move.
        int end = visible.Rows.Length;
        if (_previous.Length == end)
            while (end > keep && SameRow(_previous[end - 1], visible.Rows[end - 1]))
                end--;
        int skip = visible.Rows.Length - end;

        // Start on the line following our last row. Clear only the old changed rows.
        if (_previous.Length > keep)
        {
            writer.Write('\r');
            if (skip > 0)
                writer.Write(FormattableString.Invariant($"\x1b[{skip}A"));
            for (int i = keep; i < _previous.Length - skip; i++)
                writer.Write("\x1b[A\x1b[2K");
        }

        if (end > keep)
            emit(keep == 0 && skip == 0 ? visible : visible with { Rows = visible.Rows[keep..end] });

        if (skip > 0)
            writer.Write(FormattableString.Invariant($"\x1b[{skip}B"));
        if (skip > 0 || _previous.Length > keep && end == keep)
            writer.Flush();

        _previous = visible.Rows;
        return true;
    }

    private static bool SameRow(Segment[] left, Segment[] right)
    {
        if (left.Length != right.Length)
            return false;
        for (int i = 0; i < left.Length; i++)
            if (left[i].Text != right[i].Text || !left[i].Style.Equals(right[i].Style))
                return false;
        return true;
    }
}
