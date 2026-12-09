using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using R3Cli.Nushell;

bool stdio = args is ["--stdio"];
if (!stdio && args is not ["--local-socket", _])
{
    Console.Error.WriteLine("Run this executable as a Nushell plugin with --stdio or --local-socket.");
    return 2;
}

var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
try
{
    using Stream input = stdio ? Console.OpenStandardInput() : PluginConnection.Open(args[1], PipeDirection.In);
    using Stream output = stdio ? Console.OpenStandardOutput() : PluginConnection.Open(args[1], PipeDirection.Out);
    output.Write("\u0004json"u8);
    output.Flush();

    using var reader = new StreamReader(input, utf8, detectEncodingFromByteOrderMarks: false);
    using var writer = new StreamWriter(output, utf8) { NewLine = "\n", AutoFlush = true };
    using var commands = new NuCommands(hasStdout: !stdio);
    new NuPluginHost(reader, writer, commands).Run();
    return 0;
}
catch (Exception error) when (error is IOException or JsonException or DecoderFallbackException
    or SocketException or TimeoutException or OperationCanceledException)
{
    Console.Error.WriteLine($"R3CLI Nushell plugin: {error.Message}");
    return 1;
}
