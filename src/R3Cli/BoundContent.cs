using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace R3Cli;

public sealed class State<T>(T value)
{
    private readonly Lock _gate = new();
    private T _value = value;
    private long _version;
    private Action? _changed;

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

            changed?.Invoke();
        }
    }

    internal long Version
    {
        get
        {
            lock (_gate)
                return _version;
        }
    }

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

        internal void Notify() => Volatile.Read(ref _invalidate)?.Invoke();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _invalidate, null) is not null)
                state.Unsubscribe(Notify);
        }
    }
}

internal interface IBoundComponent : IComponent
{
    long Version { get; }
    IComponent CaptureCurrent();
    IDisposable Subscribe(Action invalidate);
}

internal class BoundComponent<T, TComponent> : IBoundComponent where TComponent : class, IComponent
{
    private readonly State<T> _source;
    private readonly Func<T, TComponent> _build;

    internal BoundComponent(State<T> source, Func<T, TComponent> build)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _build = build ?? throw new ArgumentNullException(nameof(build));
    }

    public long Version => _source.Version;
    public IComponent CaptureCurrent() => Capture();
    public IDisposable Subscribe(Action invalidate) => _source.Subscribe(invalidate);
    public ComponentDescription ToDescription() => BoundDescriptions.Capture(this);

    protected TComponent Capture()
    {
        TComponent result;
        try
        {
            result = _build(_source.Value);
        }
        catch (Exception exception)
        {
            throw new ArgumentException("Could not build a component from the bound value.", exception);
        }

        return result is not null and not IBoundComponent ? result
            : throw new ArgumentException("A bound builder must return a non-null ordinary component.");
    }
}

internal sealed class BoundMessageBody<T>(State<T> source, Func<T, IMessageBody> build)
    : BoundComponent<T, IMessageBody>(source, build), IMessageBody
{
    public string Value => Capture().Value;
}

internal static class BoundDescriptions
{
    private static readonly ConditionalWeakTable<PortableValue.Record, Registration> Registrations = new();

    [ThreadStatic]
    private static HashSet<IBoundComponent>? _capturing;

    internal static IBoundComponent? Find(PortableValue.Record record) =>
        Registrations.TryGetValue(record, out var registration) ? registration.Binding : null;

    internal static bool IsCurrent(PortableValue.Record record) =>
        Registrations.TryGetValue(record, out var registration) && registration.Version == registration.Binding.Version;

    internal static ComponentDescription Capture(IBoundComponent binding)
    {
        var active = _capturing ??= new HashSet<IBoundComponent>(ReferenceEqualityComparer.Instance);
        if (!active.Add(binding))
            throw new ArgumentException("A bound component cannot contain its own binding.");

        try
        {
            // Recording the version before capture means a concurrent assignment can only trigger an extra read.
            long version = binding.Version;
            var description = binding.CaptureCurrent().ToDescription();
            var fields = new PortableValue.Record(description.Fields.Fields);
            Registrations.Add(fields, new Registration(binding, version));
            return description with { Fields = fields };
        }
        finally
        {
            active.Remove(binding);
        }
    }

    internal static void Copy(PortableValue.Record source, PortableValue.Record target)
    {
        if (Registrations.TryGetValue(source, out var registration))
            Registrations.Add(target, registration);
    }

    internal static ComponentDescription RefreshStale(ComponentDescription description)
    {
        if (StaleBinding(description.Fields) is { } binding)
            description = Capture(binding);

        var fields = RefreshFields(description.Fields);
        return ReferenceEquals(fields, description.Fields) ? description : description with { Fields = fields };
    }

    private static IBoundComponent? StaleBinding(PortableValue.Record record) =>
        Registrations.TryGetValue(record, out var registration) && registration.Version != registration.Binding.Version
            ? registration.Binding : null;

    private static PortableValue RefreshValue(PortableValue value) => value switch
    {
        PortableValue.Record record => RefreshFields(StaleBinding(record) is { } binding
            ? Description.AsRecord(Capture(binding)) : record),
        PortableValue.Sequence sequence => RefreshSequence(sequence),
        _ => value
    };

    private static PortableValue.Record RefreshFields(PortableValue.Record record)
    {
        var fields = record.Fields;
        foreach (var (name, value) in record.Fields)
        {
            var refreshed = RefreshValue(value);
            if (!ReferenceEquals(refreshed, value))
                fields = fields.Remove(name).Add(name, refreshed);
        }

        if (ReferenceEquals(record.Fields, fields))
            return record;

        var updated = new PortableValue.Record(fields);
        Copy(record, updated);
        return updated;
    }

    private static PortableValue.Sequence RefreshSequence(PortableValue.Sequence sequence)
    {
        ImmutableArray<PortableValue>.Builder? updated = null;
        for (int index = 0; index < sequence.Items.Length; index++)
        {
            var current = sequence.Items[index];
            var refreshed = RefreshValue(current);
            if (ReferenceEquals(refreshed, current))
                continue;

            updated ??= sequence.Items.ToBuilder();
            updated[index] = refreshed;
        }

        return updated is null ? sequence : new PortableValue.Sequence(updated.MoveToImmutable());
    }

    private sealed record Registration(IBoundComponent Binding, long Version);
}
