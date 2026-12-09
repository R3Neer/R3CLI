namespace R3Cli;

/// <summary>Stores the current value for bound components and notifies mounted views on assignment.</summary>
/// <typeparam name="T">The type stored in the state.</typeparam>
/// <param name="value">The initial state value.</param>
public sealed class State<T>(T value)
{
    private readonly Lock _gate = new();
    private T _value = value;
    private long _version;
    private Action? _changed;

    /// <summary>Gets or replaces the current value. Assigning schedules refreshes for active bindings.</summary>
    public T Value
    {
        get
        {
            lock (_gate)
                return _value;
        }
        set
        {
            Action? changed;
            lock (_gate)
            {
                _value = value;
                _version = unchecked(_version + 1);
                changed = _changed;
            }

            // Invoke session callbacks after releasing the state lock.
            changed?.Invoke();
        }
    }

    /// <summary>Gets the revision used to detect descriptions captured before the current assignment.</summary>
    internal long Version
    {
        get
        {
            lock (_gate)
                return _version;
        }
    }

    /// <summary>Registers a callback for future assignments and returns a subscription that removes it.</summary>
    internal IDisposable Subscribe(Action invalidate)
    {
        ArgumentNullException.ThrowIfNull(invalidate);
        var subscription = new Subscription(this, invalidate);
        lock (_gate)
            _changed += subscription.Notify;
        return subscription;
    }

    private void Unsubscribe(Action notify)
    {
        lock (_gate)
            _changed -= notify;
    }

    private sealed class Subscription(State<T> state, Action invalidate) : IDisposable
    {
        private Action? _invalidate = invalidate;

        /// <summary>Invokes the callback if its subscription is still active.</summary>
        internal void Notify() => Volatile.Read(ref _invalidate)?.Invoke();

        /// <summary>Disables the callback and unregisters it from the source state.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _invalidate, null) is not null)
                state.Unsubscribe(Notify);
        }
    }
}
