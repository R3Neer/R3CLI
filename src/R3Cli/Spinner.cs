using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace R3Cli;

public delegate int FrameSelector<in TState>(TState state, int frameCount);

public abstract record FrameSource;

public sealed record TimedFrames : FrameSource
{
    public TimedFrames(int intervalMs = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(intervalMs);
        IntervalMs = intervalMs;
    }

    public int IntervalMs { get; }
}

public sealed record SelectedFrame(int Index) : FrameSource
{
    public int Index { get; } = Index >= 0 ? Index : throw new ArgumentOutOfRangeException(nameof(Index));
}

public sealed class Spinner : IInlineContent
{
    internal static ImmutableArray<Symbol> DefaultFrames { get; } =
    [
        new("⠋"), new("⠙"), new("⠹"), new("⠸"), new("⠼"),
        new("⠴"), new("⠦"), new("⠧"), new("⠇"), new("⠏")
    ];

    internal static ImmutableArray<Symbol> AsciiFrames { get; } = [new("|"), new("/"), new("-"), new("\\")];

    private static readonly FrameSource DefaultSource = new TimedFrames();
    private readonly PortableValue.Record _sourceDescription;
    private readonly PortableValue.Sequence? _customFrames;

    public Spinner(FrameSource? source = null)
    {
        _sourceDescription = CaptureSource(source ?? DefaultSource, DefaultFrames.Length);
    }

    public Spinner(IEnumerable<Symbol> frames, FrameSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(frames);
        var captured = frames.Select((frame, index) => CaptureFrame(frame, index)).ToImmutableArray();
        if (captured.IsEmpty)
            throw new ArgumentException("Expected at least one spinner frame.", nameof(frames));

        _customFrames = new PortableValue.Sequence(captured);
        _sourceDescription = CaptureSource(source ?? DefaultSource, captured.Length);
    }

    public ComponentDescription ToDescription() => _customFrames is { } custom
        ? Description.Create("spinner", ("source", _sourceDescription), ("frames", custom))
        : Description.Create("spinner", ("source", _sourceDescription));

    private static PortableValue CaptureFrame(Symbol frame, int index)
    {
        frame.RequireValid("frames");
        string value = frame.Value;
        if (StringInfo.GetNextTextElementLength(value) != value.Length || value.EnumerateRunes().Any(Rune.IsWhiteSpace))
            throw new ArgumentException($"Spinner frame {index} must be one visible grapheme without spaces.", "frames");
        return new PortableValue.Text(value);
    }

    private static PortableValue.Record CaptureSource(FrameSource source, int frameCount)
    {
        var fields = ImmutableDictionary.CreateBuilder<string, PortableValue>(StringComparer.Ordinal);
        switch (source)
        {
            case TimedFrames timed:
                fields.Add("kind", new PortableValue.Text("timed"));
                fields.Add("intervalMs", new PortableValue.Integer(timed.IntervalMs));
                break;
            case SelectedFrame selected when selected.Index < frameCount:
                fields.Add("kind", new PortableValue.Text("selected"));
                fields.Add("index", new PortableValue.Integer(selected.Index));
                break;
            case SelectedFrame:
                throw new ArgumentException("The selected index must refer to an existing spinner frame.", nameof(source));
            default:
                throw new ArgumentException("Expected TimedFrames or SelectedFrame.", nameof(source));
        }
        return new PortableValue.Record(fields.ToImmutable());
    }
}
