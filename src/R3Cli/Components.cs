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

public abstract class TextBase : IMessageBody
{
    protected TextBase(object? value)
    {
        OriginalValue = value;
        Value = value is null ? "null" : value.ToString()
            ?? throw new ArgumentException("The value must produce text.", nameof(value));
        TextValidation.RequireUnicode(Value);
    }

    public object? OriginalValue { get; }
    public Type? OriginalType => OriginalValue?.GetType();
    public string Value { get; }
    protected abstract string Kind { get; }
    public ComponentDescription ToDescription() =>
        Description.Create(Kind, ("text", new PortableValue.Text(Value)));
}

public sealed class Text(object? value) : TextBase(value)
{
    protected override string Kind => "text";
    public static implicit operator Text(string value) => new(value);
}

public sealed class Subtext(object? value) : TextBase(value)
{
    protected override string Kind => "subtext";
}

public abstract class SymbolTextBase(IMessageBody body) : IComponent
{
    public IMessageBody Body { get; } = body ?? throw new ArgumentNullException(nameof(body));
    protected abstract string Kind { get; }

    public ComponentDescription ToDescription() =>
        Description.Create(Kind, ("body", Description.AsRecord(Body.ToDescription())));
}

public class Warning(IMessageBody body) : SymbolTextBase(body)
{
    public Warning(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }
    protected override string Kind => "warning";
}

public class Success(IMessageBody body) : SymbolTextBase(body)
{
    public Success(string body) : this(new Text(body ?? throw new ArgumentNullException(nameof(body)))) { }
    protected override string Kind => "success";
}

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
