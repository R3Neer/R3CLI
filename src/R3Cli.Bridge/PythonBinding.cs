using System.Text.Json;
using R3Cli;
using R3Cli.Sessions;

namespace R3Cli.Bridge;

/// <summary>Holds the last rendered value of one remote binding occurrence.</summary>
internal sealed class PythonBinding(string key, string kind, ComponentDescription initial) : IBoundComponent
{
    /// <summary>Gets the client occurrence identifier.</summary>
    internal string Key { get; } = key;
    /// <summary>Gets the required component kind for later assignments.</summary>
    internal string Kind { get; } = kind;
    /// <summary>Gets or sets the latest validated snapshot.</summary>
    internal ComponentDescription Current { get; set; } = initial;
    /// <inheritdoc />
    public long Version { get; internal set; }

    /// <inheritdoc />
    public IComponent CaptureCurrent() => new Snapshot(Current);
    /// <inheritdoc />
    public ComponentDescription ToDescription() => BoundDescriptions.Capture(this);

    /// <inheritdoc />
    /// <remarks>The bridge explicitly refreshes validated batches on the session thread.</remarks>
    public IDisposable Subscribe(Action invalidate) => NoSubscription.Instance;

    /// <summary>Checks that a component can fill the declared binding slot.</summary>
    internal static bool Matches(string kind, string componentKind) =>
        kind == "view-content" ? componentKind == "view" : kind == componentKind;

    /// <summary>Reads a validated replacement for the expected slot kind.</summary>
    internal static ComponentDescription ReadUpdate(JsonElement input, string kind)
    {
        PresentationInput.CheckFields(input, ["mode", "document"], ["tableColumnCategories"]);
        if (input.GetProperty("mode").GetString() != "description")
            throw Invalid("Expected a description input for the binding update.", "/updates");

        var description = ComponentReader.Read(input).ToDescription();
        return Matches(kind, description.Kind) ? description
            : throw Invalid("The replacement does not match the binding kind.", "/updates");
    }

    /// <summary>Creates a protocol error for an invalid binding declaration or value.</summary>
    internal static SessionRequestError Invalid(string message, string path = "/bindings") =>
        new("Binding.Invalid", message, path);

    private sealed record Snapshot(ComponentDescription Description) : IComponent
    {
        public ComponentDescription ToDescription() => Description;
    }

    private sealed class NoSubscription : IDisposable
    {
        internal static readonly NoSubscription Instance = new();
        public void Dispose() { }
    }
}
