using R3Cli.Rendering;

namespace R3Cli.Sessions;

/// <summary>Owns presentation, mounted handles and refresh subscriptions for one output destination.</summary>
/// <param name="writer">The destination writer used by the renderer.</param>
/// <param name="configuration">The output preferences for this session.</param>
/// <param name="applyOuterSpacing">Whether this session adds surrounding multiline spacing.</param>
/// <param name="channel">The attached standard channel, or null for a writer without terminal ownership.</param>
/// <param name="ownsWriter">Whether disposal also disposes the destination writer.</param>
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
    private readonly bool _motionEnabled = configuration.Motion == "always"
        || configuration.Motion == "auto" && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"));
    private readonly bool _allowManualRepaint = configuration.Motion != "never" && OperatingSystem.IsWindows();
    private readonly TerminalRepaint? _repaint = channel is { } selected
        ? new TerminalRepaint(() => TerminalRegion.Open(selected, writer))
        : !ownsWriter && (ReferenceEquals(writer, Console.Out) || ReferenceEquals(writer, Console.Error))
            ? new TerminalRepaint(() => null) : null;
    private MountedViews? _mounted;
    private MountedViews Placements => _mounted ??= new MountedViews(this);

    /// <summary>Shows a fresh root and returns its handle after committing the mounted content.</summary>
    internal ViewHandle Show(IEnumerable<IComponent> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Apply(() => Placements.PrepareShow([.. content]), isUpdate: false);
    }

    /// <summary>Replaces the content of an active view and returns the same handle.</summary>
    internal ViewHandle Update(ViewHandle view, IEnumerable<IComponent> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Apply(() => Placements.PrepareUpdate(view, [.. content]), isUpdate: true);
    }

    /// <summary>Updates a task display without replacing its mounted view.</summary>
    internal void UpdateTask(ViewHandle view, TaskDisplay display) =>
        Apply(() => Placements.PrepareTaskUpdate(view, _ => BoundDescriptions.RefreshStale(display.ToDescription())),
            isUpdate: true);

    /// <summary>Publishes the final task display and closes its view under the same session lock.</summary>
    internal void FinishTask(ViewHandle view, TaskState state, Diagnostic? diagnostic, TaskProgress? progress = null) =>
        FinishTaskDescription(view, state, diagnostic?.ToDescription(), progress);

    /// <summary>Completes a task using an already validated diagnostic description.</summary>
    internal void FinishTaskDescription(ViewHandle view, TaskState state, ComponentDescription? diagnostic,
        TaskProgress? progress = null) =>
        Apply(() => Placements.PrepareTaskUpdate(view, current =>
        {
            var fields = current.Fields.Fields.Remove("spinner")
                .SetItem("state", new PortableValue.Text(state.ToString().ToLowerInvariant()));
            if (diagnostic is not null)
                fields = fields.SetItem("diagnostic", Description.AsRecord(diagnostic));
            if (progress is { } finalProgress)
                return new ComponentDescription("progress-display", new(fields.SetItem("progress", finalProgress.DescribeKnownTotal())));
            return current with { Fields = new PortableValue.Record(fields) };
        }), isUpdate: true, closeAfterCommit: true);

    private ViewHandle Apply(Func<MountedViews.PlacementChange> prepare, bool isUpdate, bool closeAfterCommit = false)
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
                if (closeAfterCommit)
                {
                    Placements.Close(change.Handle);
                    RescheduleAfterClose();
                }
                ReconcileSubscriptions();
                return change.Handle;
            }
            finally
            {
                _changingPlacement = false;
            }
        }
    }

    /// <summary>Reads the committed lifecycle state for the bridge.</summary>
    internal ViewState GetViewState(ViewHandle view)
    {
        lock (_gate)
            return Placements.EffectiveState(view);
    }

    /// <summary>Freezes a mounted view and reschedules animation for the remaining active region.</summary>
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

    /// <summary>Removes a mounted view and withdraws it from the terminal region if the session still owns that region.</summary>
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

    /// <summary>Ends the session, releasing repaint ownership and bindings and flushing the destination.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            CheckPlacementAllowed();
            try
            {
                FinalizeRegion();
            }
            finally
            {
                _disposed = true;
                DetachBindings();
                _mounted?.Dispose();
                if (ownsWriter)
                    writer.Dispose();
                else
                    writer.Flush();
            }
        }
    }

    private void CheckPlacementAllowed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_changingPlacement)
            throw new InvalidOperationException("The same output session cannot change during presentation.");
    }
}
