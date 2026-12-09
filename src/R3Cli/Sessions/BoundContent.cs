using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace R3Cli.Sessions;

/// <summary>Exposes a state-backed component to the mounted view that owns its subscription.</summary>
/// <remarks>Exporting a description reads the value without subscribing.</remarks>
internal interface IBoundComponent : IComponent
{
    /// <summary>Gets the version of the source. It advances on assignment.</summary>
    long Version { get; }

    /// <summary>Builds a component from the current state without subscribing.</summary>
    IComponent CaptureCurrent();

    /// <summary>Registers a callback for future assignments.</summary>
    /// <param name="invalidate">The callback that marks the owning view for refresh.</param>
    /// <returns>A subscription that the mounting session disposes when the binding leaves its active view.</returns>
    IDisposable Subscribe(Action invalidate);
}

/// <summary>Adapts observable state to a component that can be captured and mounted.</summary>
/// <typeparam name="T">The type of the observable value.</typeparam>
/// <typeparam name="TComponent">The ordinary component constructed from that value.</typeparam>
internal class BoundComponent<T, TComponent> : IBoundComponent where TComponent : class, IComponent
{
    private readonly State<T> _source;
    private readonly Func<T, TComponent> _build;

    /// <summary>Associates the state with a factory invoked when its presentation needs to be captured.</summary>
    internal BoundComponent(State<T> source, Func<T, TComponent> build)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _build = build ?? throw new ArgumentNullException(nameof(build));
    }

    /// <inheritdoc />
    public long Version => _source.Version;
    /// <inheritdoc />
    public IComponent CaptureCurrent() => Capture();
    /// <inheritdoc />
    public IDisposable Subscribe(Action invalidate) => _source.Subscribe(invalidate);
    /// <inheritdoc />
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

/// <summary>Projects observable state into a message body suitable for composing symbol messages.</summary>
/// <typeparam name="T">The type of the observable value.</typeparam>
/// <param name="source">The value observed by the message body.</param>
/// <param name="build">The factory for a message body at the current value.</param>
internal sealed class BoundMessageBody<T>(State<T> source, Func<T, IMessageBody> build)
    : BoundComponent<T, IMessageBody>(source, build), IMessageBody
{
    /// <inheritdoc />
    public string Value => Capture().Value;
}

/// <summary>Associates description records with their source bindings and capture versions without changing the portable description.</summary>
internal static class BoundDescriptions
{
    private static readonly ConditionalWeakTable<PortableValue.Record, Registration> Registrations = new();

    [ThreadStatic]
    private static HashSet<IBoundComponent>? _capturing;

    /// <summary>Finds the binding associated with the exact captured record.</summary>
    internal static IBoundComponent? Find(PortableValue.Record record) =>
        Registrations.TryGetValue(record, out var registration) ? registration.Binding : null;

    /// <summary>Checks whether the record still reflects the current version of its bound value.</summary>
    internal static bool IsCurrent(PortableValue.Record record) =>
        Registrations.TryGetValue(record, out var registration) && registration.Version == registration.Binding.Version;

    /// <summary>Captures one binding and registers the state version used for refresh.</summary>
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

    /// <summary>Registers a validated remote snapshot as the current value of a mounted binding.</summary>
    internal static void Attach(PortableValue.Record record, IBoundComponent binding) =>
        Registrations.Add(record, new Registration(binding, binding.Version));

    /// <summary>Preserves a source record's binding metadata when building a replacement description.</summary>
    internal static void Copy(PortableValue.Record source, PortableValue.Record target)
    {
        if (Registrations.TryGetValue(source, out var registration))
            Registrations.Add(target, registration);
    }

    /// <summary>Recaptures stale bound content in a description and its nested fields.</summary>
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
