using System.Text;
using System.Text.Json;
using R3Cli.Nushell;

if (args is not ["--stdio"])
{
    Console.Error.WriteLine("Run this executable as a Nushell plugin with --stdio.");
    return 2;
}

var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
try
{
    using Stream input = Console.OpenStandardInput();
    using Stream output = Console.OpenStandardOutput();
    output.Write("\u0004json"u8);
    output.Flush();

    using var reader = new StreamReader(input, utf8, detectEncodingFromByteOrderMarks: false);
    using var writer = new StreamWriter(output, utf8) { NewLine = "\n", AutoFlush = true };
    using var commands = new NuCommands();
    new NuPluginHost(reader, writer, commands).Run();
    return 0;
}
catch (Exception error) when (error is IOException or JsonException or DecoderFallbackException)
{
    Console.Error.WriteLine($"R3CLI Nushell plugin: {error.Message}");
    return 1;
}
