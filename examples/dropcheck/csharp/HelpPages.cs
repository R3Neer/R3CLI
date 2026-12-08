using R3Cli;

namespace Dropcheck;

internal sealed record DiagnosticHelp(string Code, string Cause, string Action);

internal static class HelpPages
{
    internal const string ManifestEntry = """
        {
          "path": "report.pdf",
          "size": 0,
          "sha256": "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
        }
        """;

    internal static Help CommandHelp(string? topic, string[] ids)
    {
        var format = new Optional(new SyntaxSequence(new OptionName("format"),
            new Alternatives(new InlineInput[] { "human", "data", "presentation" })));
        var inspect = new Line(new SyntaxSequence(new Command("dropcheck inspect"),
            new ArgumentName("manifest"), format));
        var verify = new Line(new SyntaxSequence(new Command("dropcheck verify"), new ArgumentName("manifest"),
            format, new Optional(new OptionName("compact")),
            new Optional(new SyntaxSequence(new OptionName("pace-ms"), new ArgumentName("milliseconds")))));
        var help = new Line(new SyntaxSequence(new Command("dropcheck help"),
            new Optional(new Alternatives(new InlineInput[] { "inspect", "verify" })),
            new Optional(new Repeated(new ArgumentName("section")))));
        var explain = new Line(new SyntaxSequence(new Command("dropcheck explain"), new ArgumentName("code")));

        IComponent[] usage = topic switch
        {
            "inspect" => [inspect],
            "verify" => [verify],
            _ => [inspect, verify, help, explain]
        };

        var page = new Help("Inspect and verify a local file delivery.",
            new UsageSection(usage),
            new SubcommandsSection(
                new Field("inspect", "Show the declared delivery."),
                new Field("verify", "Check the declared files."),
                new Field("help", "Display command help."),
                new Field("explain", "Explain a diagnostic code.")),
            new ParametersSection(new Field("manifest", "Path to a JSON delivery manifest.")),
            new OptionsSection(new Field("--format", "human, data or presentation")),
            new ExamplesSection(new LiteralBlock(topic == "inspect"
                ? "dropcheck inspect manifest.json --format data"
                : "dropcheck verify manifest.json --compact --pace-ms 200")),
            new InputOutputSection(
                new Field("stdin", "Unused."),
                new Field("stdout", "Structured result or presentation JSON."),
                new Field("stderr", "Human reports, progress, help and diagnostics.")),
            new NotesSection(new Text("Files are checked locally in manifest order.")));
        if (topic != "inspect")
            page = page.Configure(builder => builder.AddContent("options",
                new Field("--compact", "Use the compact progress bar."),
                new Field("--pace-ms", "Pause for up to 1000 ms per file in human mode.")));

        try
        {
            return page.SelectSections(ids);
        }
        catch (ArgumentException error)
        {
            throw new UsageException(error.Message);
        }
    }

    internal static Help Explain(string code)
    {
        var help = DiagnosticFor(code);
        return new Help(help.Code,
            new DiagnosticSection("cause", "Cause", help.Cause),
            new DiagnosticSection("action", "Action", help.Action),
            new ExamplesSection(new LiteralBlock($"dropcheck explain {help.Code}")));
    }

    internal static DiagnosticHelp DiagnosticFor(string code)
    {
        (string Cause, string Action) item = code switch
        {
            "File.Missing" => ("The declared file does not exist.", "Restore it at the path listed in the manifest."),
            "File.SizeMismatch" => ("The file size differs from the manifest.", "Check whether the intended version was included."),
            "File.HashMismatch" => ("The checksum differs from the manifest.", "Restore the original file or replace the manifest for this delivery."),
            "File.Unreadable" => ("The file could not be read safely.", "Check permissions and use regular files and directories."),
            "Dropcheck.InvalidManifest" => ("The manifest could not be read or contains invalid data.", "Check the manifest against the example entry."),
            "Dropcheck.InvalidArguments" => ("The command line is invalid.", "Run dropcheck help to review the available syntax."),
            "Dropcheck.UnknownDiagnostic" => ("The diagnostic code is not recognized.", "Copy the exact code from the report."),
            _ => throw new UnknownDiagnosticException(code)
        };

        return new DiagnosticHelp(code, item.Cause, item.Action);
    }

    private sealed class DiagnosticSection(string id, string title, string content) : HelpSection(id, title, content);
}

internal sealed class UnknownDiagnosticException(string code) : Exception($"Unknown diagnostic code '{code}'.");
