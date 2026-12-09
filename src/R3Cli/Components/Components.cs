using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Provides the serializable description shared by all presentation components.</summary>
public interface IComponent
{
    /// <summary>Describes this component without mounting it or writing to an output destination.</summary>
    /// <returns>The component's portable description. Implementations should preserve semantic data independently of styling.</returns>
    ComponentDescription ToDescription();
}

/// <summary>Marks content that can be composed within a line.</summary>
public interface IInlineContent : IComponent;

/// <summary>Represents text that can appear next to a message marker.</summary>
public interface IMessageBody : IInlineContent
{
    /// <summary>Gets the text shown after the marker.</summary>
    string Value { get; }
}

/// <summary>Controls how text is positioned in the available display cells.</summary>
public enum Alignment
{
    /// <summary>Uses the layout or column configuration default.</summary>
    Auto,

    /// <summary>Starts at the left edge.</summary>
    Left,

    /// <summary>Ends at the right edge.</summary>
    Right,

    /// <summary>Distributes extra cells on both sides.</summary>
    Center,

    /// <summary>Distributes extra cells between words on wrapped lines.</summary>
    Justify
}

/// <summary>Accepts inline content or converts a string to plain text.</summary>
public union InlineInput(IInlineContent, string);

/// <summary>Accepts a component or converts a string to plain text.</summary>
public union ComponentInput(IComponent, string);

/// <summary>Captures an original value and its display text for the text-based components.</summary>
public abstract class TextBase : IComponent
{
    private readonly Alignment _alignment;

    /// <summary>Captures the value and converts it to display text.</summary>
    /// <param name="value">The value to capture. Null is displayed as empty text.</param>
    private protected TextBase(object? value)
    {
        OriginalValue = value;
        Value = ContentCapture.Text(value);
        TextValidation.RequireUnicode(Value);
    }

    /// <summary>Reuses the original value and converted text with a different alignment.</summary>
    /// <param name="captured">The previously captured text to reuse.</param>
    /// <param name="alignment">The alignment to apply in display cells.</param>
    private protected TextBase(TextBase captured, Alignment alignment)
    {
        if (alignment is not (Alignment.Left or Alignment.Center or Alignment.Right or Alignment.Justify))
            throw new ArgumentOutOfRangeException(nameof(alignment));

        OriginalValue = captured.OriginalValue;
        Value = captured.Value;
        _alignment = alignment;
    }

    /// <summary>Gets the original value before string conversion.</summary>
    public object? OriginalValue { get; }

    /// <summary>Gets the runtime type of the original value, if one was supplied.</summary>
    public Type? OriginalType => OriginalValue?.GetType();

    /// <summary>Gets the display text captured at construction.</summary>
    public string Value { get; }

    /// <summary>Gets the kind recognized by the presentation component schema.</summary>
    private protected abstract string Kind { get; }

    /// <inheritdoc />
    public virtual ComponentDescription ToDescription()
    {
        var text = new PortableValue.Text(Value);
        return _alignment == Alignment.Auto ? Description.Create(Kind, ("text", text))
            : Description.Create(Kind, ("text", text),
                ("alignment", new PortableValue.Text(_alignment.ToString().ToLowerInvariant())));
    }
}

/// <summary>Displays the primary text of a line or message.</summary>
public sealed class Text : TextBase, IMessageBody
{
    /// <summary>Captures the plain representation of a value.</summary>
    /// <param name="value">The original value to capture.</param>
    public Text(object? value) : base(value) { }

    private Text(Text captured, Alignment alignment) : base(captured, alignment) { }

    /// <inheritdoc />
    private protected override string Kind => "text";

    /// <summary>Creates plain text that follows the current state value.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="source">The state whose value the component observes.</param>
    /// <returns>A component that reads the current state before rendering.</returns>
    public static IMessageBody Bind<T>(State<T> source) =>
        new BoundMessageBody<T>(source, value => new Text(value));

    /// <summary>Creates plain text that follows the current state value.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="source">The state whose value the component observes.</param>
    /// <param name="format">The transformation from the current state value to display text.</param>
    /// <returns>A component that reads the current state before rendering.</returns>
    public static IMessageBody Bind<T>(State<T> source, Func<T, string> format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new BoundMessageBody<T>(source, value => new Text(format(value)));
    }

    /// <summary>Copies the captured text with an explicit alignment.</summary>
    /// <param name="alignment">The alignment to apply in display cells.</param>
    /// <returns>A new component with the requested alignment.</returns>
    public Text With(Alignment alignment) => new(this, alignment);

    /// <summary>Converts a string to plain text.</summary>
    /// <param name="value">The string to display as plain text.</param>
    public static implicit operator Text(string value) => new(value);
}

/// <summary>Displays secondary text with the muted semantic colour.</summary>
public sealed class Subtext : TextBase, IMessageBody
{
    /// <summary>Captures a value for secondary presentation.</summary>
    /// <param name="value">The original value to capture.</param>
    public Subtext(object? value) : base(value) { }

