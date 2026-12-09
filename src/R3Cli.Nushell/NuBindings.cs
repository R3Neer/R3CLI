using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

/// <summary>Owns native state values and the projections currently attached by the bridge.</summary>
internal sealed class NuBindings
{
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Projection> _attached = new(StringComparer.Ordinal);

    /// <summary>Whether the plugin must retain state handles before any presentation is mounted.</summary>
    internal bool HasStates => _values.Count != 0;

    /// <summary>Stores an original Nushell value and returns its identity.</summary>
    internal string Create(JsonElement value)
    {
        string id = Guid.NewGuid().ToString("N");
        _values.Add(id, value.Clone());
        return id;
    }

    /// <summary>Reads the current native value of a state.</summary>
    internal JsonElement Get(string state) => _values.TryGetValue(state, out var value) ? value
        : throw new BridgeRequestException("State.Unknown", "Expected a state created in this Nushell plugin.");

    /// <summary>Releases a state that has no active projections.</summary>
    internal void Release(string state)
    {
        if (_attached.Values.Any(projection => projection.State == state))
            throw new BridgeRequestException("State.Active", "Close or remove bound views before releasing their state.");
        if (!_values.Remove(state))
            throw new BridgeRequestException("State.Unknown", "Expected a state created in this Nushell plugin.");
    }

    /// <summary>Stores an assignment, then publishes one batch for its active projections.</summary>
    internal void Set(string state, JsonElement value, BridgeSession? session, EvaluateProjection evaluate)
    {
        Get(state);
        _values[state] = value.Clone();
        if (session is { IsOpen: true })
        {
            var updates = new JsonArray();
            foreach (var (id, projection) in _attached)
            {
                if (projection.State != state)
                    continue;
                updates.Add(new JsonObject
                {
                    ["binding"] = id,
                    ["input"] = NuPresentationInput.Prepare(Render(projection, value, evaluate))
                });
            }
            if (updates.Count > 0)
                Apply(session.Request("bind-update", new JsonObject { ["updates"] = updates }));
        }
    }

    /// <summary>Renders a binding occurrence and registers its placement for a live operation.</summary>
    internal JsonNode Render(JsonObject authored, object[] path, NuPlacement placement)
    {
        string state = StateId(authored["_r3cliState"]);
        string kind = authored["kind"]?.GetValue<string>() ?? throw Invalid("Expected a binding component kind.");
        var projection = new Projection(state, kind == "view" ? "view-content" : kind,
            authored["_r3cliProjection"] ?? throw Invalid("Expected a Nushell projection closure."));
        var rendered = Render(projection, Get(state), placement.Evaluate);
        if (placement.IsLive)
        {
            string key = Guid.NewGuid().ToString("N");
            placement.Projections.Add(new JsonObject
            {
                ["key"] = key,
                ["kind"] = projection.Kind,
                ["path"] = NuPresentationInput.PathArray(path)
            });
            placement.Pending.Add(key, projection);
        }
        return rendered;
    }

    /// <summary>Reconciles projection lifetimes using a successful response.</summary>
    internal void Apply(JsonObject response, NuPlacement? placement = null)
    {
        if (response["changes"] is not JsonObject changes)
            return;
        foreach (var item in changes["detached"]!.AsArray())
            _attached.Remove(item!.GetValue<string>());
        foreach (var item in changes["attached"]!.AsArray())
            _attached.Add(item!["binding"]!.GetValue<string>(), placement!.Pending[item["key"]!.GetValue<string>()]);
    }

    /// <summary>Releases placements from the previous connection while preserving local state.</summary>
    internal void ClearPlacements() => _attached.Clear();

    /// <summary>Extracts the identity of a state from its public handle.</summary>
    internal static string StateId(JsonNode? value) => (value as JsonObject)?["_r3cliStateId"]?.GetValue<string>()
        ?? throw new BridgeRequestException("State.Invalid", "Expected a value created by r3cli state.");

    private static JsonNode Render(Projection projection, JsonElement value, EvaluateProjection evaluate)
    {
        var rendered = NuValues.Read(evaluate(projection.Closure, value));
        string kind = projection.Kind == "view-content" ? "view" : projection.Kind;
        if (rendered is not JsonObject component || component["kind"]?.GetValue<string>() != kind)
            throw Invalid($"The projection must produce a {kind} component.");
        if (HasLivePlacement(component))
            throw Invalid("A projection cannot create another binding or mounted view.");
        return component;
    }

    private static bool HasLivePlacement(JsonNode? node) => node switch
    {
        JsonObject record => record.ContainsKey("_r3cliProjection") || record.ContainsKey("_r3cliMount")
            || record.Any(property => HasLivePlacement(property.Value)),
        JsonArray array => array.Any(HasLivePlacement),
        _ => false
    };

    private static BridgeRequestException Invalid(string message) => new("Binding.Invalid", message);

    /// <summary>Describes the native projection for one mounted occurrence.</summary>
    internal sealed record Projection(string State, string Kind, JsonNode Closure);
}

/// <summary>Evaluates a projection in the calling Nushell engine with its original native state value.</summary>
internal delegate JsonElement EvaluateProjection(JsonNode closure, JsonElement value);

/// <summary>Collects the live placements and pending acknowledgements for a presentation request.</summary>
internal sealed class NuPlacement(NuBindings bindings, EvaluateProjection evaluate, Func<string, bool?>? mountedKind = null)
{
    /// <summary>Provides native state and projection lookup for this request.</summary>
    internal NuBindings Bindings { get; } = bindings;
    /// <summary>Runs a closure in the Nushell engine.</summary>
    internal EvaluateProjection Evaluate { get; } = evaluate;
    /// <summary>Whether this request creates live placements.</summary>
    internal bool IsLive => mountedKind is not null;
    /// <summary>Gets the existing mount kind, or null if the mount is new.</summary>
    internal bool? MountedTask(string key) => mountedKind?.Invoke(key);
    /// <summary>Contains mount annotations indexed by presentation path.</summary>
    internal JsonArray Mounts { get; } = new();
    /// <summary>Contains binding annotations indexed by presentation path.</summary>
    internal JsonArray Projections { get; } = new();
    /// <summary>Holds the projections awaiting the bridge's attachment acknowledgement.</summary>
    internal Dictionary<string, NuBindings.Projection> Pending { get; } = new(StringComparer.Ordinal);
}
