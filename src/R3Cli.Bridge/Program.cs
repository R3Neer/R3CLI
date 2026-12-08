using System.Text.Json;
using System.Text;
using R3Cli;
using R3Cli.Bridge;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);

switch (args)
{
    case ["--session"]:
        return new ProtocolSession(Console.In, Console.Out, OutputConfiguration.Default).Run();
    case ["--session", "--config", var path]:
        return RunConfiguredSession(path);
    case ["--normalize-result"]:
        return Normalize(NormalizeResult);
    case ["--normalize-component"]:
        return Normalize(NormalizeComponent);
    case ["--demo-report"]:
    case ["--demo-report", "--json"]:
    case ["--demo-report", "--presentation-json"]:
        ShowDemo(args.Length == 2 ? args[1] : null);
        return 0;
    default:
        Console.Error.WriteLine("Usage: R3Cli.Bridge --session [--config <path>] | --demo-report [--json | --presentation-json]");
        return 2;
}

static int Normalize(Func<string, string> normalize)
{
    try
    {
        Console.WriteLine(normalize(Console.In.ReadToEnd()));
        return 0;
    }
    catch (Exception error) when (error is JsonException or ArgumentException or FormatException
        or InvalidOperationException or KeyNotFoundException or IOException)
    {
        Console.Error.WriteLine(error.Message);
        return 2;
    }
}

static string NormalizeResult(string json)
{
    var result = StructuredResult.FromJson(json);
    return new StructuredResult(result.Data).ToJson();
}

static string NormalizeComponent(string json)
{
    using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 256 });
    return ComponentReader.Read(document.RootElement).ToJson();
}

static int RunConfiguredSession(string path)
{
    OutputConfiguration configuration;
    try
    {
        configuration = OutputConfiguration.Load(path);
    }
    catch (Exception error) when (error is IOException or ArgumentException or FormatException or UnauthorizedAccessException
        or InvalidDataException)
    {
        Console.Error.WriteLine(error.Message);
        return 2;
    }
    return new ProtocolSession(Console.In, Console.Out, configuration).Run();
}

static void ShowDemo(string? mode)
{
    var report = new Table(
        [new Column("File", "name"), new Column("Size", "size")],
        Row.FromFields(new Dictionary<string, object?>
        {
            ["name"] = "demo.jar",
            ["size"] = new ByteSize(2048)
        }));

    using (Output.Use(StandardChannel.Stderr))
        new Warning("This report uses demonstration data.").Show();

    switch (mode)
    {
        case "--json":
            var schema = ResultSchema.Parse("""
                {"type":"sequence","items":{"type":"record","fields":{"name":{"type":"string"},"size":{"type":"bytesize"}}}}
                """);
            Console.WriteLine(StructuredResult.FromTable(report, schema).ToJson());
            break;
        case "--presentation-json":
            Console.WriteLine(report.ToJson());
            break;
        default:
            using (Output.Use(StandardChannel.Stdout))
                report.Show();
            break;
    }
}