    private Subtext(Subtext captured, Alignment alignment) : base(captured, alignment) { }

    /// <inheritdoc />
    private protected override string Kind => "subtext";

    /// <summary>Creates secondary text that follows the current state value.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="source">The state whose value the component observes.</param>
    /// <returns>A component that reads the current state before rendering.</returns>
    public static IMessageBody Bind<T>(State<T> source) =>
        new BoundMessageBody<T>(source, value => new Subtext(value));

    /// <summary>Creates secondary text that follows the current state value.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="source">The state whose value the component observes.</param>
    /// <param name="format">The transformation from the current state value to display text.</param>
    /// <returns>A component that reads the current state before rendering.</returns>
    public static IMessageBody Bind<T>(State<T> source, Func<T, string> format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new BoundMessageBody<T>(source, value => new Subtext(format(value)));
    }

    /// <summary>Copies the captured text with an explicit alignment.</summary>
    /// <param name="alignment">The alignment to apply in display cells.</param>
    /// <returns>A new component with the requested alignment.</returns>
    public Subtext With(Alignment alignment) => new(this, alignment);
}

/// <summary>Displays text with an explicit colour, a named token or the surrounding message marker colour.</summary>
public sealed class ColoredText : TextBase, IMessageBody
{
    /// <summary>Captures a value with an optional explicit RGB colour.</summary>
    /// <param name="value">The original value to capture.</param>
    /// <param name="colour">An optional foreground colour in #RRGGBB form. Null inherits the surrounding message colour or uses the normal foreground.</param>
    public ColoredText(object? value, string? colour = null)
        : this(value, ValidateColour(colour), token: null) { }

    private ColoredText(object? value, string? colour, string? token) : base(value)
    {
        Colour = colour;
        Token = token;
    }

    private ColoredText(ColoredText captured, Alignment alignment) : base(captured, alignment)
    {
        Colour = captured.Colour;
        Token = captured.Token;
    }

    /// <summary>Gets the explicit RGB value when one was supplied.</summary>
    public string? Colour { get; }

    /// <summary>Gets the token identifier when a named colour was supplied.</summary>
    public string? Token { get; }

    /// <inheritdoc />
    private protected override string Kind => "colored-text";

    /// <summary>Captures a value and resolves its foreground through the active palette at render time.</summary>
    /// <param name="value">The original value to capture.</param>
    /// <param name="token">The name of a colour token in the active configuration.</param>
    public static ColoredText FromToken(object? value, string token)
    {
        ValidateToken(token);
        return new ColoredText(value, colour: null, token);
    }

    /// <summary>Creates coloured text that follows the current state value.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="source">The state whose value the component observes.</param>
    /// <param name="colour">An optional foreground colour in #RRGGBB form. Null inherits the surrounding message colour or uses the normal foreground.</param>
    /// <param name="format">An optional transformation from the current state value to display text.</param>
    /// <returns>A component that reads the current state before rendering.</returns>
    public static IMessageBody Bind<T>(State<T> source, string? colour = null, Func<T, string>? format = null)
    {
        colour = ValidateColour(colour);
        return new BoundMessageBody<T>(source, value =>
            new ColoredText(format is null ? value : format(value), colour, token: null));
    }

    /// <summary>Tracks a state value using a named token for its colour.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="source">The state whose value the component observes.</param>
    /// <param name="token">The name of a colour token in the active configuration.</param>
    /// <param name="format">An optional transformation from the current state value to display text.</param>
    /// <returns>A component that reads the current state before rendering.</returns>
    public static IMessageBody BindFromToken<T>(State<T> source, string token, Func<T, string>? format = null)
    {
        ValidateToken(token);
        return new BoundMessageBody<T>(source, value =>
            new ColoredText(format is null ? value : format(value), colour: null, token));
    }

    /// <summary>Copies the coloured text with an explicit alignment.</summary>
    /// <param name="alignment">The alignment to apply in display cells.</param>
    /// <returns>A new component with the requested alignment.</returns>
    public ColoredText With(Alignment alignment) => new(this, alignment);

    /// <inheritdoc />
    public override ComponentDescription ToDescription()
    {
        var choice = Colour is not null ? ColourDescription("literal", "value", Colour)
            : Token is not null ? ColourDescription("token", "name", Token)
            : ColourDescription("inherit");
        var description = base.ToDescription();
        return description with { Fields = new PortableValue.Record(description.Fields.Fields.Add("colour", choice)) };
    }

    private static PortableValue.Record ColourDescription(string mode, string? key = null, string? value = null)
    {
        var fields = System.Collections.Immutable.ImmutableDictionary<string, PortableValue>.Empty
            .Add("mode", new PortableValue.Text(mode));
        return new PortableValue.Record(key is null ? fields : fields.Add(key, new PortableValue.Text(value!)));
    }

    private static void ValidateToken(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        TextValidation.RequireUnicode(token);
    }

