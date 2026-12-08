using System.Collections.Immutable;

namespace R3Cli;

public sealed class Title : TextBase
{
    public Title(string value) : base(value ?? throw new ArgumentNullException(nameof(value)))
    {
        ContentCapture.RequireSingleLine(Value, nameof(value));
    }

    protected override string Kind => "title";
}

public class Section : IComponent
{
    private ImmutableArray<IComponent> _children;

    public Section(string title, params IEnumerable<ComponentInput> children)
        : this(title, null, ContentCapture.Blocks(children)) { }

    public Section(string title, int count, params IEnumerable<ComponentInput> children)
        : this(title, (int?)count, ContentCapture.Blocks(children)) { }

    public Section(string title, IEnumerable<IComponent> children)
        : this(title, null, ContentCapture.Blocks(children)) { }

    public Section(string title, int count, IEnumerable<IComponent> children)
        : this(title, (int?)count, ContentCapture.Blocks(children)) { }

    private Section(string title, int? count, ImmutableArray<IComponent> children)
    {
        ArgumentNullException.ThrowIfNull(title);
        ContentCapture.RequireSingleLine(title, nameof(title));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));

        Title = title;
        Count = count;
        _children = children;
    }

    public string Title { get; }
    public int? Count { get; }
    public IReadOnlyList<IComponent> Children => _children;

    internal Section AppendChildren(ImmutableArray<IComponent> children)
    {
        var copy = (Section)MemberwiseClone();
        copy._children = _children.AddRange(children);
        return copy;
    }

    public virtual ComponentDescription ToDescription() => DescribeWithChildren(ContentCapture.Describe(_children));

    internal virtual ComponentDescription DescribeWithChildren(PortableValue.Sequence children)
    {
        var title = new PortableValue.Text(Title);
        return Count is int count
            ? Description.Create("section", ("title", title), ("children", children),
                ("count", new PortableValue.Integer(count)))
            : Description.Create("section", ("title", title), ("children", children));
    }
}

public sealed class Banner : IComponent
{
    private readonly string _title;
    private readonly Symbol? _symbol;

    public Banner(string title) : this(title, null) { }

    public Banner(string title, Symbol symbol) : this(title, (Symbol?)symbol) { }

    private Banner(string title, Symbol? symbol)
    {
        ArgumentNullException.ThrowIfNull(title);
        ContentCapture.RequireSingleLine(title, nameof(title));
        symbol?.RequireValid(nameof(symbol));
        _title = title;
        _symbol = symbol;
    }

    public ComponentDescription ToDescription()
    {
        var title = new PortableValue.Text(_title);
        return _symbol is { } symbol
            ? Description.Create("banner", ("title", title), ("symbol", new PortableValue.Text(symbol.Value)))
            : Description.Create("banner", ("title", title));
    }
}

public sealed class LiteralBlock : IComponent
{
    private readonly string _content;

    public LiteralBlock(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        TextValidation.RequireUnicode(content);
        _content = content;
    }

    public ComponentDescription ToDescription() =>
        Description.Create("literal-block", ("content", new PortableValue.Text(_content)));
}

public enum DiagnosticLevel { Info, Success, Warning, Error }

public sealed class Diagnostic : IComponent
{
    private readonly PortableValue.Record? _recoveryDescription;

    public Diagnostic(DiagnosticLevel level, string code, string message,
        string? details = null, InlineInput? recovery = null)
    {
        if (!Enum.IsDefined(level))
            throw new ArgumentOutOfRangeException(nameof(level));

        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ContentCapture.RequireSingleLine(code, nameof(code));
        if (code.Any(character => char.IsWhiteSpace(character) || character is '[' or ']'))
            throw new ArgumentException("The diagnostic code cannot contain whitespace or brackets.", nameof(code));

        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        ContentCapture.RequireSingleLine(message, nameof(message));
        if (char.IsWhiteSpace(message[0]) || char.IsWhiteSpace(message[^1]))
            throw new ArgumentException("The diagnostic message cannot start or end with whitespace.", nameof(message));

        if (details is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(details);
            TextValidation.RequireUnicode(details);
        }

        Level = level;
        Code = code;
        Message = message;
        Details = details;
        if (recovery is { } input)
        {
            Recovery = input.Value switch
            {
                string text => new Text(text),
                IInlineContent content => content,
                _ => throw new ArgumentException("Expected inline recovery content or a string.", nameof(recovery))
            };
            var description = Recovery.ToDescription();
            if (description.Fields.Fields.GetValueOrDefault("text") is not PortableValue.Text textValue
                || string.IsNullOrWhiteSpace(textValue.Value) || textValue.Value.Any(IsLineBreak))
                throw new ArgumentException("The recovery must contain nonblank inline text on one line.", nameof(recovery));
            TextValidation.RequireUnicode(textValue.Value);
            _recoveryDescription = Description.AsRecord(description);
        }
    }

    public DiagnosticLevel Level { get; }
    public string Code { get; }
    public string Message { get; }
    public string? Details { get; }
    public IInlineContent? Recovery { get; }

    public ComponentDescription ToDescription()
    {
        List<(string Key, PortableValue Value)> fields =
        [
            ("level", new PortableValue.Text(Level.ToString().ToLowerInvariant())),
            ("code", new PortableValue.Text(Code)),
            ("message", new PortableValue.Text(Message))
        ];
        if (Details is not null)
            fields.Add(("details", new PortableValue.Text(Details)));
        if (_recoveryDescription is not null)
            fields.Add(("recovery", _recoveryDescription));
        return Description.Create("diagnostic", [.. fields]);
    }

    private static bool IsLineBreak(char character) =>
        character is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029';
}
