using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

internal sealed class NuPluginHost(TextReader input, TextWriter output, NuCommands commands)
{
    private const string ProtocolVersion = "0.117.0";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 256 };
    private static readonly JsonSerializerOptions SerializerOptions = new() { MaxDepth = 256 };

    private readonly Dictionary<ulong, StreamCall> _streams = [];
    private bool _gcDisabled;
    private bool _goodbye;

    internal void Run()
    {
        Send(new { Hello = new { protocol = "nu-plugin", version = ProtocolVersion, features = new[] { new { name = "LocalSocket" } } } });
        var hello = input.ReadLine();
        if (hello is null)
            return;

        using (var document = JsonDocument.Parse(hello, DocumentOptions))
        {
            if (!document.RootElement.TryGetProperty("Hello", out var peer)
                || peer.GetProperty("protocol").GetString() != "nu-plugin")
                throw new JsonException("Expected a Nushell plugin Hello message.");
        }

        while ((!_goodbye || _streams.Count != 0) && input.ReadLine() is { } line)
        {
            using var document = JsonDocument.Parse(line, DocumentOptions);
            ReadMessage(document.RootElement);
        }
    }

    private void ReadMessage(JsonElement message)
    {
        if (message.ValueKind == JsonValueKind.String && message.GetString() == "Goodbye")
        {
            _goodbye = true;
            return;
        }

        if (message.ValueKind != JsonValueKind.Object)
            throw new JsonException("Expected a Nushell plugin message.");

        if (message.TryGetProperty("Call", out var call))
            ReadCall(call[0].GetUInt64(), call[1]);
        else if (message.TryGetProperty("Data", out var data))
            ReadData(data[0].GetUInt64(), data[1]);
        else if (message.TryGetProperty("End", out var end))
            EndStream(end.GetUInt64());
        else if (message.TryGetProperty("Signal", out var signal) && signal.GetString() == "Interrupt")
            InterruptStreams();
    }

    private void ReadCall(ulong id, JsonElement request)
    {
        if (request.ValueKind == JsonValueKind.String)
        {
            switch (request.GetString())
            {
                case "Metadata":
                    Reply(id, new { Metadata = new { version = "0.1.0" } });
                    return;
                case "Signature":
                    Reply(id, new { Signature = NuSignatures.Create() });
                    return;
            }
        }

        if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("Run", out var run))
        {
            ReplyError(id, "R3CLI.Plugin.UnsupportedCall", "Unsupported Nushell plugin call.");
            return;
        }

        var call = run.GetProperty("call");
        var invocation = new Invocation(id, run.GetProperty("name").GetString()!,
            call.GetProperty("head"), call.GetProperty("positional"), call.GetProperty("named"));
        var pipeline = run.GetProperty("input");

        if (pipeline.ValueKind == JsonValueKind.String && pipeline.GetString() == "Empty")
            Execute(invocation, null);
        else if (pipeline.ValueKind == JsonValueKind.Object && pipeline.TryGetProperty("Value", out var value))
            Execute(invocation, value[0]);
        else if (pipeline.ValueKind == JsonValueKind.Object && pipeline.TryGetProperty("ListStream", out var list))
            ReadStream(invocation, list, StreamKind.List);
        else if (pipeline.ValueKind == JsonValueKind.Object && pipeline.TryGetProperty("ByteStream", out var bytes))
            ReadStream(invocation, bytes, bytes.GetProperty("type").GetString() switch
            {
                "Binary" => StreamKind.Binary,
                "String" => StreamKind.Text,
                _ => StreamKind.UnknownBytes
            });
        else
            ReplyError(id, "R3CLI.Plugin.InvalidInput", "Unsupported Nushell pipeline input.", invocation.Span);
    }

    private void ReadStream(Invocation invocation, JsonElement header, StreamKind kind)
    {
        ulong streamId = header.GetProperty("id").GetUInt64();
        var span = header.GetProperty("span").Clone();
        if (!_streams.TryAdd(streamId, new StreamCall(invocation.Retain(), span, kind)))
            ReplyError(invocation.Id, "R3CLI.Plugin.InvalidInput", "Duplicate Nushell stream ID.", invocation.Span);
    }

    private void ReadData(ulong id, JsonElement data)
    {
        if (!_streams.TryGetValue(id, out var stream))
            return;

        try
        {
            stream.Append(data);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            _streams.Remove(id);
            Send(new { Drop = id });
            ReplyError(stream.Invocation.Id, "R3CLI.Plugin.InvalidInput", error.Message, stream.Span);
            return;
        }

        Send(new { Ack = id });
    }

    private void EndStream(ulong id)
    {
        if (!_streams.Remove(id, out var stream))
            return;

        Send(new { Drop = id });
        JsonElement value;
        try
        {
            value = stream.Complete();
        }
        catch (DecoderFallbackException)
        {
            ReplyError(stream.Invocation.Id, "R3CLI.Plugin.InvalidInput",
                "The Nushell string stream is not valid UTF-8.", stream.Span);
            return;
        }
        Execute(stream.Invocation, value);
    }

    private void InterruptStreams()
    {
        foreach (var (id, stream) in _streams)
        {
            Send(new { Drop = id });
            ReplyError(stream.Invocation.Id, "R3CLI.Plugin.Interrupted", "R3CLI input was interrupted.", stream.Span);
        }
        _streams.Clear();
    }

    private void Execute(Invocation invocation, JsonElement? value)
    {
        JsonNode? result;
        try
        {
            result = commands.Run(invocation.Name, invocation.Span, invocation.Positional, invocation.Named, value);
        }
        catch (BridgeRequestException error)
        {
            ReplyError(invocation.Id, error.Code, error.Message, invocation.Span);
            return;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or JsonException or IOException or FormatException or OverflowException)
        {
            ReplyError(invocation.Id, "R3CLI.Plugin.CallFailed", error.Message, invocation.Span);
            return;
        }
        finally
        {
            SetGcDisabled(commands.HasOpenSession);
        }

        object pipeline = result is null ? "Empty" : new { Value = new JsonNode?[] { result, null } };
        Reply(invocation.Id, new { PipelineData = pipeline });
    }

    private void SetGcDisabled(bool disabled)
    {
        if (disabled == _gcDisabled)
            return;

        Send(new { Option = new { GcDisabled = disabled } });
        _gcDisabled = disabled;
    }

    private void ReplyError(ulong id, string code, string message, JsonElement? span = null)
        => Reply(id, new
        {
            Error = new
            {
                msg = message,
                labels = span is { } location ? new[] { new { text = "R3CLI call failed here", span = location } } : [],
                code,
                url = (string?)null,
                help = (string?)null,
                inner = Array.Empty<object>()
            }
        });

    private void Reply(ulong id, object response) => Send(new { CallResponse = new[] { (object)id, response } });

    private void Send(object message) => output.WriteLine(JsonSerializer.Serialize(message, SerializerOptions));

    private readonly record struct Invocation(ulong Id, string Name, JsonElement Span, JsonElement Positional, JsonElement Named)
    {
        internal Invocation Retain() => new(Id, Name, Span.Clone(), Positional.Clone(), Named.Clone());
    }

    private enum StreamKind { List, Binary, Text, UnknownBytes }

    private sealed class StreamCall(Invocation invocation, JsonElement span, StreamKind kind)
    {
        private readonly List<JsonElement> _items = [];
        private readonly List<byte> _bytes = [];
        internal Invocation Invocation { get; } = invocation;
        internal JsonElement Span { get; } = span;

        internal void Append(JsonElement data)
        {
            if (kind == StreamKind.List && data.TryGetProperty("List", out var item))
                _items.Add(item.Clone());
            else if (kind != StreamKind.List && data.TryGetProperty("Raw", out var raw))
            {
                if (raw.TryGetProperty("Err", out var error))
                    throw new JsonException(error.TryGetProperty("msg", out var message)
                        ? message.GetString() : "The Nushell input stream failed.");

                if (!raw.TryGetProperty("Ok", out var bytes))
                    throw new JsonException("Invalid Nushell byte stream data.");
                foreach (var value in bytes.EnumerateArray())
                    _bytes.Add(value.GetByte());
            }
            else
                throw new JsonException("Unexpected data for the Nushell stream type.");
        }

        internal JsonElement Complete()
        {
            if (kind == StreamKind.List)
                return JsonSerializer.SerializeToElement(new { List = new { vals = _items, span = Span } }, SerializerOptions);

            if (kind != StreamKind.Binary)
            {
                try
                {
                    string text = StrictUtf8.GetString(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_bytes));
                    return JsonSerializer.SerializeToElement(new { String = new { val = text, span = Span } }, SerializerOptions);
                }
                catch (DecoderFallbackException) when (kind == StreamKind.UnknownBytes)
                {
                    // Unknown byte streams become binary when their bytes cannot form UTF-8 text.
                }
            }

            return JsonSerializer.SerializeToElement(new { Binary = new { val = _bytes, span = Span } }, SerializerOptions);
        }
    }
}
