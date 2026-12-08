namespace R3Cli;

public interface IComponent
{
    ComponentDescription ToDescription();
}

public interface IInlineContent : IComponent;
public interface IMessageBody : IInlineContent { string Value { get; } }

public enum Alignment { Auto, Left, Right, Center, Justify }

public union InlineInput(IInlineContent, string);
public union ComponentInput(IComponent, string);

public abstract class TextBase : IComponent
{
    private readonly Alignment _alignment;

    protected TextBase(object? value)
    {
        OriginalValue = value;
        Value = ContentCapture.Text(value);
        TextValidation.RequireUnicode(Value);
    }

    protected TextBase(TextBase captured, Alignment alignment)
    {
        if (alignment is not (Alignment.Left or Alignment.Center or Alignment.Right or Alignment.Justify))
            throw new ArgumentOutOfRangeException(nameof(alignment));

        OriginalValue = captured.OriginalValue;
        Value = captured.Value;
        _alignment = alignment;
    }

    public object? OriginalValue { get; }
    public Type? OriginalType => OriginalValue?.GetType();
    public string Value { get; }
    protected abstract string Kind { get; }

    public virtual ComponentDescription ToDescription()
    {
        var text = new PortableValue.Text(Value);
        return _alignment == Alignment.Auto ? Description.Create(Kind, ("text", text))
            : Description.Create(Kind, ("text", text),
                ("alignment", new PortableValue.Text(_alignment.ToString().ToLowerInvariant())));
    }
}

public sealed class Text : TextBase, IMessageBody
{
    public Text(object? value) : base(value) { }

    private Text(Text captured, Alignment alignment) : base(captured, alignment) { }

    protected override string Kind => "text";

    public static IMessageBody Bind<T>(State<T> source) =>
        new BoundMessageBody<T>(source, value => new Text(value));

    public static IMessageBody Bind<T>(State<T> source, Func<T, string> format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new BoundMessageBody<T>(source, value => new Text(format(value)));
    }

    public Text With(Alignment alignment) => new(this, alignment);
    public static implicit operator Text(string value) => new(value);
}

public sealed class Subtext : TextBase, IMessageBody
{
    public Subtext(object? value) : base(value) { }

    private Subtext(Subtext captured, Alignment alignment) : base(captured, alignment) { }

    protected override string Kind => "subtext";

    public static IMessageBody Bind<T>(State<T> source) =>
        new BoundMessageBody<T>(source, value => new Subtext(value));

    public static IMessageBody Bind<T>(State<T> source, Func<T, string> format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new BoundMessageBody<T>(source, value => new Subtext(format(value)));
    }

    public Subtext With(Alignment alignment) => new(this, alignment);
}

public sealed class ColoredText : TextBase, IMessageBody
{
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

    public string? Colour { get; }
    public string? Token { get; }
    protected override string Kind => "colored-text";

    public static ColoredText FromToken(object? value, string token)
    {
        ValidateToken(token);
        return new ColoredText(value, colour: null, token);
    }

    public static IMessageBody Bind<T>(State<T> source, string? colour = null, Func<T, string>? format = null)
    {
        colour = ValidateColour(colour);
        return new BoundMessageBody<T>(source, value =>
            new ColoredText(format is null ? value : format(value), colour, token: null));
    }

    public static IMessageBody BindFromToken<T>(State<T> source, string token, Func<T, string>? format = null)
    {
        ValidateToken(token);
        return new BoundMessageBody<T>(source, value =>
            new ColoredText(format is null ? value : format(value), colour: null, token));
    }

    public ColoredText With(Alignment alignment) => new(this, alignment);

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

public sealed class Command : TextBase, IInlineContent
{
    public Command(string value) : base(value ?? throw new ArgumentNullException(nameof(value)))
    {
        ContentCapture.RequireSingleLine(Value, nameof(value));
    }

    protected override string Kind => "command";
}

public abstract class SymbolTextBase(IMessageBody body) : IComponent
{
    public IMessageBody Body { get; } = body ?? throw new ArgumentNullException(nameof(body));
    protected abstract string Kind { get; }

    public ComponentDescription ToDescription() =>
        Description.Create(Kind, ("body", Description.AsRecord(Body.ToDescription())));
}

public class Info(IMessageBody body) : SymbolTextBase(body)
{
    public Info(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }
    protected override string Kind => "info";
}

public sealed class ColoredInfo(string body)
    : Info(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

public class Activity(IMessageBody body) : SymbolTextBase(body)
{
    public Activity(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }
    protected override string Kind => "activity";
}

public sealed class ColoredActivity(string body)
    : Activity(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

public class Warning(IMessageBody body) : SymbolTextBase(body)
{
    public Warning(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }
    protected override string Kind => "warning";
}

public sealed class ColoredWarning(string body)
    : Warning(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

public class Success(IMessageBody body) : SymbolTextBase(body)
{
    public Success(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }
    protected override string Kind => "success";
}

public sealed class ColoredSuccess(string body)
    : Success(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

public class Failure(IMessageBody body) : SymbolTextBase(body)
{
    public Failure(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }
    protected override string Kind => "failure";
}

public sealed class ColoredFailure(string body)
    : Failure(new ColoredText(body ?? throw new ArgumentNullException(nameof(body))));

public interface ISemanticValue
{
    IInlineContent Presentation { get; }
}

public readonly record struct ByteSize : ISemanticValue
{
    public ByteSize(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        Bytes = bytes;
    }

    public long Bytes { get; }

    public IInlineContent Presentation
    {
        get
        {
            ReadOnlySpan<string> units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
            decimal size = Bytes;
            int unit = 0;
            while (size >= 1024 && unit < units.Length - 1)
            {
                size /= 1024;
                unit++;
            }

            return new Text(FormattableString.Invariant($"{size:0.##} {units[unit]}"));
        }
    }
}

internal static class TextValidation
{
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);

    internal static void RequireUnicode(string value) => StrictUtf8.GetByteCount(value);

    internal static bool IsUnsafeControl(char character) =>
        char.IsControl(character) || character is '\u061c' or '\u200e' or '\u200f'
            or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069');
}