    private static string? ValidateColour(string? colour)
    {
        if (colour is not null && (colour.Length != 7 || colour[0] != '#' || !colour.Skip(1).All(char.IsAsciiHexDigit)))
            throw new ArgumentException("Expected a colour in #RRGGBB form.", nameof(colour));
        return colour;
    }
}

/// <summary>Presents an inline command fragment using the command token.</summary>
public sealed class Command : TextBase, IInlineContent
{
    /// <summary>Captures the command text to display.</summary>
    /// <param name="value">The original value to capture.</param>
    public Command(string value) : base(value ?? throw new ArgumentNullException(nameof(value)))
    {
        ContentCapture.RequireSingleLine(Value, nameof(value));
    }

    /// <inheritdoc />
    private protected override string Kind => "command";
}

/// <summary>Pairs a semantic message marker with an inline text body.</summary>
public abstract class SymbolTextBase : IComponent
{
    /// <summary>Captures the message body for a built-in role.</summary>
    private protected SymbolTextBase(IMessageBody body) => Body = body ?? throw new ArgumentNullException(nameof(body));

    /// <summary>Gets the text body displayed beside the marker.</summary>
    public IMessageBody Body { get; }

    /// <summary>Gets the message kind used to select the marker and semantic token.</summary>
    private protected abstract string Kind { get; }

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create(Kind, ("body", Description.AsRecord(Body.ToDescription())));
}

/// <summary>Presents an informational message with the information marker.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public class Info(IMessageBody body) : SymbolTextBase(body)
{
    /// <summary>Creates the message from a string body.</summary>
    /// <param name="body">The text shown next to the message marker.</param>
    public Info(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }

    /// <inheritdoc />
    private protected override string Kind => "info";
}

/// <summary>Presents an informational message with both marker and body in the information colour.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public sealed class ColoredInfo(string body)
    : Info(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

/// <summary>Presents a message about work in progress with the activity marker.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public class Activity(IMessageBody body) : SymbolTextBase(body)
{
    /// <summary>Creates the message from a string body.</summary>
    /// <param name="body">The text shown next to the message marker.</param>
    public Activity(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }

    /// <inheritdoc />
    private protected override string Kind => "activity";
}

/// <summary>Presents an activity message with both marker and body in the activity colour.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public sealed class ColoredActivity(string body)
    : Activity(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

/// <summary>Presents a warning with the warning marker.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public class Warning(IMessageBody body) : SymbolTextBase(body)
{
    /// <summary>Creates the message from a string body.</summary>
    /// <param name="body">The text shown next to the message marker.</param>
    public Warning(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }

    /// <inheritdoc />
    private protected override string Kind => "warning";
}

/// <summary>Presents a warning with both marker and body in the warning colour.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public sealed class ColoredWarning(string body)
    : Warning(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

/// <summary>Presents a successful outcome with the success marker.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public class Success(IMessageBody body) : SymbolTextBase(body)
{
    /// <summary>Creates the message from a string body.</summary>
    /// <param name="body">The text shown next to the message marker.</param>
    public Success(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }

    /// <inheritdoc />
    private protected override string Kind => "success";
}

/// <summary>Presents a success message with both marker and body in the success colour.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public sealed class ColoredSuccess(string body)
    : Success(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

/// <summary>Presents a failed outcome with the failure marker.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public class Failure(IMessageBody body) : SymbolTextBase(body)
{
    /// <summary>Creates the message from a string body.</summary>
    /// <param name="body">The text shown next to the message marker.</param>
    public Failure(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }

    /// <inheritdoc />
    private protected override string Kind => "failure";
}

/// <summary>Presents a failure message with both marker and body in the failure colour.</summary>
/// <param name="body">The text shown next to the message marker.</param>
public sealed class ColoredFailure(string body)
    : Failure(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

/// <summary>Exposes the default inline representation of a value with domain-specific meaning.</summary>
/// <remarks>Library-defined semantic values retain their underlying values in structured export.</remarks>
public interface ISemanticValue
{
    /// <summary>Gets the human-readable representation to use when no explicit formatter is supplied.</summary>
    IInlineContent Presentation { get; }
}

/// <summary>Stores an exact byte count with a default presentation in binary units.</summary>
public readonly record struct ByteSize : ISemanticValue
{
    /// <summary>Creates a byte size from its exact, non-negative count.</summary>
    /// <param name="bytes">The exact, non-negative count in bytes.</param>
    public ByteSize(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        Bytes = bytes;
    }

    /// <summary>Gets the exact byte count.</summary>
    public long Bytes { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(SemanticPresentation.Binary(Bytes));
}

/// <summary>Validates text that will be displayed or serialized.</summary>
internal static class TextValidation
{
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Rejects strings with unpaired UTF-16 surrogates.</summary>
    internal static void RequireUnicode(string value) => StrictUtf8.GetByteCount(value);

    /// <summary>Identifies control characters that must be escaped or rejected in renderable text.</summary>
    internal static bool IsUnsafeControl(char character) =>
        char.IsControl(character) || character is '\u061c' or '\u200e' or '\u200f'
            or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069');
}
