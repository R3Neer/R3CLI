using System.Text.Json;
using System.Text;
using R3Cli;
using R3Cli.Bridge;

switch (args)
{
    case ["--session-v2"]:
        return LocalSessionTransport.Run();
    case ["--normalize-result"]:
        return Normalize(NormalizeResult);
    case ["--encode-result"]:
        return Normalize(json => StructuredResult.FromJson(json).ToJson());
    case ["--encode-result", "--schema-id", var schemaId]:
        return Normalize(json => (StructuredResult.FromJson(json) with { SchemaId = schemaId }).ToJson());
    case ["--normalize-component"]:
        return Normalize(NormalizeComponent);
}

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);

switch (args)
{
    case ["--session"]:
        return new ProtocolSession(Console.In, Console.Out,
            () => Output.UseAdapter(StandardChannel.Stderr, OutputConfiguration.Default)).Run();
    case ["--session", "--outer-spacing", .. var options]:
        return RunPresentationSession(options);
    case ["--session", "--config", var path]:
        return RunConfiguredSession(path);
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
    // One-shot JSON codecs can run beside an active terminal session. Encode their
    // own streams in UTF-8 without changing the console output code page.
    var encoding = new UTF8Encoding(false, true);
    using var input = new StreamReader(Console.OpenStandardInput(), encoding, leaveOpen: true);
    using var output = new StreamWriter(Console.OpenStandardOutput(), encoding, leaveOpen: true) { NewLine = "\n" };
    try
    {
        output.WriteLine(normalize(input.ReadToEnd()));
        return 0;
    }
    catch (Exception error) when (error is JsonException or ArgumentException or FormatException
        or InvalidOperationException or KeyNotFoundException or IOException)
    {
        using var errors = new StreamWriter(Console.OpenStandardError(), encoding, leaveOpen: true) { NewLine = "\n" };
        errors.WriteLine(error.Message);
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

static int RunPresentationSession(string[] options)
{
    string? path = null;
    string? background = null;
    string? outputFile = null;
    for (int index = 0; index + 1 < options.Length; index += 2)
    {
        switch (options[index])
        {
            case "--config" when path is null:
                path = options[index + 1];
                break;
            case "--terminal-background" when background is null:
                background = options[index + 1];
                break;
            case "--output-file" when outputFile is null:
                outputFile = options[index + 1];
                break;
            default:
                return InvalidOptions();
        }
    }
    if (options.Length % 2 != 0)
        return InvalidOptions();

    StreamWriter? capture = null;
    try
    {
        return new ProtocolSession(Console.In, Console.Out, () =>
        {
            var settings = path is null ? OutputConfiguration.Default : OutputConfiguration.Load(path);
            if (background is not null)
                settings = settings.WithTerminalBackground(background);
            if (outputFile is null)
                return Output.Use(StandardChannel.Stderr, settings);

            capture = new StreamWriter(new FileStream(outputFile, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false))
            {
                NewLine = "\n"
            };
            return Output.Use(capture, settings);
        }).Run();
    }
    finally
    {
        capture?.Dispose();
    }

    static int InvalidOptions()
    {
        Console.Error.WriteLine("Invalid options for the presentation session.");
        return 2;
    }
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
    return new ProtocolSession(Console.In, Console.Out,
        () => Output.UseAdapter(StandardChannel.Stderr, configuration)).Run();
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
