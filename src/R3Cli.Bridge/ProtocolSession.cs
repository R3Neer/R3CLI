using System.Text.Json;
using R3Cli;

namespace R3Cli.Bridge;

internal sealed class ProtocolSession(TextReader input, TextWriter output,
    Func<OutputScope> openOutput)
{
    private readonly Dictionary<string, MountedHandle> _handles = new(StringComparer.Ordinal);
    private readonly HashSet<long> _requestIds = [];
    private OutputScope? _scope;
    private long _nextHandle;
    private bool _finished;

    internal int Run()
    {
        output.NewLine = "\n";
        try
        {
            while (!_finished && input.ReadLine() is { } line)
                Receive(line);
        }
        finally
        {
            _scope?.Dispose();
            _handles.Clear();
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
            if (request.ValueKind == JsonValueKind.Object
                && request.TryGetProperty("id", out var requestId) && requestId.ValueKind == JsonValueKind.Number
                && requestId.TryGetInt64(out long value) && value is > 0 and <= 9_007_199_254_740_991L)
                id = value;

            if (id is null)
                throw new RequestError("Protocol.InvalidRequest", "A valid request ID is required.", "/id");
            if (!_requestIds.Add(id.Value))
                throw new RequestError("Protocol.DuplicateId", "The request ID has already been used.", "/id");

            if (!request.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out int protocolVersion) || protocolVersion != 1)
                throw new RequestError("Protocol.UnsupportedVersion", "Expected protocol version 1.", "/version");

            if (!request.TryGetProperty("op", out var operation) || operation.ValueKind != JsonValueKind.String)
                throw new RequestError("Protocol.InvalidRequest", "An operation is required.", "/op");

            Dispatch(id.Value, operation.GetString()!, request);
        }
        catch (JsonException)
        {
            Fail(id, "Protocol.InvalidJson", "Expected a JSON request.");
        }
        catch (RequestError error)
        {
            Fail(id, error.Code, error.Message, error.Path);
        }
    }

    private void Dispatch(long id, string operation, JsonElement request)
    {
        ValidateFields(operation, request);

        if (operation == "open")
        {
            if (_scope is not null)
                throw new RequestError("Session.AlreadyOpen", "The session is already open.", "/op");

            var destination = request.GetProperty("output");
            if (destination.ValueKind != JsonValueKind.String || destination.GetString() != "stderr")
                throw new RequestError("Protocol.InvalidRequest", "The session destination must be stderr.", "/output");

            try
            {
                _scope = openOutput();
            }
            catch (OutputConfigurationException error)
            {
                throw new RequestError("Configuration.Invalid", error.Message);
            }
            catch (ArgumentException error)
            {
                throw new RequestError("Configuration.Invalid", error.Message);
            }

            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new RequestError("Output.Invalid", error.Message);
            }
            Reply(id, operation);
            return;
        }

        if (_scope is null)
            throw new RequestError("Session.NotOpen", "Open the session before sending other operations.", "/op");

        switch (operation)
        {
            case "show":
                var components = ReadInputs(request);
                var view = Present(() => Output.Show((IEnumerable<IComponent>)components));
                string newId = FormattableString.Invariant($"v{++_nextHandle}");
                _handles.Add(newId, new MountedHandle(view));
                Reply(id, operation, newId);
                break;
            case "update":
                var (handleId, mounted) = FindHandle(request);
                if (mounted.Removed)
                    throw new RequestError("View.Removed", "The view was removed.", "/handle");
                if (mounted.Closed)
                    throw new RequestError("View.Closed", "The view is closed.", "/handle");
                var replacements = ReadInputs(request);
                Present(() => Output.Update(mounted.View, (IEnumerable<IComponent>)replacements));
                Reply(id, operation, handleId);
                break;
            case "close":
                var (_, closed) = FindHandle(request);
                Output.Close(closed.View);
                closed.Closed = true;
                Reply(id, operation);
                break;
            case "remove":
                var (_, removed) = FindHandle(request);
                Output.Remove(removed.View);
                removed.Removed = true;
                Reply(id, operation);
                break;
            case "close-session":
                _scope.Dispose();
                _scope = null;
                Reply(id, operation);
                _finished = true;
                break;
        }
    }

    private static void ValidateFields(string operation, JsonElement request)
    {
        string[] fields = operation switch
        {
            "open" => ["version", "id", "op", "output"],
            "show" => ["version", "id", "op", "inputs"],
            "update" => ["version", "id", "op", "handle", "inputs"],
            "close" or "remove" => ["version", "id", "op", "handle"],
            "close-session" => ["version", "id", "op"],
            _ => throw new RequestError("Protocol.InvalidOperation", "Unknown operation.", "/op")
        };

        var remaining = fields.ToHashSet(StringComparer.Ordinal);
        foreach (var field in request.EnumerateObject())
        {
            if (!remaining.Remove(field.Name))
                throw new RequestError("Protocol.InvalidRequest", "The request contains an unexpected or duplicate field.");
        }
        if (remaining.Count != 0)
            throw new RequestError("Protocol.InvalidRequest", "A required request field is missing.", $"/{remaining.First()}");
    }

    private static ViewHandle Present(Func<ViewHandle> present)
    {
        try
        {
            return present();
        }
        catch (ArgumentException error)
        {
            throw new RequestError("Input.Invalid", error.Message, "/inputs");
        }
    }

    private static IComponent[] ReadInputs(JsonElement request)
    {
        var inputs = request.GetProperty("inputs");
        if (inputs.ValueKind != JsonValueKind.Array)
            throw new RequestError("Input.Invalid", "Expected an array of components.", "/inputs");

        var components = new IComponent[inputs.GetArrayLength()];
        int index = 0;
        foreach (var item in inputs.EnumerateArray())
        {
            try
            {
                components[index] = ComponentReader.Read(item);
            }
            catch (Exception error) when (error is JsonException or ArgumentException or FormatException
                or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or OverflowException)
            {
                throw new RequestError("Input.Invalid", "The component is invalid or unsupported by this host.", $"/inputs/{index}");
            }
            index++;
        }
        return components;
    }

    private (string Id, MountedHandle Handle) FindHandle(JsonElement request)
    {
        var handle = request.GetProperty("handle");
        if (handle.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(handle.GetString()))
            throw new RequestError("Protocol.InvalidRequest", "A handle is required.", "/handle");

        string id = handle.GetString()!;
        return _handles.TryGetValue(id, out var mounted) ? (id, mounted)
            : throw new RequestError("View.Unknown", "No view belongs to that handle.", "/handle");
    }

    private void Reply(long id, string op, string? handle = null)
    {
        Send(handle is null ? JsonSerializer.Serialize(new { version = 1, id, ok = true, op })
            : JsonSerializer.Serialize(new { version = 1, id, ok = true, op, handle }));
    }

    private void Fail(long? id, string code, string message, string? path = null)
    {
        Send(path is null
            ? JsonSerializer.Serialize(new { version = 1, id, ok = false, error = new { code, message } })
            : JsonSerializer.Serialize(new { version = 1, id, ok = false, error = new { code, message, path } }));
        if (id is null)
            _finished = true;
    }

    private void Send(string response)
    {
        output.WriteLine(response);
        output.Flush();
    }

    private sealed class MountedHandle(ViewHandle view)
    {
        internal ViewHandle View { get; } = view;
        internal bool Closed { get; set; }
        internal bool Removed { get; set; }
    }

    private sealed class RequestError(string code, string message, string? path = null) : Exception(message)
    {
        internal string Code { get; } = code;
        internal string? Path { get; } = path;
    }
}
