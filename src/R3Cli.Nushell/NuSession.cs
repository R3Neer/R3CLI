using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

/// <summary>Owns the mounts and binding identities scoped to one bridge connection.</summary>
internal sealed class NuSession(JsonObject settings) : IDisposable
{
    private readonly BridgeSession _bridge = new(settings);
    private readonly Dictionary<string, (string Id, bool IsTask)> _mounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NuBindings.Projection> _bindings = new(StringComparer.Ordinal);

    /// <summary>Identifies this session for the lifetime of its view handles.</summary>
    internal string Id => _bridge.Id;

    /// <summary>Gets the selected output destination kind.</summary>
    internal string Destination => _bridge.Destination;

    /// <summary>Whether the bridge still accepts requests.</summary>
    internal bool IsOpen => _bridge.IsOpen;

    /// <summary>Gets a mount's kind, or null for a view that is new to this session.</summary>
    internal bool? MountedTask(string key) => _mounts.TryGetValue(key, out var mount) ? mount.IsTask : null;

    /// <summary>Resolves a view record to its handle on this connection.</summary>
    internal string? MountedId(string key) => _mounts.TryGetValue(key, out var mount) ? mount.Id : null;

    /// <summary>Whether this connection has an active projection of the state.</summary>
    internal bool HasBinding(string state) => IsOpen && _bindings.Values.Any(projection => projection.State == state);

    /// <summary>Publishes the rendered state projections for this connection in one batch.</summary>
    internal void UpdateBindings(string state, JsonElement value, EvaluateProjection evaluate)
    {
        if (!IsOpen)
            return;
        var updates = new JsonArray();
        foreach (var (id, projection) in _bindings)
        {
            if (projection.State == state)
            {
                updates.Add(new JsonObject
                {
                    ["binding"] = id,
                    ["input"] = NuPresentationInput.Prepare(NuBindings.Render(projection, value, evaluate))
                });
            }
        }
        if (updates.Count > 0)
            Request("bind-update", new JsonObject { ["updates"] = updates });
    }

    /// <summary>Sends a request and reconciles this connection's mount and binding acknowledgements.</summary>
    internal JsonObject Request(string operation, JsonObject fields, NuPlacement? placement = null)
    {
        var response = _bridge.Request(operation, fields);
        if (response["changes"] is not JsonObject changes)
            throw new BridgeRequestException("Bridge.InvalidResponse", "The bridge did not return placement changes.");

        foreach (var mount in changes["mounted"]!.AsArray())
            _mounts.Add(mount!["key"]!.GetValue<string>(),
                (mount["handle"]!.GetValue<string>(), mount["kind"]!.GetValue<string>() == "task"));

        foreach (var item in changes["detached"]!.AsArray())
            _bindings.Remove(item!.GetValue<string>());
        foreach (var item in changes["attached"]!.AsArray())
            _bindings.Add(item!["binding"]!.GetValue<string>(), placement!.Pending[item["key"]!.GetValue<string>()]);
        return response;
    }

    /// <inheritdoc />
    public void Dispose() => _bridge.Dispose();
}
