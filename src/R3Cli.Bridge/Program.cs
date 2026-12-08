using System.Text;
using System.Text.Json;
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
    case ["--demo-report"]:
    case ["--demo-report", "--json"]:
    case ["--demo-report", "--presentation-json"]:
        ShowDemo(args.Length == 2 ? args[1] : null);
        return 0;
    default:
        Console.Error.WriteLine("Usage: R3Cli.Bridge --session [--config <path>] | --demo-report [--json | --presentation-json]");
        return 2;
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
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                version = 1,
                schema = new
                {
                    type = "sequence",
                    items = new
                    {
                        type = "record",
                        fields = new { name = new { type = "string" }, size = new { type = "bytesize" } }
                    }
                },
                data = report.Rows.Select(row => new
                {
                    name = (string)row["name"]!,
                    size = ((ByteSize)row["size"]!).Bytes
                })
            }));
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
