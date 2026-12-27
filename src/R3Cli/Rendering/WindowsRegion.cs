using static R3Cli.Rendering.TerminalDestination;

namespace R3Cli.Rendering;

/// <summary>Verifies the Windows console cursor, geometry and captured cells before each replacement.</summary>
internal sealed class WindowsRegion(StandardChannel channel, ConsoleState before) : TerminalRegion
{
    private Ownership? _current;

    internal override int Capacity => Math.Min(before.Layout.Bottom - before.Layout.Top,
        MaxOwnedCells / Math.Max(1, before.Layout.Width));

    internal override bool CanRewrite => _current is not null;

    internal override bool TryWrite(PreparedOutput visible, Action<PreparedOutput> emit, bool final)
    {
        int rows = visible.Rows.Length;
        if (_current is not { } old)
        {
            if (before.X != 0 || !Fits(before.Layout, before.Y, rows, visible.Width)
                || !AreaBelowIsBlank(before, rows) || !HasState(before))
                return false;

            emit(visible);
            CaptureOwnership(before, rows);
            return true;
        }

        _current = null;
        int rowsToOwn = final ? old.Rows : rows;
        if (!Fits(old.Layout, old.Top, rowsToOwn, visible.Width)
            || !HasState(old.End)
            || !TryReadCells(old.Layout, old.Top, old.Rows, out var current)
            || !current.AsSpan().SequenceEqual(old.Cells))
            return false;

        if (rows > old.Rows
            && !AreaBelowIsBlank(old.End, rows - old.Rows))
            return false;

        var anchor = new ConsoleState(old.Layout, 0, old.Top);
        if (!HasState(old.End) || !TryMoveCursor(old.Layout, anchor.X, anchor.Y))
            return false;

        if (!HasState(anchor))
            return false;

        if (!ClearOwnedRows(old))
        {
            RecoverPrevious(old, anchor);
            return false;
        }

        // Once emitted, report success even if a concurrent terminal change prevents retaining ownership.
        emit(visible);
        if (!final)
            CaptureOwnership(anchor, rows);
        return true;
    }

    private void CaptureOwnership(ConsoleState start, int rows)
    {
        var layout = start.Layout;
        int expectedY = Math.Min(start.Y + rows, layout.BufferHeight - 1);
        short top = checked((short)(expectedY - rows));
        int scroll = Math.Max(0, expectedY - layout.Bottom);
        var expectedLayout = layout with
        {
            Top = checked((short)(layout.Top + scroll)),
            Bottom = checked((short)(layout.Bottom + scroll))
        };
        var end = new ConsoleState(expectedLayout, 0, checked((short)expectedY));
        if (top >= expectedLayout.Top && HasState(end)
            && TryReadCells(expectedLayout, top, rows, out var cells) && HasState(end))
            _current = new Ownership(expectedLayout, top, rows, end, cells);
    }

    private bool HasState(ConsoleState expected) =>
        TryReadConsole(channel, out var actual) && actual == expected;

    private static bool Fits(ConsoleLayout layout, int top, int rows, int width) =>
        layout.Left == 0 && layout.Right < layout.BufferWidth
        && layout.Top >= 0 && layout.Bottom < layout.BufferHeight
        && top >= layout.Top && top <= layout.Bottom && rows <= layout.Bottom - layout.Top
        && width > 0 && width == layout.Width && (long)width * rows <= MaxOwnedCells;

    private static bool AreaBelowIsBlank(ConsoleState start, int rows)
    {
        // A write may scroll at the bottom of the buffer. Check the existing cells it will touch.
        var layout = start.Layout;
        int bufferedRows = Math.Min(rows, layout.BufferHeight - start.Y);
        if (!TryReadCells(layout, start.Y, bufferedRows, out var cells))
            return false;

        var blank = new ConsoleCell(' ', layout.Attributes);
        return Array.TrueForAll(cells, cell => cell == blank);
    }

    private static bool ClearOwnedRows(Ownership old)
    {
        if (old.Rows == 0)
            return true;

        var blanks = new ConsoleCell[old.Cells.Length];
        Array.Fill(blanks, new ConsoleCell(' ', old.Layout.Attributes));
        return TryWriteCells(old.Layout, old.Top, old.Rows, blanks);
    }

    private void RecoverPrevious(Ownership old, ConsoleState anchor)
    {
        if (!HasState(anchor))
            return;

        TryWriteCells(old.Layout, old.Top, old.Rows, old.Cells);
        TryMoveCursor(old.Layout, old.End.X, old.End.Y);
    }

    private sealed record Ownership(
        ConsoleLayout Layout, short Top, int Rows, ConsoleState End, ConsoleCell[] Cells);
}
