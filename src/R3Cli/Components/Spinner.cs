using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace R3Cli;

/// <summary>Chooses an index in an existing frame sequence from caller-supplied state.</summary>
/// <typeparam name="TState">The caller-defined state type.</typeparam>
/// <param name="state">The caller-supplied state used to choose a frame.</param>
/// <param name="frameCount">The number of available frames.</param>
/// <returns>A zero-based index less than the number of frames.</returns>
public delegate int FrameSelector<in TState>(TState state, int frameCount);

/// <summary>Selects how a spinner obtains its current frame.</summary>
public abstract record FrameSource
{
    internal abstract PortableValue.Record DescribeFor(int frameCount);
}

/// <summary>Advances the spinner at a fixed interval while its destination supports animation.</summary>
public sealed record TimedFrames : FrameSource
{
    /// <summary>Creates a frame source with a positive interval.</summary>
    /// <param name="intervalMs">The positive delay between frames in milliseconds.</param>
    public TimedFrames(int intervalMs = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(intervalMs);
        IntervalMs = intervalMs;
    }

    /// <summary>Gets the delay between frame changes in milliseconds.</summary>
    public int IntervalMs { get; }

    internal override PortableValue.Record DescribeFor(int frameCount) =>
        Description.AsRecord(Description.Create("timed", ("intervalMs", new PortableValue.Integer(IntervalMs))));
}

/// <summary>Selects one frame by index and holds it until explicitly replaced.</summary>
/// <param name="Index">The non-negative zero-based frame index.</param>
public sealed record SelectedFrame(int Index) : FrameSource
{
    /// <summary>Gets the fixed zero-based frame index.</summary>
    public int Index { get; } = Index >= 0 ? Index : throw new ArgumentOutOfRangeException(nameof(Index));

    internal override PortableValue.Record DescribeFor(int frameCount)
    {
        if (Index >= frameCount)
            throw new ArgumentException("The selected index must refer to an existing spinner frame.", "source");
        return Description.AsRecord(Description.Create("selected", ("index", new PortableValue.Integer(Index))));
    }
}

/// <summary>Shows one frame from a repeating or explicitly selected sequence of symbols.</summary>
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

    /// <summary>Creates a spinner using default frames or a custom sequence of single-grapheme symbols.</summary>
    /// <param name="source">The optional strategy for advancing or selecting frames. The default uses timed frames.</param>
    public Spinner(FrameSource? source = null)
    {
        _sourceDescription = (source ?? DefaultSource).DescribeFor(DefaultFrames.Length);
    }

    /// <summary>Creates a spinner using default frames or a custom sequence of single-grapheme symbols.</summary>
    /// <param name="frames">At least one visible single-grapheme frame, in animation order.</param>
    /// <param name="source">The optional strategy for advancing or selecting frames. The default uses timed frames.</param>
    public Spinner(IEnumerable<Symbol> frames, FrameSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(frames);
        var captured = frames.Select((frame, index) => CaptureFrame(frame, index)).ToImmutableArray();
        if (captured.IsEmpty)
            throw new ArgumentException("Expected at least one spinner frame.", nameof(frames));

        _customFrames = new PortableValue.Sequence(captured);
        _sourceDescription = (source ?? DefaultSource).DescribeFor(captured.Length);
    }

    /// <inheritdoc />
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
}
