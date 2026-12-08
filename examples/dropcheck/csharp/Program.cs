using System.Diagnostics;
using System.Text;
using R3Cli;

namespace Dropcheck;

internal static class Program
{
    private static int Main(string[] args)
    {
        var previousEncoding = Console.OutputEncoding;
        try
        {
            // R3CLI writes UTF-8 bytes, which an attached Windows console decodes using its output code page.
            Console.OutputEncoding = new UTF8Encoding(false);
            switch (CommandLine.Parse(args))
            {
                case ShowHelp help:
                    Show(HelpPages.CommandHelp(help.Topic, help.Sections));
                    return 0;
                case Explain explain:
                    Show(HelpPages.Explain(explain.Code));
                    return 0;
                case RunDelivery { Format: OutputFormat.Human } invocation:
                    using (OpenTerminal())
                        return Run(invocation);
                case RunDelivery invocation:
                    return Run(invocation);
                default:
                    throw new InvalidOperationException("The command has no handler.");
            }
        }
        catch (UsageException error)
        {
            return Fail("Dropcheck.InvalidArguments", error.Message);
        }
        catch (ManifestException error)
        {
            return Fail("Dropcheck.InvalidManifest", error.Message);
        }
        catch (UnknownDiagnosticException error)
        {
            return Fail("Dropcheck.UnknownDiagnostic", error.Message);
        }
        catch (OutputConfigurationException error)
        {
            return Fail("Dropcheck.InvalidArguments", error.Message);
        }
        finally
        {
            Console.OutputEncoding = previousEncoding;
        }
    }

    private static int Run(RunDelivery invocation)
    {
        bool human = invocation.Format == OutputFormat.Human;
        var live = invocation.Operation == Operation.Verify && human ? new LiveVerification() : null;
        var manifest = ManifestReader.Read(invocation.Manifest);

        var report = invocation.Operation == Operation.Inspect
            ? Delivery.Inspect(manifest) : Verify(manifest, invocation.PaceMs, invocation.Compact, live);

        if (invocation.Format == OutputFormat.Data)
            Console.WriteLine(ReportData.Encode(report));
        else
        {
            var presentation = ReportPresentation.Create(report);
            if (human)
                presentation.Show().Close();
            else
                Console.WriteLine(presentation.ToJson());
        }

        return report.HasIssues ? 1 : 0;
    }

    private static DeliveryReport Verify(Manifest manifest, int paceMs, bool compact, LiveVerification? live)
    {
        live?.Start(manifest.Files.Count, compact);
        var elapsed = Stopwatch.StartNew();
        var results = new List<FileResult>(manifest.Files.Count);
        long bytesRead = 0;
        foreach (var file in manifest.Files)
        {
            live?.Current(file.Path);
            var result = Delivery.Verify(manifest.Directory, file);
            results.Add(result);
            // Never overflow even if a payload grew while the stream was open.
            bytesRead += Math.Min(result.BytesRead, long.MaxValue - bytesRead);
            live?.Completed(results.Count, bytesRead, elapsed.Elapsed);

            if (live is not null && paceMs > 0)
                Thread.Sleep(paceMs);
        }

        var report = new DeliveryReport(manifest, Operation.Verify, results);
        live?.Finish(results.Count, report.HasIssues);
        return report;
    }

    private static void Show(IComponent component)
    {
        using var output = OpenTerminal();
        component.Show().Close();
    }

    private static OutputScope OpenTerminal()
    {
        string? configuration = Environment.GetEnvironmentVariable("R3CLI_CONFIG");
        return string.IsNullOrEmpty(configuration)
            ? Output.Use(StandardChannel.Stderr)
            : Output.Use(StandardChannel.Stderr, OutputConfiguration.Load(configuration));
    }

    private static int Fail(string code, string details)
    {
        using var output = Output.Use(StandardChannel.Stderr);
        var help = HelpPages.DiagnosticFor(code);
        new View(
            new Failure("Dropcheck could not complete the request."),
            new ColoredFailure("Check the recovery details below."),
            new Diagnostic(DiagnosticLevel.Error, code, help.Cause,
                details, new Command($"dropcheck explain {code}"))).Show().Close();
        return 2;
    }
}
