using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

internal sealed class BridgeSession : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);
    private readonly Process _process;
    private long _nextId;
    private bool _disposed;

    internal BridgeSession()
    {
        var start = CreateStartInfo("--session");
        if (Environment.GetEnvironmentVariable("R3CLI_CONFIG") is { Length: > 0 } configuration)
        {
            start.ArgumentList.Add("--config");
            start.ArgumentList.Add(Path.GetFullPath(configuration));
        }

        try
        {
            _process = Process.Start(start) ?? throw new InvalidOperationException("The bridge did not start.");
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            throw new BridgeRequestException("Bridge.StartFailed", error.Message);
        }

        try
        {
            _process.StandardInput.NewLine = "\n";
            Request("open", new JsonObject { ["output"] = "stderr" });
        }
        catch
        {
            DisposeProcess();
            throw;
        }
    }

    internal static string NormalizeComponent(JsonObject input)
    {
        var start = CreateStartInfo("--normalize-component");
        start.RedirectStandardError = true;
        start.StandardErrorEncoding = Utf8;
        using var process = Process.Start(start)
            ?? throw new BridgeRequestException("Bridge.StartFailed", "The bridge did not start.");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var diagnostic = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(input.ToJsonString());
            process.StandardInput.Close();
            process.WaitForExitAsync().WaitAsync(ResponseTimeout).GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                string message = diagnostic.GetAwaiter().GetResult().Trim();
                throw new BridgeRequestException("Input.Invalid", message.Length == 0 ? "Invalid component input." : message);
            }

            return output.GetAwaiter().GetResult().Trim();
        }
        catch (TimeoutException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw new BridgeRequestException("Bridge.Connection", "Timed out waiting for the bridge to capture the component.");
        }
    }

    private static ProcessStartInfo CreateStartInfo(string operation)
    {
        var path = Environment.GetEnvironmentVariable("R3CLI_BRIDGE")
            ?? Path.Combine(AppContext.BaseDirectory, "R3Cli.Bridge.dll");
        string program = Path.GetFullPath(path);
        if (!File.Exists(program))
            throw new BridgeRequestException("Bridge.NotFound", $"Set R3CLI_BRIDGE to the bridge executable or DLL. File not found: '{program}'.");

        bool dll = program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo
        {
            FileName = dll ? Environment.GetEnvironmentVariable("R3CLI_DOTNET") ?? "dotnet" : program,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8
        };
        if (dll)
            start.ArgumentList.Add(program);
        start.ArgumentList.Add(operation);
        return start;
    }

    internal string Id { get; } = Guid.NewGuid().ToString("N");
    internal bool IsOpen => !_disposed && !_process.HasExited;

    internal JsonObject Request(string operation, JsonObject? fields = null)
    {
        if (!IsOpen)
            throw new BridgeRequestException("Session.Closed", "The R3CLI bridge connection has closed.");

        long id = ++_nextId;
        var request = new JsonObject { ["version"] = 1, ["id"] = id, ["op"] = operation };
        if (fields is not null)
            foreach (var (key, value) in fields)
                request.Add(key, value?.DeepClone());

        try
        {
            _process.StandardInput.WriteLine(request.ToJsonString());
            _process.StandardInput.Flush();
            string line = _process.StandardOutput.ReadLineAsync().WaitAsync(ResponseTimeout).GetAwaiter().GetResult()
                ?? throw new IOException("The bridge closed without a response.");
            var response = JsonNode.Parse(line)?.AsObject() ?? throw new JsonException("Expected an object response.");
            if (response["version"]?.GetValue<int>() != 1 || response["id"]?.GetValue<long>() != id)
                throw new JsonException("The bridge returned an unrelated response.");
            if (response["ok"]?.GetValue<bool>() != true)
            {
                var error = response["error"]?.AsObject() ?? throw new JsonException("Expected a bridge error.");
                throw new BridgeRequestException(error["code"]?.GetValue<string>() ?? "Bridge.RequestFailed",
                    error["message"]?.GetValue<string>() ?? "The presentation request failed.");
            }
            if (response["op"]?.GetValue<string>() != operation)
                throw new JsonException("The bridge acknowledged the wrong operation.");
            return response;
        }
        catch (Exception error) when (error is IOException or TimeoutException or JsonException or InvalidOperationException)
        {
            DisposeProcess();
            throw new BridgeRequestException("Bridge.Connection", error.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        try
        {
            if (IsOpen)
                Request("close-session");
        }
        catch (BridgeRequestException)
        {
            // Closing the pipes also closes the bridge session.
        }
        finally
        {
            DisposeProcess();
        }
    }

    private void DisposeProcess()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            try { _process.StandardInput.Close(); } catch (IOException) { }
            if (!_process.WaitForExit(3000))
            {
                try { _process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (_process.HasExited) { }
                _process.WaitForExit(3000);
            }
        }
        finally
        {
            _process.Dispose();
        }
    }
}

internal sealed class BridgeRequestException(string code, string message) : Exception(message)
{
    internal string Code { get; } = code;
}
