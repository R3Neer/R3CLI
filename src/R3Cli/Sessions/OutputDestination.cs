using System.Text;
using Spectre.Console;
using R3Cli.Rendering;

namespace R3Cli.Sessions;

internal static class OutputDestination
{
    internal static OutputSession Open(StandardChannel channel, OutputConfiguration configuration, bool applyOuterSpacing)
    {
        var (stream, redirected) = channel switch
        {
            StandardChannel.Stdout => (Console.OpenStandardOutput(), Console.IsOutputRedirected),
            StandardChannel.Stderr => (Console.OpenStandardError(), Console.IsErrorRedirected),
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };

        var encoding = new UTF8Encoding(false);
        var writer = new StreamWriter(stream, encoding, leaveOpen: true) { NewLine = "\n" };
        return new OutputSession(writer, configuration, applyOuterSpacing, channel: redirected ? null : channel, ownsWriter: true);
    }

    internal static Func<int?> WidthProvider(StandardChannel? channel) => channel is { } selected
        ? () => TerminalDestination.ReadWidth(selected) : () => null;

    internal static IAnsiConsole? CreateConsole(TextWriter writer, string preference, StandardChannel? channel)
    {
        bool forced = preference == "always";
        bool automatic = preference == "auto"
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"))
            && channel is { } selected && TerminalDestination.SupportsAnsi(selected);
        if (!forced && !automatic)
            return null;

        return AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new BoundConsoleOutput(writer, channel is not null, WidthProvider(channel)),
            Ansi = AnsiSupport.Yes,
            ColorSystem = forced ? ColorSystemSupport.TrueColor : ColorSystemSupport.Detect,
            Interactive = InteractionSupport.No
        });
    }

    private sealed class BoundConsoleOutput(TextWriter writer, bool terminal, Func<int?> readWidth) : IAnsiConsoleOutput
    {
        public TextWriter Writer => writer;
        public bool IsTerminal => terminal;
        public int Width => readWidth() ?? StaticLineLayout.ReferenceWidth;
        public int Height => 24;

        // The channel stream is already encoded and borrowed writers retain ownership.
        public void SetEncoding(Encoding encoding) { }
    }
}
