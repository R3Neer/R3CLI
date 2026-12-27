using R3Cli.Rendering;

namespace R3Cli.Sessions;

internal sealed partial class OutputSession
{
    private readonly List<ViewHandle> _regionRoots = [];
    private readonly TimedPresentation _timed = new(TimeProvider.System);

    private void Present(MountedViews.PlacementChange change, bool isUpdate)
    {
        if (_repaint is null)
        {
            _renderer.Write(_renderer.Prepare(change.Snapshot, isUpdate));
            return;
        }

        if (_motionEnabled || _allowManualRepaint)
        {
            if (_regionRoots.Count > 0 && (!isUpdate || _regionRoots.Contains(change.RootHandle)))
            {
                IReadOnlyCollection<ViewHandle> selected = isUpdate ? _regionRoots : [.. _regionRoots, change.RootHandle];
                var pass = BeginAnimation();
                var region = _renderer.Prepare(change.SnapshotRegion(selected, Projector(pass)), isUpdate: false);
                bool clipToViewport = isUpdate || pass?.Delay is not null || _repaint.HasPreview;
                if (_repaint.TryReplace(region, _renderer.Write, clipToViewport))
                {
                    if (!isUpdate)
                        _regionRoots.Add(change.RootHandle);
                    ContinueAnimation(pass);
                    return;
                }
                if (isUpdate && _repaint.HasPreview)
                {
                    AppendRegion(region);
                    return;
                }
            }

            if (!isUpdate)
            {
                FinalizeRegion();
                var pass = BeginAnimation();
                ViewHandle[] selected = [change.RootHandle];
                var response = _renderer.Prepare(change.SnapshotRegion(selected, Projector(pass)), isUpdate: false);
                if (_repaint.WriteAndOwn(response, _renderer.Write, clipToViewport: pass?.Delay is not null))
                {
                    _regionRoots.Add(change.RootHandle);
                    ContinueAnimation(pass);
                }
                return;
            }
        }

        var stable = _renderer.Prepare(change.Snapshot, isUpdate);
        WriteStable(stable);
    }

    private void WriteStable(PreparedOutput response)
    {
        if (response.Rows.Length == 0)
            return;
        FinalizeRegion();
        _repaint!.WriteStable(response, _renderer.Write);
    }

    private void AppendRegion(PreparedOutput snapshot)
    {
        ForgetRegion();
        _repaint!.WriteStable(snapshot, _renderer.Write);
    }

    private TimedPresentation.Pass? BeginAnimation() => _motionEnabled ? _timed.BeginPass() : null;

    private static Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? Projector(
        TimedPresentation.Pass? pass) => pass is null ? null : pass.Project;

    private void ContinueAnimation(TimedPresentation.Pass? pass)
    {
        pass?.Commit();
        _repaint?.Schedule(TimeProvider.System, pass?.Delay, Refresh);
    }

    private void ForgetRegion()
    {
        _regionRoots.Clear();
        _timed.Reset();
        _repaint?.Relinquish();
    }

    private void Refresh()
    {
        lock (_gate)
        {
            if (_disposed || _changingPlacement || !_motionEnabled || _repaint is null || _regionRoots.Count == 0)
                return;
            if (!_repaint.IsOwned)
                return;

            try
            {
                var pass = _timed.BeginPass();
                var snapshot = Placements.SnapshotRegion(_regionRoots, pass.Project);
                if (pass.Changed)
                {
                    var prepared = _renderer.PrepareFrame(snapshot, _repaint.PreviewCapacity);
                    if (!_repaint.TryReplace(prepared, _renderer.Write))
                        return;
                }
                ContinueAnimation(pass);
            }
            catch (Exception error) when (error is IOException or ArgumentException)
            {
                // The one-shot wakeup is consumed. Keep any clipped content for close.
            }
        }
    }

    private void FinalizeRegion()
    {
        try
        {
            if (_repaint is { HasPreview: true } && _regionRoots.Count > 0)
            {
                // A timer never emits append-only output. At close we must include every
                // logical row, even if a resize or another session has taken the cursor.
                var pass = _timed.BeginPass();
                var frozen = Placements.SnapshotRegion(_regionRoots, (owner, component, _) =>
                    pass.Project(owner, component, active: false));
                var snapshot = _renderer.Prepare(frozen, isUpdate: false);
                if (!_repaint.TryWriteFinal(snapshot, _renderer.Write))
                    _repaint.WriteStable(snapshot, _renderer.Write);
            }
        }
        finally
        {
            ForgetRegion();
        }
    }

    private void RescheduleAfterClose()
    {
        if (_regionRoots.Count == 0)
            return;
        if (_regionRoots.All(root => Placements.EffectiveState(root) != ViewState.Active))
        {
            FinalizeRegion();
            return;
        }
        if (!_motionEnabled)
            return;

        var pass = _timed.BeginPass();
        Placements.SnapshotRegion(_regionRoots, pass.Project);
        _repaint?.Schedule(TimeProvider.System, pass.Delay, Refresh);
    }

    private void PresentRemoval(MountedViews.PlacementChange change)
    {
        if (_repaint is not null && _regionRoots.Contains(change.RootHandle))
        {
            var pass = BeginAnimation();
            var region = _renderer.Prepare(change.SnapshotRegion(_regionRoots, Projector(pass)), isUpdate: false);
            if (_repaint.TryReplace(region, _renderer.Write))
            {
                _regionRoots.Remove(change.Handle);
                ContinueAnimation(pass);
            }
            else if (_repaint.HasPreview)
                AppendRegion(region);
            else
                ForgetRegion();
        }
    }
}
