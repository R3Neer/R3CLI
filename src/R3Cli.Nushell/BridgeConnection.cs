using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

/// <summary>Owns the authenticated loopback connection to the shared v2 host.</summary>
internal sealed class BridgeConnection : IDisposable
{
    private const int MaximumSize = 8 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = 256 };
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 256 };
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly StreamReader _reader;

    private BridgeConnection(TcpClient client)
    {
        _client = client;
        _client.NoDelay = true;
        _stream = client.GetStream();
        _stream.ReadTimeout = 30_000;
        _stream.WriteTimeout = 30_000;
        _reader = new StreamReader(_stream, Utf8, detectEncodingFromByteOrderMarks: false);
    }

    /// <summary>Launches the host and uses its stdin once to pass the loopback address and token.</summary>
    internal static (Process Process, BridgeConnection Connection) Start(ProcessStartInfo start)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var process = Process.Start(start) ?? throw new InvalidOperationException("The bridge did not start.");
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                process.StandardInput.WriteLine(JsonSerializer.Serialize(new { version = 2, port, token }));
                process.StandardInput.Close();

                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var connection = new BridgeConnection(listener.AcceptTcpClientAsync(deadline.Token).AsTask().GetAwaiter().GetResult());
                try
                {
                    connection._stream.ReadTimeout = 10_000;
                    var hello = connection.Read();
                    string? answer = hello["token"]?.GetValue<string>();
                    if (hello["version"]?.GetValue<int>() != 2 || hello["op"]?.GetValue<string>() != "hello"
                        || answer?.Length != token.Length
                        || !CryptographicOperations.FixedTimeEquals(Utf8.GetBytes(answer), Utf8.GetBytes(token)))
                        throw new InvalidDataException("The bridge did not authenticate the local connection.");
                    connection._stream.ReadTimeout = 30_000;
                    return (process, connection);
                }
                catch
                {
                    connection.Dispose();
                    throw;
                }
            }
            catch
            {
                Stop(process);
                throw;
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>Sends one bounded UTF-8 request followed by LF.</summary>
    internal void Write(JsonObject request)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions);
        if (bytes.Length > MaximumSize)
            throw new BridgeRequestException("Input.TooLarge", "The request exceeds the session frame limit.");
        _stream.Write(bytes);
        _stream.WriteByte((byte)'\n');
    }

    /// <summary>Reads one complete response and rejects oversize or truncated frames.</summary>
    internal JsonObject Read()
    {
        var frame = new StringBuilder();
        int next;
        while ((next = _reader.Read()) is not (-1 or '\n'))
        {
            if (frame.Length > MaximumSize)
                throw new InvalidDataException("The bridge response exceeds the session frame limit.");
            frame.Append((char)next);
        }
        if (next == -1)
            throw new IOException("The bridge closed without a complete response.");

        string json = frame.ToString().TrimEnd('\r');
        if (Utf8.GetByteCount(json) > MaximumSize)
            throw new InvalidDataException("The bridge response exceeds the session frame limit.");
        return JsonNode.Parse(json, documentOptions: DocumentOptions)?.AsObject()
            ?? throw new JsonException("Expected an object response.");
    }

    public void Dispose()
    {
        _reader.Dispose();
        _client.Dispose();
    }

    /// <summary>Reaps the bridge after its connection closes.</summary>
    internal static void Stop(Process process)
    {
        using (process)
        {
            if (process.WaitForExit(3000))
                return;
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            process.WaitForExit(3000);
        }
    }
}
