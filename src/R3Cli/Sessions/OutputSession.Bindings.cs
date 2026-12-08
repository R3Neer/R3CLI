namespace R3Cli.Sessions;

internal sealed partial class OutputSession
{
    private readonly Dictionary<(ViewHandle Owner, IBoundComponent Binding), IDisposable> _subscriptions = [];
    private readonly HashSet<ViewHandle> _pendingBindings = new(ReferenceEqualityComparer.Instance);
    private bool _bindingWorkerQueued;

    private void ReconcileSubscriptions()
    {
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
