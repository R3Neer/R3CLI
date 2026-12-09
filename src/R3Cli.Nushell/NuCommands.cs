using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

internal sealed class NuCommands(bool hasStdout) : IDisposable
{
    private BridgeSession? _session;
    private readonly Dictionary<string, string> _mounted = new(StringComparer.Ordinal);

    /// <summary>Whether the plugin must remain running to preserve the implicit session.</summary>
    internal bool HasOpenSession => _session is { IsOpen: true };

    internal JsonNode? Run(
        string name,
        JsonElement span,
        JsonElement positional,
        JsonElement named,
        JsonElement? input)
    {
        JsonNode? incoming = input is { } value ? NuValues.Read(value) : null;
        switch (name)
        {
            case "r3cli show":
                {
                    var fields = Placement(incoming, positional, skip: 0);
                    fields["rootKind"] = "view";
                    string? output = ReadOutput(named);
                    if (_session is null || !_session.IsOpen)
                    {
                        _session?.Dispose();
                        _session = null;
                        _mounted.Clear();
                        _session = new BridgeSession(output ?? "stderr");
                    }
                    else if (output is not null && output != _session.Destination)
                        throw new BridgeRequestException("Output.AlreadySelected", "The R3CLI session already uses a different output channel.");
                    var response = _session.Request("show", fields);
                    RememberMounts(response);
                    return NuValues.Write(Handle(response, _session), span);
                }
            case "r3cli update":
                {
                    var (session, handle) = ResolveHandle(positional, null);
                    var fields = Placement(incoming, positional, skip: 1);
                    fields["handle"] = handle;
                    var response = session.Request("update", fields);
                    RememberMounts(response);
                    return NuValues.Write(Handle(response, session), span);
                }
            case "r3cli mounted-view":
                {
                    var view = OneInput(incoming, positional) as JsonObject;
                    string? key = view?["_r3cliMount"]?.GetValue<string>();
                    if (key is null)
                        throw new BridgeRequestException("View.Invalid", "Expected a View created with --mount.");
                    if (_session is not { IsOpen: true } session || !_mounted.TryGetValue(key, out string? id))
                        throw new BridgeRequestException("View.Unmounted", "Show the parent before requesting a mounted view handle.");
                    return NuValues.Write(Handle(id, session), span);
                }
            case "r3cli close":
            case "r3cli remove":
                {
                    var (session, handle) = ResolveHandle(positional, incoming);
                    session.Request(name == "r3cli close" ? "close" : "remove", new JsonObject { ["handle"] = handle });
                    return null;
                }
            case "r3cli to-json":
                string json = BridgeSession.NormalizeComponent(NuPresentationInput.Prepare(OneInput(incoming, positional)));
                return NuValues.Write(JsonValue.Create(json), span);
            case "r3cli from-json-result":
                return NuResultInput.Project(OneInput(incoming, positional), named, span);
            case "r3cli to-json-result":
            case "r3cli to-json-table-result":
            case "r3cli to-json-tree-result":
                string result = NuResultInput.Encode(name, OneInput(incoming, positional), named);
                return NuValues.Write(JsonValue.Create(result), span);
            default:
                throw new BridgeRequestException("Command.Unknown", $"Unknown plugin command '{name}'.");
        }
    }

    private static JsonNode? OneInput(JsonNode? pipeline, JsonElement positional)
    {
        if (positional.GetArrayLength() > 0)
        {
            if (pipeline is not null)
                throw new BridgeRequestException("Input.Invalid", "Supply the input either as an argument or in the pipeline.");
            return NuValues.Read(positional[0]);
        }
        return pipeline;
    }

    private (BridgeSession Session, string Id) ResolveHandle(JsonElement positional, JsonNode? input)
    {
        var handle = positional.GetArrayLength() > 0 ? NuValues.Read(positional[0]) : input;
        if (handle is not JsonObject record
            || record["session"] is not JsonValue key || !key.TryGetValue<string>(out string? sessionId)
            || record["handle"] is not JsonValue raw || !raw.TryGetValue<string>(out string? id)
            || string.IsNullOrEmpty(id))
            throw new BridgeRequestException("View.Invalid", "Expected an R3CLI view handle.");

        var session = _session;
        if (session is null || !session.IsOpen || session.Id != sessionId)
            throw new BridgeRequestException("Session.Closed", "The view belongs to a different or closed R3CLI session.");

        return (session, id);
    }

    private string? ReadOutput(JsonElement named)
    {
        foreach (var argument in named.EnumerateArray())
        {
            if (argument[0].GetProperty("item").GetString() != "output")
                continue;
            string? output = NuValues.Read(argument[1])?.GetValue<string>();
            if (output is not ("stdout" or "stderr"))
                throw new BridgeRequestException("Output.Invalid", "Choose stdout or stderr.");
            if (output == "stdout" && !hasStdout)
                throw new BridgeRequestException("Output.Unavailable", "Stdout requires Nushell plugin local socket mode.");
            return output;
        }
        return null;
    }

    private void RememberMounts(JsonObject response)
    {
        if (response["changes"]?["mounted"] is not JsonArray mounted)
            throw new BridgeRequestException("Bridge.InvalidResponse", "The bridge did not return mount changes.");
        foreach (var mount in mounted)
            _mounted.Add(mount!["key"]!.GetValue<string>(), mount["handle"]!.GetValue<string>());
    }

    private static JsonObject Handle(JsonObject response, BridgeSession session) =>
        Handle(response["handle"]?.GetValue<string>()
            ?? throw new BridgeRequestException("Bridge.InvalidResponse", "The bridge did not return a handle."), session);

    private static JsonObject Handle(string id, BridgeSession session) => new() { ["session"] = session.Id, ["handle"] = id };

    private static JsonObject Placement(JsonNode? pipeline, JsonElement positional, int skip)
    {
        var items = new JsonArray();
        var mounts = new JsonArray();
        if (pipeline is JsonArray list)
        {
            foreach (var item in list)
                Add(item);
        }
        else if (pipeline is not null)
            Add(pipeline);

        foreach (var argument in positional.EnumerateArray().Skip(skip))
            Add(NuValues.Read(argument));
        var fields = new JsonObject { ["inputs"] = items };
        if (mounts.Count > 0)
            fields["mounts"] = mounts;
        return fields;

        void Add(JsonNode? item) => items.Add(NuPresentationInput.Prepare(item, mounts, items.Count));
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }
}
