using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace R3Cli.Bridge;

internal static class LocalSessionTransport
{
    internal static int Run()
    {
        try
        {
            var bootstrap = new JsonFrames(Console.OpenStandardInput()).Read()
                ?? throw new InvalidDataException("A session bootstrap is required.");
            using var document = JsonDocument.Parse(bootstrap);
            var request = document.RootElement;
            PresentationInput.CheckFields(request, ["version", "port", "token"]);
            int port = request.GetProperty("port").GetInt32();
            string token = request.GetProperty("token").GetString() ?? "";
            if (request.GetProperty("version").GetInt32() != 2 || port is < 1 or > 65535
                || token.Length != 64 || token.Any(character => !char.IsAsciiHexDigitLower(character)))
                throw new InvalidDataException("Invalid session bootstrap.");

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            client.ConnectAsync(IPAddress.Loopback, port, deadline.Token).AsTask().GetAwaiter().GetResult();
            var frames = new JsonFrames(client.GetStream());
            frames.Write(new { version = 2, op = "hello", token });
            return new PythonProtocolSession(frames).Run();
        }
        catch (Exception error) when (error is JsonException or IOException or SocketException
            or ArgumentException or InvalidOperationException or OperationCanceledException or InvalidDataException)
        {
            Console.Error.WriteLine("Unable to run the local presentation session.");
            return 2;
        }
    }
}

internal sealed class JsonFrames(Stream stream)
{
    internal const int MaximumSize = 8 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] _buffer = new byte[8192];
    private int _offset;
    private int _length;

    internal string? Read()
    {
        var line = new ArrayBufferWriter<byte>();
        while (true)
        {
            if (_offset == _length)
            {
                _length = stream.Read(_buffer);
                _offset = 0;
                if (_length == 0)
                    return line.WrittenCount == 0 ? null : throw new InvalidDataException("Incomplete JSON frame.");
            }

            var available = _buffer.AsSpan(_offset, _length - _offset);
            int separator = available.IndexOf((byte)'\n');
            var part = separator < 0 ? available : available[..separator];
            if (line.WrittenCount + part.Length > MaximumSize + 1)
                throw new InvalidDataException("JSON frame exceeds the configured limit.");
            line.Write(part);
            _offset += part.Length;
            if (separator < 0)
                continue;

            _offset++;
            var frame = line.WrittenSpan;
            if (!frame.IsEmpty && frame[^1] == (byte)'\r')
                frame = frame[..^1];
            if (frame.Length > MaximumSize)
                throw new InvalidDataException("JSON frame exceeds the configured limit.");
            return Utf8.GetString(frame);
        }
    }

    internal void Write<T>(T message)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message);
        if (json.Length > MaximumSize)
            throw new InvalidDataException("JSON response exceeds the configured limit.");
        stream.Write(json);
        stream.WriteByte((byte)'\n');
        stream.Flush();
    }
}
