using static R3Cli.Rendering.TerminalDestination;

namespace R3Cli.Rendering;

internal sealed class TerminalRepaint(StandardChannel channel)
{
    private const int MaxOwnedCells = 1_000_000;
    private static readonly object Gate = new();
    // The captured geometry, cursor and cells prove which rows this session may replace.
    private static Ownership? _current;
    private static ITimer? _wakeup;
    private static long _generation;

    internal bool WriteAndOwn(PreparedOutput prepared, Action<PreparedOutput> emit)
    {
        lock (Gate)
        {
            LoseOwnership();
            int rows = prepared.Rows.Length;
            bool canOwn = TryReadConsole(channel, out var before)
                && before.X == 0 && Fits(before.Layout, before.Y, rows, prepared.Width)
                && AreaIsBlank(before.Layout, before.Y, rows)
                && HasState(before);

            emit(prepared);

            if (canOwn)
                CaptureOwnership(before.Layout, before.Y, rows);
            return _current?.Owner == this;
        }
    }

    internal bool TryReplace(PreparedOutput prepared, Action<PreparedOutput> emit)
    {
        lock (Gate)
        {
            if (_current is not { } old || old.Owner != this)
                return false;

            LoseOwnership();
            int rows = prepared.Rows.Length;
            if (!Fits(old.Layout, old.Top, rows, prepared.Width)
                || !HasState(old.End)
                || !TryReadCells(old.Layout, old.Top, old.Rows, out var current)
                || !current.AsSpan().SequenceEqual(old.Cells))
                return false;

            if (rows > old.Rows
                && !AreaIsBlank(old.Layout, old.End.Y, rows - old.Rows))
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
            emit(prepared);
            CaptureOwnership(old.Layout, old.Top, rows);
            return true;
        }
    }

    internal void WriteStable(Action emit)
    {
        lock (Gate)
        {
            LoseOwnership();
            emit();
        }
    }

    internal void Relinquish()
    {
        lock (Gate)
        {
            if (_current?.Owner == this)
                LoseOwnership();
        }
    }

    internal bool IsOwned
    {
        get
        {
            lock (Gate)
                return _current?.Owner == this;
        }
    }

    internal void Schedule(TimeProvider clock, TimeSpan? delay, Action refresh)
    {
        lock (Gate)
        {
            if (_current?.Owner != this)
                return;

            CancelWakeup();
            if (delay is not { } next)
                return;

            long generation = _generation;
            _wakeup = clock.CreateTimer(_ =>
            {
                lock (Gate)
                {
                    if (_current?.Owner != this || _generation != generation)
                        return;
                }
                // Release the terminal lock before taking the session gate during refresh.
                refresh();
            }, null, next <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : next, Timeout.InfiniteTimeSpan);
        }
    }

    private static void LoseOwnership()
    {
        _current = null;
        CancelWakeup();
    }

    private static void CancelWakeup()
    {
        _generation++;
        _wakeup?.Dispose();
        _wakeup = null;
    }

    private void CaptureOwnership(ConsoleLayout layout, short top, int rows)
    {
        var end = new ConsoleState(layout, 0, checked((short)(top + rows)));
        if (HasState(end) && TryReadCells(layout, top, rows, out var cells) && HasState(end))
            _current = new Ownership(this, layout, top, rows, end, cells);
    }

    private bool HasState(ConsoleState expected) =>
        TryReadConsole(channel, out var actual) && actual == expected;

    private static bool Fits(ConsoleLayout layout, int top, int rows, int width) =>
        layout.Left == 0 && layout.Right < layout.BufferWidth
        && layout.Top >= 0 && layout.Bottom < layout.BufferHeight
        && top >= layout.Top && (long)top + rows <= layout.Bottom
        && width > 0 && width == layout.Width && (long)width * rows <= MaxOwnedCells;

    private static bool AreaIsBlank(ConsoleLayout layout, int top, int rows)
    {
        if (!TryReadCells(layout, top, rows, out var cells))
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
        TerminalRepaint Owner, ConsoleLayout Layout, short Top, int Rows, ConsoleState End, ConsoleCell[] Cells);
}
