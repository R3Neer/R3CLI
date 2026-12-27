namespace R3Cli.Rendering;

/// <summary>Platform evidence and cursor operations for a single contiguous region.</summary>
internal abstract class TerminalRegion
{
    protected const int MaxOwnedCells = 1_000_000;

    /// <summary>Opens a region only for an observable screen with room for a trailing cursor row.</summary>
    internal static TerminalRegion? Open(StandardChannel channel, TextWriter writer)
    {
        if (OperatingSystem.IsWindows())
            return TerminalDestination.TryReadConsole(channel, out var before)
                ? new WindowsRegion(channel, before) : null;

        return TerminalDestination.SupportsAnsi(channel) && TerminalDestination.ReadViewport(channel) is { } size
            ? new AnsiRegion(channel, writer, size) : null;
    }

    /// <summary>Maximum number of rows addressable without losing the start of the region.</summary>
    internal abstract int Capacity { get; }

    /// <summary>Whether the last write left usable evidence for a subsequent replacement.</summary>
    internal abstract bool CanRewrite { get; }

    /// <summary>Returns false only before emitting any part of the new response.</summary>
    internal abstract bool TryWrite(PreparedOutput visible, Action<PreparedOutput> emit, bool final);
}
