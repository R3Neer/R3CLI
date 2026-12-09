namespace R3Cli.Sessions;

internal sealed partial class OutputSession
{
    private readonly List<ViewHandle> _regionRoots = [];
    private readonly TimedPresentation _timed = new(TimeProvider.System);

    private bool MotionEnabled => _repaint is not null && (_motion == "always"
        || _motion == "auto" && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")));

    private void Present(MountedViews.PlacementChange change, bool isUpdate)
    {
        if (_repaint is null)
        {
            _renderer.Write(_renderer.Prepare(change.Snapshot, isUpdate));
            return;
        }

        if (_motion != "never")
        {
            if (_regionRoots.Count > 0 && (!isUpdate || _regionRoots.Contains(change.RootHandle)))
            {
                ViewHandle[] selected = isUpdate ? [.. _regionRoots] : [.. _regionRoots, change.RootHandle];
                var pass = MotionEnabled ? _timed.BeginPass() : null;
                var region = _renderer.Prepare(change.SnapshotRegion(selected, Projector(pass)), isUpdate: false);
                bool clipToViewport = isUpdate || pass?.Delay is not null || _repaint.IsClipped;
                if (_repaint.TryReplace(region, _renderer.Write, clipToViewport))
                {
                    if (!isUpdate)
                        _regionRoots.Add(change.RootHandle);
                    ContinueAnimation(pass);
                    return;
                }
            }

            if (!isUpdate)
            {
                ForgetRegion();
                var pass = MotionEnabled ? _timed.BeginPass() : null;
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
        ForgetRegion();
        _repaint.WriteStable(() => _renderer.Write(stable));
    }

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
            if (_disposed || _changingPlacement || !MotionEnabled || _repaint is null || _regionRoots.Count == 0)
                return;
            if (!_repaint.IsOwned)
            {
                ForgetRegion();
                return;
            }

            try
            {
                var pass = _timed.BeginPass();
                var snapshot = Placements.SnapshotRegion(_regionRoots, pass.Project);
                if (pass.Changed)
                {
                    var prepared = _renderer.Prepare(snapshot, isUpdate: false);
                    if (!_repaint.TryReplace(prepared, _renderer.Write))
                    {
                        ForgetRegion();
                        return;
                    }
                }
                ContinueAnimation(pass);
            }
            catch (Exception error) when (error is IOException or ArgumentException)
            {
                ForgetRegion();
            }
        }
    }

    private void FinalizeRegion()
    {
        try
        {
            if (_repaint is { IsClipped: true } && _regionRoots.Count > 0)
            {
                var snapshot = _renderer.Prepare(Placements.SnapshotRegion(_regionRoots), isUpdate: false);
                _repaint.TryWriteFinal(snapshot, _renderer.Write);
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
        if (!MotionEnabled)
            return;

        var pass = _timed.BeginPass();
        Placements.SnapshotRegion(_regionRoots, pass.Project);
        _repaint?.Schedule(TimeProvider.System, pass.Delay, Refresh);
    }

    private void PresentRemoval(MountedViews.PlacementChange change)
    {
        if (_repaint is not null && _regionRoots.Contains(change.RootHandle))
        {
            var pass = MotionEnabled ? _timed.BeginPass() : null;
            var region = _renderer.Prepare(change.SnapshotRegion(_regionRoots, Projector(pass)), isUpdate: false);
            if (_repaint.TryReplace(region, _renderer.Write))
            {
                _regionRoots.Remove(change.Handle);
                ContinueAnimation(pass);
            }
            else
                ForgetRegion();
        }
    }
}
