using System.Text;
using Spectre.Console;
using R3Cli.Rendering;

namespace R3Cli.Sessions;

/// <summary>Adapts standard console destinations and borrowed writers to presentation sessions.</summary>
internal static class OutputDestination
{
    /// <summary>Opens a presentation session bound to the selected standard destination.</summary>
    internal static OutputSession Open(StandardChannel channel, OutputConfiguration configuration, bool applyOuterSpacing)
    {
        bool redirected = channel switch
        {
            StandardChannel.Stdout => Console.IsOutputRedirected,
            StandardChannel.Stderr => Console.IsErrorRedirected,
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };

        TextWriter? writer = redirected ? null : TerminalDestination.TryOpenWindowsWriter(channel);
        if (writer is null)
        {
            var stream = channel == StandardChannel.Stdout ? Console.OpenStandardOutput() : Console.OpenStandardError();
            // Do not rely on the host's ONLCR setting to return to column zero on a PTY.
            writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true)
            {
                NewLine = redirected ? "\n" : "\r\n"
            };
        }
        return new OutputSession(writer, configuration, applyOuterSpacing, channel: redirected ? null : channel, ownsWriter: true);
    }

    /// <summary>Reads the current display width for a standard terminal channel.</summary>
    internal static Func<int?> WidthProvider(StandardChannel? channel) => channel is { } selected
        ? () => TerminalDestination.ReadWidth(selected) : () => null;

    /// <summary>Creates a styled writer when colour policy and destination capabilities allow it.</summary>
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
        /// <inheritdoc />
        public TextWriter Writer => writer;
        /// <inheritdoc />
        public bool IsTerminal => terminal;
        /// <inheritdoc />
        public int Width => readWidth() ?? StaticLineLayout.ReferenceWidth;
        /// <inheritdoc />
        public int Height => 24;

        // The channel stream is already encoded and borrowed writers retain ownership.
        /// <inheritdoc />
        public void SetEncoding(Encoding encoding) { }
    }
}
