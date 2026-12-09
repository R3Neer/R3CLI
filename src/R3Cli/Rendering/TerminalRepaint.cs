using static R3Cli.Rendering.TerminalDestination;

namespace R3Cli.Rendering;

/// <summary>Tracks and safely replaces a Windows console region while it still belongs to this output session.</summary>
/// <param name="channel">The terminal channel whose console buffer is checked for ownership.</param>
internal sealed class TerminalRepaint(StandardChannel channel)
{
    private const int MaxOwnedCells = 1_000_000;
    private static readonly object Gate = new();
    // The captured geometry, cursor and cells prove which rows this session may replace.
    private static Ownership? _current;
    private static ITimer? _wakeup;
    private static long _generation;

    /// <summary>Writes the response and returns whether this session owns the resulting terminal region.</summary>
    internal bool WriteAndOwn(PreparedOutput prepared, Action<PreparedOutput> emit, bool clipToViewport = false)
    {
        lock (Gate)
        {
            LoseOwnership();
            bool hasConsole = TryReadConsole(channel, out var before);
            var visible = hasConsole && clipToViewport ? Clip(prepared, before.Layout) : prepared;
            int rows = visible.Rows.Length;
            bool canOwn = hasConsole && before.X == 0 && Fits(before.Layout, before.Y, rows, prepared.Width)
                && AreaBelowIsBlank(before, rows)
                && HasState(before);

            emit(canOwn ? visible : prepared);

            if (canOwn)
                CaptureOwnership(before, rows, clipped: rows < prepared.Rows.Length);
            return _current?.Owner == this;
        }
    }

    /// <summary>Replaces the current region only while its cursor, layout and original cells still match.</summary>
    internal bool TryReplace(PreparedOutput prepared, Action<PreparedOutput> emit, bool clipToViewport = true) =>
        TryRewrite(prepared, emit, clipToViewport, finalize: false);

    /// <summary>Replaces a clipped preview with its full snapshot and releases the region.</summary>
    internal bool TryWriteFinal(PreparedOutput prepared, Action<PreparedOutput> emit) =>
        TryRewrite(prepared, emit, clipToViewport: false, finalize: true);

    private bool TryRewrite(PreparedOutput prepared, Action<PreparedOutput> emit, bool clipToViewport, bool finalize)
    {
        lock (Gate)
        {
            if (_current is not { } old || old.Owner != this)
                return false;

            LoseOwnership();
            var visible = clipToViewport ? Clip(prepared, old.Layout) : prepared;
            int rows = visible.Rows.Length;
            int rowsToOwn = finalize ? old.Rows : rows;
            if (!Fits(old.Layout, old.Top, rowsToOwn, prepared.Width)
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
            if (!finalize)
                CaptureOwnership(anchor, rows, clipped: rows < prepared.Rows.Length);
            return true;
        }
    }

    /// <summary>Releases any reserved repaint region and writes the stable response under the terminal lock.</summary>
    internal void WriteStable(Action emit)
    {
        lock (Gate)
        {
            LoseOwnership();
            emit();
        }
    }

    /// <summary>Releases the region and cancels animation only if they belong to this session.</summary>
    internal void Relinquish()
    {
        lock (Gate)
        {
            if (_current?.Owner == this)
                LoseOwnership();
        }
    }

    /// <summary>Gets whether this session holds the active repaint region.</summary>
    internal bool IsOwned
    {
        get
        {
            lock (Gate)
                return _current?.Owner == this;
        }
    }

    /// <summary>Gets whether the owned region currently shows only a preview of its logical content.</summary>
    internal bool IsClipped
    {
        get
        {
            lock (Gate)
                return _current is { Clipped: true } region && region.Owner == this;
        }
    }

    /// <summary>Schedules one refresh for the active region and cancels superseded wakeups.</summary>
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

    private void CaptureOwnership(ConsoleState start, int rows, bool clipped)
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
            _current = new Ownership(this, expectedLayout, top, rows, end, cells, clipped);
    }

    private bool HasState(ConsoleState expected) =>
        TryReadConsole(channel, out var actual) && actual == expected;

    private static PreparedOutput Clip(PreparedOutput prepared, ConsoleLayout layout)
    {
        int capacity = Math.Min(layout.Bottom - layout.Top, MaxOwnedCells / Math.Max(1, layout.Width));
        return capacity > 0 && prepared.Rows.Length > capacity
            ? prepared with { Rows = prepared.Rows[..capacity] }
            : prepared;
    }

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
        TerminalRepaint Owner, ConsoleLayout Layout, short Top, int Rows, ConsoleState End, ConsoleCell[] Cells, bool Clipped);
}
