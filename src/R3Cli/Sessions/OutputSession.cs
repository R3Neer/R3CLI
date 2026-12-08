using R3Cli.Rendering;

namespace R3Cli.Sessions;

internal sealed partial class OutputSession(
    TextWriter writer,
    OutputConfiguration configuration,
    bool applyOuterSpacing,
    StandardChannel? channel = null,
    bool ownsWriter = false) : IDisposable
{
    // Lock order is session gate, then terminal ownership or the placement reservation lock.
    // User callbacks can re-enter on the same thread, so _changingPlacement also guards the transaction.
    private readonly object _gate = new();
    private readonly PresentationRenderer _renderer = new(writer, OutputDestination.CreateConsole(writer, configuration.Colour, channel),
        OutputDestination.WidthProvider(channel), configuration, applyOuterSpacing);
    private bool _disposed;
    private bool _changingPlacement;
    private readonly string _motion = configuration.Motion;
    private readonly TerminalRepaint? _repaint = channel is { } selected && OperatingSystem.IsWindows()
        ? new TerminalRepaint(selected)
        : null;
    private MountedViews? _mounted;
    private MountedViews Placements => _mounted ??= new MountedViews(this);

    internal ViewHandle Show(IEnumerable<IComponent> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Apply(() => Placements.PrepareShow([.. content]), isUpdate: false);
    }

    internal ViewHandle Update(ViewHandle view, IEnumerable<IComponent> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Apply(() => Placements.PrepareUpdate(view, [.. content]), isUpdate: true);
    }

    private ViewHandle Apply(Func<MountedViews.PlacementChange> prepare, bool isUpdate)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            _changingPlacement = true;
            try
            {
                // Publish handle ownership only after the destination accepts the snapshot.
                // Disposing an uncommitted change releases its reservations.
                using var change = prepare();
                Present(change, isUpdate);
                change.Commit();
                ReconcileSubscriptions();
                return change.Handle;
            }
            finally
            {
                _changingPlacement = false;
            }
        }
    }

    internal void Close(ViewHandle view)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            Placements.Close(view);
            RescheduleAfterClose();
            ReconcileSubscriptions();
        }
    }

    internal void Remove(ViewHandle view)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            using var change = Placements.PrepareRemove(view);
            if (change is null)
                return;

            _changingPlacement = true;
            try
            {
                PresentRemoval(change);
                change.Commit();
                ReconcileSubscriptions();
            }
            finally
            {
                _changingPlacement = false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            CheckPlacementAllowed();
            ForgetRegion();
            DetachBindings();
            _mounted?.Dispose();
            writer.Flush();
            if (ownsWriter)
                writer.Dispose();
            _disposed = true;
        }
    }

    private void CheckPlacementAllowed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_changingPlacement)
            throw new InvalidOperationException("The same output session cannot change during presentation.");
    }
}
