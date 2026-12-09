using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

internal sealed class NuCommands(bool hasStdout) : IDisposable
{
    private BridgeSession? _session;
    private readonly Dictionary<string, (string Id, bool IsTask)> _mounted = new(StringComparer.Ordinal);
    private readonly NuBindings _bindings = new();

    /// <summary>Whether the plugin owns a live session or native state handles.</summary>
    internal bool KeepAlive => _session is { IsOpen: true } || _bindings.HasStates;

    internal JsonNode? Run(
        string name,
        JsonElement span,
        JsonElement positional,
        JsonElement named,
        JsonElement? input,
        EvaluateProjection evaluate)
    {
        JsonNode? incoming = input is { } value ? NuValues.Read(value) : null;
        switch (name)
        {
            case "r3cli state":
                return NuValues.Write(new JsonObject { ["_r3cliStateId"] = _bindings.Create(positional[0]) }, span);
            case "r3cli get-state":
                return JsonNode.Parse(_bindings.Get(NuBindings.StateId(OneInput(incoming, positional))).GetRawText());
            case "r3cli set-state":
                _bindings.Set(NuBindings.StateId(NuValues.Read(positional[0])), positional[1], _session, evaluate);
                return null;
            case "r3cli release-state":
                _bindings.Release(NuBindings.StateId(OneInput(incoming, positional)));
                return null;
            case "r3cli start-session":
                if (_session is { IsOpen: true })
                    throw new BridgeRequestException("Session.AlreadyOpen", "Stop the current R3CLI session before starting another.");
                OpenSession(named);
                return null;
            case "r3cli stop-session":
                StopSession();
                return null;
            case "r3cli show":
                {
                    if (_session is not { IsOpen: true })
                    {
                        _mounted.Clear();
                        _bindings.ClearPlacements();
                    }
                    var placement = new NuPlacement(_bindings, evaluate, MountedTask);
                    var fields = Placement(incoming, positional, skip: 0, placement);
                    var rendered = fields["inputs"]!.AsArray();
                    string? kind = rendered.Count == 1
                        ? (rendered[0]?["document"] ?? rendered[0])?["component"]?["kind"]?.GetValue<string>() : null;
                    fields["rootKind"] = Named(named, "task").HasValue || kind is "activity-display" or "progress-display"
                        ? "task" : "view";
                    string? output = ReadOutput(named);
                    var session = _session is { IsOpen: true } active ? active : OpenSession(named);
                    if (output is not null && output != session.Destination)
                        throw new BridgeRequestException("Output.AlreadySelected", "The R3CLI session already uses a different output channel.");
                    var response = session.Request("show", fields);
                    RememberMounts(response);
                    _bindings.Apply(response, placement);
                    return NuValues.Write(Handle(response, session), span);
                }
            case "r3cli update":
                {
                    var (session, handle) = ResolveHandle(positional, null);
                    var placement = new NuPlacement(_bindings, evaluate, MountedTask);
                    var fields = Placement(incoming, positional, skip: 1, placement);
                    fields["handle"] = handle;
                    var response = session.Request("update", fields);
                    RememberMounts(response);
                    _bindings.Apply(response, placement);
                    return NuValues.Write(Handle(response, session), span);
                }
            case "r3cli mounted-view":
                {
                    var view = OneInput(incoming, positional) as JsonObject;
                    string? key = view?["_r3cliMount"]?.GetValue<string>();
                    if (key is null)
                        throw new BridgeRequestException("View.Invalid", "Expected a View created with --mount.");
                    if (_session is not { IsOpen: true } session || !_mounted.TryGetValue(key, out var mounted))
                        throw new BridgeRequestException("View.Unmounted", "Show the parent before requesting a mounted view handle.");
                    return NuValues.Write(Handle(mounted.Id, session), span);
                }
            case "r3cli close":
            case "r3cli remove":
                {
                    var (session, handle) = ResolveHandle(positional, incoming);
                    _bindings.Apply(session.Request(name == "r3cli close" ? "close" : "remove", new JsonObject { ["handle"] = handle }));
                    return null;
                }
            case "r3cli finish-task":
                FinishTask(positional, named);
                return null;
            case "r3cli to-json":
                string json = BridgeSession.NormalizeComponent(NuPresentationInput.Prepare(OneInput(incoming, positional),
                    new NuPlacement(_bindings, evaluate)));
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

    private void FinishTask(JsonElement positional, JsonElement named)
    {
        var (session, handle) = ResolveHandle(positional, null);
        string? outcome = NuValues.Read(positional[1])?.GetValue<string>();
        if (outcome is not ("succeeded" or "failed" or "cancelled"))
            throw new BridgeRequestException("Task.InvalidOutcome", "Choose succeeded, failed or cancelled.");
        var fields = new JsonObject { ["handle"] = handle, ["outcome"] = outcome };
        if (Named(named, "progress") is { } progress)
            fields["progress"] = NuValues.Read(progress);
        if (Named(named, "diagnostic") is { } diagnostic)
        {
            if (outcome != "failed")
                throw new BridgeRequestException("Task.InvalidDiagnostic", "Only a failed task accepts a diagnostic.");
            var prepared = NuPresentationInput.Prepare(NuValues.Read(diagnostic));
            fields["diagnostic"] = prepared["document"]?["component"]?.DeepClone();
        }
        _bindings.Apply(session.Request("finish-task", fields));
    }

    private static JsonElement? Named(JsonElement named, string name)
    {
        foreach (var argument in named.EnumerateArray())
            if (argument[0].GetProperty("item").GetString() == name)
                return argument[1];
        return null;
    }

    private BridgeSession OpenSession(JsonElement named)
    {
        StopSession();
        string? channel = ReadOutput(named);
        var destination = new JsonObject { ["kind"] = channel ?? "stderr" };
        if (Named(named, "output-file") is { } outputFile)
        {
            if (channel is not null)
                throw new BridgeRequestException("Output.Invalid", "Choose either an output channel or an output file.");
            destination = new JsonObject { ["kind"] = "file", ["path"] = AbsolutePath(NuValues.Read(outputFile)) };
        }

        var settings = new JsonObject { ["output"] = destination };
        if (Named(named, "configuration") is { } option)
        {
            if (NuValues.Read(option) is not JsonObject record || record["_r3cliOutputConfiguration"]?.GetValue<bool>() != true)
                throw new BridgeRequestException("Configuration.Invalid", "Expected preferences from r3cli output-configuration.");
            var config = new JsonObject();
            if (record["path"] is { } path)
                config["path"] = AbsolutePath(path);
            if (record["terminalBackground"] is { } background)
                config["terminalBackground"] = background.DeepClone();
            settings["config"] = config;
        }

        return _session = new BridgeSession(settings);
    }

    private static string AbsolutePath(JsonNode? value) =>
        value?.GetValue<string>() is { } path && Path.IsPathFullyQualified(path) ? path
            : throw new BridgeRequestException("Output.Invalid", "Expected an absolute path. Use path expand in Nushell.");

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
            _mounted.Add(mount!["key"]!.GetValue<string>(),
                (mount["handle"]!.GetValue<string>(), mount["kind"]!.GetValue<string>() == "task"));
    }

    private bool? MountedTask(string key) => _mounted.TryGetValue(key, out var mount) ? mount.IsTask : null;

    private static JsonObject Handle(JsonObject response, BridgeSession session) =>
        Handle(response["handle"]?.GetValue<string>()
            ?? throw new BridgeRequestException("Bridge.InvalidResponse", "The bridge did not return a handle."), session);

    private static JsonObject Handle(string id, BridgeSession session) => new() { ["session"] = session.Id, ["handle"] = id };

    private static JsonObject Placement(JsonNode? pipeline, JsonElement positional, int skip, NuPlacement placement)
    {
        var items = new JsonArray();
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
        if (placement.Mounts.Count > 0)
            fields["mounts"] = placement.Mounts;
        if (placement.Projections.Count > 0)
            fields["bindings"] = placement.Projections;
        return fields;

        void Add(JsonNode? item) => items.Add(NuPresentationInput.Prepare(item, placement, items.Count));
    }

    private void StopSession()
    {
        _session?.Dispose();
        _session = null;
        _mounted.Clear();
        _bindings.ClearPlacements();
    }

    public void Dispose() => StopSession();
}
