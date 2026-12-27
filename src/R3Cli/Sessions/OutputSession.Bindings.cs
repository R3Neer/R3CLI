namespace R3Cli.Sessions;

internal sealed partial class OutputSession
{
    private readonly Dictionary<(ViewHandle Owner, IBoundComponent Binding), IDisposable> _subscriptions = [];
    private readonly HashSet<ViewHandle> _pendingBindings = new(ReferenceEqualityComparer.Instance);
    private bool _bindingWorkerQueued;

    /// <summary>Reads the committed owners of active bindings for the local bridge.</summary>
    internal (ViewHandle Owner, IBoundComponent Binding)[] ActiveBindings()
    {
        lock (_gate)
            return [.. Placements.ActiveBindings()];
    }

    /// <summary>Publishes a batch of remote changes together after writing its staged snapshots.</summary>
    internal void RefreshBoundBatch(IEnumerable<ViewHandle> owners)
    {
        lock (_gate)
        {
            CheckPlacementAllowed();
            _changingPlacement = true;
            try
            {
                var change = Placements.PrepareBindingRefresh(owners);
                if (!change.Roots.Any())
                    return;

                if (_repaint is not null && change.Roots.All(_regionRoots.Contains))
                {
                    var pass = BeginAnimation();
                    var region = _renderer.Prepare(change.SnapshotRegion(_regionRoots, Projector(pass)), isUpdate: false);
                    if (_repaint.TryReplace(region, _renderer.Write))
                    {
                        change.Commit();
                        ContinueAnimation(pass);
                        return;
                    }
                    if (_repaint.HasPreview)
                    {
                        AppendRegion(region);
                        change.Commit();
                        return;
                    }
                }

                var stable = _renderer.Prepare(change.StableSnapshot(), isUpdate: true);
                if (_repaint is null)
                    _renderer.Write(stable);
                else
                    WriteStable(stable);
                change.Commit();
            }
            finally
            {
                _changingPlacement = false;
            }
        }
    }

    private void ReconcileSubscriptions()
    {
        if (_subscriptions.Count == 0 && !Placements.HasBindings)
            return;

        var active = Placements.ActiveBindings().ToHashSet();
        foreach (var key in _subscriptions.Keys.Where(key => !active.Contains(key)).ToArray())
        {
            _subscriptions[key].Dispose();
            _subscriptions.Remove(key);
        }

        foreach (var (owner, binding) in active)
        {
            var key = (owner, binding);
            if (_subscriptions.ContainsKey(key))
                continue;
            var subscription = binding.Subscribe(() => Invalidate(owner));
            _subscriptions.Add(key, subscription);
            // Check the version after subscribing so an assignment during mounting is not lost.
            if (!Placements.BindingIsCurrent(owner, binding))
                Invalidate(owner);
        }
    }

    private void Invalidate(ViewHandle owner)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _pendingBindings.Add(owner);
            if (_bindingWorkerQueued)
                return;
            _bindingWorkerQueued = true;
            ThreadPool.UnsafeQueueUserWorkItem(static (OutputSession session) => session.RefreshBindings(), this, preferLocal: false);
        }
    }

    private void RefreshBindings()
    {
        lock (_gate)
        {
            _bindingWorkerQueued = false;
            if (_disposed)
                return;

            var pending = _pendingBindings.ToArray();
            _pendingBindings.Clear();
            foreach (var owner in pending)
            {
                if (!_subscriptions.Keys.Any(key => ReferenceEquals(key.Owner, owner)))
                    continue;

                _changingPlacement = true;
                try
                {
                    using var change = Placements.PrepareBoundRefresh(owner);
                    if (change is null)
                        continue;
                    Present(change, isUpdate: true);
                    change.Commit();
                    ReconcileSubscriptions();
                }
                catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
                {
                    // The last committed snapshot survives presentation or destination failures.
                }
                finally
                {
                    _changingPlacement = false;
                }
            }
        }
    }

    private void DetachBindings()
    {
        foreach (var subscription in _subscriptions.Values)
            subscription.Dispose();
        _subscriptions.Clear();
        _pendingBindings.Clear();
    }
}
