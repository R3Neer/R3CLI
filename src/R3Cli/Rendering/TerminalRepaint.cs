namespace R3Cli.Rendering;

/// <summary>Serializes writes and one-shot animation across standard channels sharing a terminal.</summary>
internal sealed class TerminalRepaint(Func<TerminalRegion?> open)
{
    private static readonly object Gate = new();
    private static TerminalRepaint? _current;
    private static ITimer? _wakeup;
    private static long _generation;
    private TerminalRegion? _region;
    // A preview still needs a complete response if another writer takes the cursor.
    // Only the originating session clears the preview when it finishes its output.
    internal int? PreviewCapacity { get; private set; }
    internal bool HasPreview => PreviewCapacity.HasValue;

    /// <summary>Starts a new editable region or emits the full response once as stable output.</summary>
    internal bool WriteAndOwn(PreparedOutput prepared, Action<PreparedOutput> emit, bool clipToViewport = false)
    {
        lock (Gate)
        {
            if (prepared.Rows.Length == 0)
                return false;
            LoseOwnership();
            PreviewCapacity = null;
            var region = open();
            if (region is null || !TryWrite(region, prepared, emit, clipToViewport, final: false))
                emit(prepared);
            return _current == this || HasPreview;
        }
    }

    /// <summary>Replaces the current region only while its backend still accepts the captured state.</summary>
    internal bool TryReplace(PreparedOutput prepared, Action<PreparedOutput> emit, bool clipToViewport = true) =>
        TryRewrite(prepared, emit, clipToViewport, final: false);

    /// <summary>Replaces a clipped preview with its full snapshot and releases the region.</summary>
    internal bool TryWriteFinal(PreparedOutput prepared, Action<PreparedOutput> emit) =>
        TryRewrite(prepared, emit, clipToViewport: false, final: true);

    private bool TryRewrite(PreparedOutput prepared, Action<PreparedOutput> emit, bool clipToViewport, bool final)
    {
        lock (Gate)
        {
            if (_current != this || _region is not { } region)
                return false;

            // Invalidate before any terminal I/O, including writes that may fail part way through.
            LoseOwnership();
            return TryWrite(region, prepared, emit, clipToViewport, final);
        }
    }

    private bool TryWrite(TerminalRegion region, PreparedOutput prepared, Action<PreparedOutput> emit,
        bool clipToViewport, bool final)
    {
        int capacity = region.Capacity;
        if (capacity <= 0 || !final && !clipToViewport && prepared.Rows.Length > capacity)
            return false;

        bool clipped = clipToViewport && prepared.Rows.Length > capacity;
        var visible = clipped ? prepared with { Rows = prepared.Rows[..capacity] } : prepared;
        if (!region.TryWrite(visible, emit, final))
            return false;

        PreviewCapacity = clipped ? capacity : null;
        if (!final && region.CanRewrite)
        {
            _current = this;
            _region = region;
        }
        return true;
    }

    /// <summary>Releases any reserved repaint region and writes the stable response under the terminal lock.</summary>
    internal void WriteStable(PreparedOutput prepared, Action<PreparedOutput> emit)
    {
        lock (Gate)
        {
            if (prepared.Rows.Length == 0)
                return;
            LoseOwnership();
            emit(prepared);
        }
    }

    /// <summary>Releases the region and cancels animation only if they belong to this session.</summary>
    internal void Relinquish()
    {
        lock (Gate)
        {
            PreviewCapacity = null;
            if (_current == this)
                LoseOwnership();
        }
    }

    /// <summary>Gets whether this session holds the active repaint region.</summary>
    internal bool IsOwned
    {
        get
        {
            lock (Gate)
                return _current == this;
        }
    }

    /// <summary>Schedules one refresh for the active region and cancels superseded wakeups.</summary>
    internal void Schedule(TimeProvider clock, TimeSpan? delay, Action refresh)
    {
        lock (Gate)
        {
            if (_current != this)
                return;

            CancelWakeup();
            if (delay is not { } next)
                return;

            long generation = _generation;
            _wakeup = clock.CreateTimer(_ =>
            {
                lock (Gate)
                {
                    if (_current != this || _generation != generation)
                        return;
                }
                // Release the terminal lock before taking the session gate during refresh.
                refresh();
            }, null, next <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : next, Timeout.InfiniteTimeSpan);
        }
    }

    private static void LoseOwnership()
    {
        if (_current is not null)
            _current._region = null;
        _current = null;
        CancelWakeup();
    }

    private static void CancelWakeup()
    {
        _generation++;
        _wakeup?.Dispose();
        _wakeup = null;
    }
}
