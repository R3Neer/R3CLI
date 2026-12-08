using System.Globalization;

namespace Dropcheck;

internal enum Operation { Inspect, Verify }
internal enum OutputFormat { Human, Data, Presentation }

internal abstract record Invocation;
internal sealed record RunDelivery(Operation Operation, string Manifest, OutputFormat Format, bool Compact, int PaceMs) : Invocation;
internal sealed record ShowHelp(string? Topic, string[] Sections) : Invocation;
internal sealed record Explain(string Code) : Invocation;

internal sealed class UsageException(string message) : Exception(message);

internal static class CommandLine
{
    internal static Invocation Parse(string[] args)
    {
        if (args is [] or ["-h"] or ["--help"])
            return new ShowHelp(null, []);

        return args[0] switch
        {
            "inspect" => ParseDelivery(Operation.Inspect, args[1..]),
            "verify" => ParseDelivery(Operation.Verify, args[1..]),
            "help" => args.ElementAtOrDefault(1) is "inspect" or "verify"
                ? new ShowHelp(args[1], args[2..])
                : new ShowHelp(null, args[1..]),
            "explain" when args.Length == 2 => new Explain(args[1]),
            "explain" => throw new UsageException("Supply exactly one diagnostic code."),
            _ => throw new UsageException("Expected inspect, verify, help or explain.")
        };
    }

    private static RunDelivery ParseDelivery(Operation operation, string[] args)
    {
        if (args.Length == 0 || string.IsNullOrWhiteSpace(args[0]) || args[0].StartsWith("--", StringComparison.Ordinal))
            throw new UsageException("Supply the path of a delivery manifest.");

        OutputFormat format = OutputFormat.Human;
        bool compact = false;
        int pace = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 1; index < args.Length; index++)
        {
            string flag = args[index];
            if (!seen.Add(flag))
                throw new UsageException($"Duplicate option '{flag}'.");

            switch (flag)
            {
                case "--format":
                    format = ReadValue() switch
                    {
                        "human" => OutputFormat.Human,
                        "data" => OutputFormat.Data,
                        "presentation" => OutputFormat.Presentation,
                        _ => throw new UsageException("The format must be human, data or presentation.")
                    };
                    break;
                case "--compact" when operation == Operation.Verify:
                    compact = true;
                    break;
                case "--pace-ms" when operation == Operation.Verify:
                    if (!int.TryParse(ReadValue(), NumberStyles.None, CultureInfo.InvariantCulture, out pace)
                        || pace > 1000)
                        throw new UsageException("Pacing must be an integer from 0 to 1000 milliseconds.");
                    break;
                default:
                    throw new UsageException($"Unknown or inapplicable option '{flag}'.");
            }

            string ReadValue() => ++index < args.Length ? args[index]
                : throw new UsageException($"The option '{flag}' requires a value.");
        }

        return new RunDelivery(operation, args[0], format, compact, pace);
    }
}
