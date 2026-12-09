using System.Text;
using System.Text.Json;
using R3Cli;
using R3Cli.Sessions;

namespace R3Cli.Bridge;

internal sealed partial class PythonProtocolSession(JsonFrames frames)
{
    private const long MaximumRequestId = 9_007_199_254_740_991;
    private readonly Dictionary<string, RemoteHandle> _handles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PythonMount?> _mounts = new(StringComparer.Ordinal);
    private readonly List<RemoteHandle> _live = [];
    private OutputScope? _scope;
    private StreamWriter? _capture;
    private long _lastId;
    private long _nextHandle;
    private bool _finished;

    internal int Run()
    {
        try
        {
            while (!_finished)
            {
                string? line;
                try
                {
                    line = frames.Read();
                }
                catch (Exception error) when (error is InvalidDataException or DecoderFallbackException)
                {
                    Fail(null, new("Protocol.InvalidJson", "Expected a bounded UTF-8 JSON frame.", fatal: true));
                    break;
                }
                if (line is null)
                    break;
                Receive(line);
            }
        }
        finally
        {
            CloseOutput();
        }
        return 0;
    }

    private void Receive(string line)
    {
        long? id = null;
        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 256 });
            var request = document.RootElement;
            if (request.ValueKind == JsonValueKind.Object && request.TryGetProperty("id", out var requestId)
                && requestId.ValueKind == JsonValueKind.Number && requestId.TryGetInt64(out long candidate)
                && candidate is > 0 and <= MaximumRequestId)
                id = candidate;
            if (id is null || id.Value != _lastId + 1)
                throw new SessionRequestError("Protocol.InvalidId", "Expected the next request ID.", "/id", fatal: true);
            _lastId = id.Value;

            RejectDuplicateProperties(request);
            if (!request.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out int protocolVersion) || protocolVersion != 2)
                throw new SessionRequestError("Protocol.UnsupportedVersion", "Expected protocol version 2.", "/version", fatal: true);
            Dispatch(id.Value, request.GetProperty("op").GetString() ?? "", request);
        }
        catch (JsonException)
        {
            Fail(id, new("Protocol.InvalidJson", "Expected one UTF-8 JSON object.", fatal: true));
        }
        catch (SessionRequestError error)
        {
            Fail(id, error);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or KeyNotFoundException
            or FormatException or OverflowException)
        {
            Fail(id, new("Protocol.InvalidRequest", "The request does not match the session contract."));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Fail(id, new("Output.Invalid", error.Message));
        }
    }

    private void Dispatch(long id, string operation, JsonElement request)
    {
        ValidateFields(operation, request);
        if (operation == "open")
        {
            if (_scope is not null)
                throw new SessionRequestError("Session.AlreadyOpen", "The session is already open.");
            OpenOutput(request);
            Reply(id, operation);
            return;
        }
        if (_scope is null)
            throw new SessionRequestError("Session.NotOpen", "Open the session before sending other operations.");

        switch (operation)
        {
            case "show":
            case "update":
                Place(id, operation, request);
                break;
            case "close":
            case "remove":
                ChangeLifetime(id, operation, FindHandle(request));
                break;
            case "close-session":
                CloseOutput();
                Reply(id, operation);
                _finished = true;
                break;
            case "finish-task":
                FinishTask(id, operation, request);
                break;
            case "bind-update":
                UpdateBindings(id, operation, request);
                break;
        }
    }

    private void Place(long id, string operation, JsonElement request)
    {
        RemoteHandle? existing = operation == "update" ? FindHandle(request) : null;
        if (existing is { Status: not ViewState.Active })
            throw ViewError(existing.Status);
        bool task = existing?.IsTask ?? request.GetProperty("rootKind").GetString() switch
        {
            "task" => true,
            "view" => false,
            _ => throw new SessionRequestError("Protocol.InvalidRequest", "Invalid root kind.", "/rootKind")
        };

        var placement = new PythonPlacement(request, FindMount);
        var inputs = placement.ReadInputs(request.GetProperty("inputs"));
        if (task && (inputs.Length != 1 || inputs[0].ToDescription().Kind is not ("activity-display" or "progress-display")))
            throw new SessionRequestError("Task.Expected", "Expected exactly one task display.", "/inputs");

        ValidateBindingKeys(placement.NewBindings);

        ViewHandle root;
        try
        {
            root = existing is null ? Output.Show((IEnumerable<IComponent>)inputs)
                : Output.Update(existing.View, (IEnumerable<IComponent>)inputs);
        }
        catch (ArgumentException error)
        {
            throw new SessionRequestError("Mount.Invalid", error.Message, "/mounts");
        }

        var handle = existing ?? Register(root, task);
        var mounted = new List<MountedChange>();
        foreach (var mount in placement.NewMounts)
        {
            var child = Register(mount.View.Handle, mount.IsTask, mount.Key);
            _mounts.Add(mount.Key, mount);
            mounted.Add(new(mount.Key, child.Id, mount.IsTask ? "task" : "view"));
        }
        frames.Write(new { version = 2, id, ok = true, op = operation, handle = handle.Id, changes = Changes(mounted, placement.NewBindings) });
    }

    private void FinishTask(long id, string operation, JsonElement request)
    {
        var handle = FindHandle(request);
        if (!handle.IsTask)
            throw new SessionRequestError("Task.Expected", "Expected a task handle.", "/handle");
        if (handle.Status != ViewState.Active)
            throw ViewError(handle.Status);

        var outcome = request.GetProperty("outcome").GetString() switch
        {
            "succeeded" => TaskState.Succeeded,
            "failed" => TaskState.Failed,
            "cancelled" => TaskState.Cancelled,
            _ => throw new SessionRequestError("Protocol.InvalidRequest", "Invalid task outcome.", "/outcome")
        };
        ComponentDescription? diagnostic = null;
        if (request.TryGetProperty("diagnostic", out var value))
        {
            if (outcome != TaskState.Failed)
                throw new SessionRequestError("Protocol.InvalidRequest", "Only failed tasks accept a diagnostic.", "/diagnostic");
            diagnostic = PresentationInput.ReadDiagnostic(value);
        }

        TaskProgress? progress = request.TryGetProperty("progress", out var counts)
            ? PresentationInput.ReadTaskProgress(counts) : null;

        _scope!.Session.FinishTaskDescription(handle.View, outcome, diagnostic, progress);
        frames.Write(new { version = 2, id, ok = true, op = operation, changes = Changes([]) });
    }

    private void ChangeLifetime(long id, string operation, RemoteHandle handle)
    {
        if (operation == "close")
            Output.Close(handle.View);
        else
        {
            try
            {
                Output.Remove(handle.View);
            }
            catch (InvalidOperationException)
            {
                throw ViewError(ViewState.Closed);
            }
        }
        frames.Write(new { version = 2, id, ok = true, op = operation, changes = Changes([]) });
    }

    private object Changes(List<MountedChange> mounted, IReadOnlyList<PythonBinding>? bindings = null)
    {
        var closed = new List<string>();
        var removed = new List<string>();
        var session = _scope!.Session;
        foreach (var handle in _live)
        {
            var state = session.GetViewState(handle.View);
            if (state == handle.Status)
                continue;
            (state == ViewState.Closed ? closed : removed).Add(handle.Id);
            handle.Status = state;
            if (state == ViewState.Removed && handle.Key is { } key)
                _mounts[key] = null;
        }
        _live.RemoveAll(handle => handle.Status == ViewState.Removed);
        var (attached, detached) = BindingChanges(bindings ?? []);
        return new { mounted, attached, closed, removed, detached };
    }

    private void OpenOutput(JsonElement request)
    {
        var destination = request.GetProperty("output");
        string? kind = destination.GetProperty("kind").GetString();
        if (kind is not ("stdout" or "stderr" or "file"))
            throw new SessionRequestError("Output.Invalid", "Expected stdout, stderr or file output.", "/output/kind");
        PresentationInput.CheckFields(destination, kind == "file" ? ["kind", "path"] : ["kind"]);

        OutputConfiguration settings;
        try
        {
            settings = OutputConfiguration.Default;
            if (request.TryGetProperty("config", out var config))
            {
                PresentationInput.CheckFields(config, [], ["path", "terminalBackground"]);
                if (config.TryGetProperty("path", out var path))
                    settings = OutputConfiguration.Load(AbsolutePath(path));
                if (config.TryGetProperty("terminalBackground", out var background))
                    settings = settings.WithTerminalBackground(background.GetString()
                        ?? throw new ArgumentException("Expected a terminal background."));
            }
        }
        catch (Exception error) when (error is ArgumentException or FormatException
            or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new SessionRequestError("Configuration.Invalid", error.Message, "/config");
        }

        if (kind is "stdout" or "stderr")
            _scope = Output.Use(kind == "stdout" ? StandardChannel.Stdout : StandardChannel.Stderr, settings);
        else
        {
            string path;
            try
            {
                path = AbsolutePath(destination.GetProperty("path"));
            }
            catch (ArgumentException error)
            {
                throw new SessionRequestError("Output.Invalid", error.Message, "/output/path");
            }
            _capture = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false))
            { NewLine = "\n" };
            _scope = Output.Use(_capture, settings);
        }
    }

    private void CloseOutput()
    {
        try
        {
            _scope?.Dispose();
            _scope = null;
        }
        finally
        {
            _capture?.Dispose();
            _capture = null;
        }
    }

    private PythonMount? FindMount(string key)
    {
        if (!_mounts.TryGetValue(key, out var mount))
            return null;
        return mount ?? throw new SessionRequestError("Mount.Invalid", "A removed view cannot be mounted again.", "/mounts");
    }

    private RemoteHandle Register(ViewHandle view, bool task, string? key = null)
    {
        string id = FormattableString.Invariant($"h{++_nextHandle}");
        var handle = new RemoteHandle(id, view, task, key);
        _handles.Add(id, handle);
        _live.Add(handle);
        return handle;
    }

    private RemoteHandle FindHandle(JsonElement request)
    {
        var id = request.GetProperty("handle").GetString();
        return id is not null && _handles.TryGetValue(id, out var handle) ? handle
            : throw new SessionRequestError("View.Unknown", "No view belongs to this handle.", "/handle");
    }

    private static SessionRequestError ViewError(ViewState state) => state == ViewState.Removed
        ? new("View.Removed", "The view was removed.", "/handle")
        : new("View.Closed", "The view is closed.", "/handle");

    private static string AbsolutePath(JsonElement value) =>
        value.GetString() is { } path && Path.IsPathFullyQualified(path) ? path
            : throw new ArgumentException("Expected an absolute path.");

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new SessionRequestError("Protocol.InvalidJson", "Duplicate JSON property.", fatal: true);
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
                RejectDuplicateProperties(item);
    }

    private static void ValidateFields(string operation, JsonElement request)
    {
        switch (operation)
        {
            case "open":
                PresentationInput.CheckFields(request, ["version", "id", "op", "output"], ["config"]);
                break;
            case "show":
                PresentationInput.CheckFields(request, ["version", "id", "op", "inputs", "rootKind"], ["mounts", "bindings"]);
                break;
            case "update":
                PresentationInput.CheckFields(request, ["version", "id", "op", "inputs", "handle"], ["mounts", "bindings"]);
                break;
            case "finish-task":
                PresentationInput.CheckFields(request, ["version", "id", "op", "handle", "outcome"], ["diagnostic", "progress"]);
                break;
            case "bind-update":
                PresentationInput.CheckFields(request, ["version", "id", "op", "updates"]);
                break;
            case "close":
            case "remove":
                PresentationInput.CheckFields(request, ["version", "id", "op", "handle"]);
                break;
            case "close-session":
                PresentationInput.CheckFields(request, ["version", "id", "op"]);
                break;
            default:
                throw new SessionRequestError("Protocol.InvalidRequest", "Unknown operation.", "/op");
        }
    }

    private void Reply(long id, string operation) => frames.Write(new { version = 2, id, ok = true, op = operation });

    private void Fail(long? id, SessionRequestError failure)
    {
        bool fatal = failure.Fatal || id is null;
        var error = new Dictionary<string, object>
        {
            ["code"] = failure.Code,
            ["message"] = failure.Message,
            ["fatal"] = fatal
        };
        if (failure.Path is { } path)
            error.Add("path", path);
        frames.Write(new { version = 2, id, ok = false, error });
        _finished = fatal;
    }

    private sealed record MountedChange(string key, string handle, string kind);
    private sealed record RemoteHandle(string Id, ViewHandle View, bool IsTask, string? Key)
    {
        internal ViewState Status { get; set; }
    }
}

internal sealed class SessionRequestError(string code, string message, string? path = null, bool fatal = false)
    : Exception(message)
{
    internal string Code { get; } = code;
    internal string? Path { get; } = path;
    internal bool Fatal { get; } = fatal;
}
