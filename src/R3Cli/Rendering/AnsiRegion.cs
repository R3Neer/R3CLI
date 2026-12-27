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

        // Start on the line following our last row. Move up one row at a time,
        // clearing only rows previously emitted. Never erase to the end of the screen.
        if (_previous.Length > keep)
        {
            writer.Write('\r');
            for (int i = keep; i < _previous.Length; i++)
                writer.Write("\x1b[A\x1b[2K");
        }

        if (visible.Rows.Length > keep)
            emit(keep == 0 ? visible : visible with { Rows = visible.Rows[keep..] });
        else if (_previous.Length > keep)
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
