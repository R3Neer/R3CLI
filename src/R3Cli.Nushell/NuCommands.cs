using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

internal sealed class NuCommands : IDisposable
{
    private BridgeSession? _session;

    internal JsonNode? Run(
        string name,
        JsonElement span,
        JsonElement positional,
        JsonElement named,
        JsonElement? input,
        Action<bool> setGcDisabled)
    {
        JsonNode? incoming = input is { } value ? NuValues.Read(value) : null;
        switch (name)
        {
            case "r3cli show":
                {
                    JsonArray items = Inputs(incoming, positional, skip: 0);
                    if (_session is null || !_session.IsOpen)
                    {
                        _session?.Dispose();
                        _session = null;
                        _session = new BridgeSession();
                        setGcDisabled(true);
                    }
                    var response = _session.Request("show", new JsonObject { ["inputs"] = items });
                    return NuValues.Write(Handle(response, _session), span);
                }
            case "r3cli update":
                {
                    var (session, handle) = ResolveHandle(positional, null);
                    JsonArray items = Inputs(incoming, positional, skip: 1);
                    var response = session.Request("update", new JsonObject { ["handle"] = handle, ["inputs"] = items });
                    return NuValues.Write(Handle(response, session), span);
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

    private static JsonObject Handle(JsonObject response, BridgeSession session) => new()
    {
        ["session"] = session.Id,
        ["handle"] = response["handle"]?.DeepClone()
            ?? throw new BridgeRequestException("Bridge.InvalidResponse", "The bridge did not return a handle.")
    };

    private static JsonArray Inputs(JsonNode? pipeline, JsonElement positional, int skip)
    {
        var items = new JsonArray();
        if (pipeline is JsonArray list)
        {
            foreach (var item in list)
                items.Add(NuPresentationInput.Prepare(item));
        }
        else if (pipeline is not null)
            items.Add(NuPresentationInput.Prepare(pipeline));

        foreach (var argument in positional.EnumerateArray().Skip(skip))
            items.Add(NuPresentationInput.Prepare(NuValues.Read(argument)));
        return items;
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }
}
