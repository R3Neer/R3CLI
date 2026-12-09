using System.Collections.Immutable;

namespace R3Cli;

/// <summary>A standalone heading drawn with the title colour and its own separator.</summary>
public sealed class Title : TextBase
{
    /// <summary>Creates a heading from a single line of text.</summary>
    /// <param name="value">The original value to capture.</param>
    public Title(string value) : base(value ?? throw new ArgumentNullException(nameof(value)))
    {
        ContentCapture.RequireSingleLine(Value, nameof(value));
    }

    /// <inheritdoc />
    private protected override string Kind => "title";
}

/// <summary>Groups components under a heading, with the layout level derived from nesting.</summary>
public class Section : IComponent
{
    private ImmutableArray<IComponent> _children;

    /// <summary>Creates an ordered section and captures its children.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="children">The components to capture in display order.</param>
    public Section(string title, params IEnumerable<ComponentInput> children)
        : this(title, null, ContentCapture.Blocks(children)) { }

    /// <summary>Creates an ordered section and captures its children.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="count">The non-negative count shown before the heading.</param>
    /// <param name="children">The components to capture in display order.</param>
    public Section(string title, int count, params IEnumerable<ComponentInput> children)
        : this(title, (int?)count, ContentCapture.Blocks(children)) { }

    /// <summary>Creates an ordered section and captures its children.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="children">The components to capture in display order.</param>
    public Section(string title, IEnumerable<IComponent> children)
        : this(title, null, ContentCapture.Blocks(children)) { }

    /// <summary>Creates an ordered section and captures its children.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="count">The non-negative count shown before the heading.</param>
    /// <param name="children">The components to capture in display order.</param>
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

    /// <summary>Gets the heading text.</summary>
    public string Title { get; }

    /// <summary>Gets the optional count displayed before the heading.</summary>
    public int? Count { get; }

    /// <summary>Gets the child components in presentation order.</summary>
    public IReadOnlyList<IComponent> Children => _children;

    /// <summary>Creates a shallow copy of the section with the supplied children appended, preserving the original subtype.</summary>
    internal Section AppendChildren(ImmutableArray<IComponent> children)
    {
        var copy = (Section)MemberwiseClone();
        copy._children = _children.AddRange(children);
        return copy;
    }

    /// <inheritdoc />
    public virtual ComponentDescription ToDescription() => DescribeWithChildren(ContentCapture.Describe(_children));

    /// <summary>Builds the section description from its title, optional count and supplied child descriptions.</summary>
    internal virtual ComponentDescription DescribeWithChildren(PortableValue.Sequence children)
    {
        var title = new PortableValue.Text(Title);
        return Count is int count
            ? Description.Create("section", ("title", title), ("children", children),
                ("count", new PortableValue.Integer(count)))
            : Description.Create("section", ("title", title), ("children", children));
    }
}

/// <summary>A heading framed above and below by repeated symbols.</summary>
public sealed class Banner : IComponent
{
    private readonly string _title;
    private readonly Symbol? _symbol;

    /// <summary>Creates a banner using the default equals sign.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    public Banner(string title) : this(title, null) { }

    /// <summary>Creates a banner using a custom frame pattern.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="symbol">The symbol or repeating pattern to display.</param>
    public Banner(string title, Symbol symbol) : this(title, (Symbol?)symbol) { }

    private Banner(string title, Symbol? symbol)
    {
        ArgumentNullException.ThrowIfNull(title);
        ContentCapture.RequireSingleLine(title, nameof(title));
        symbol?.RequireValid(nameof(symbol));
        _title = title;
        _symbol = symbol;
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription()
    {
        var title = new PortableValue.Text(_title);
        return _symbol is { } symbol
            ? Description.Create("banner", ("title", title), ("symbol", new PortableValue.Text(symbol.Value)))
            : Description.Create("banner", ("title", title));
    }
}

/// <summary>A preformatted block that preserves whitespace and receives a background behind its contents.</summary>
public sealed class LiteralBlock : IComponent
{
    private readonly string _content;

    /// <summary>Captures the literal contents of a new block.</summary>
    /// <param name="content">The literal text, including any explicit line breaks and spaces.</param>
    public LiteralBlock(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        TextValidation.RequireUnicode(content);
        _content = content;
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("literal-block", ("content", new PortableValue.Text(_content)));
}

/// <summary>Selects the severity marker and semantic colour of a diagnostic.</summary>
public enum DiagnosticLevel
{
    /// <summary>Provides context for the user.</summary>
    Info,

    /// <summary>Confirms a successful operation.</summary>
    Success,

    /// <summary>Reports a condition that deserves attention.</summary>
    Warning,

    /// <summary>Reports a failed operation or invalid input.</summary>
    Error
}

/// <summary>Reports a condition with a stable explanation code and optional recovery guidance.</summary>
public sealed class Diagnostic : IComponent
{
    private readonly PortableValue.Record? _recoveryDescription;

    /// <summary>Creates a diagnostic with a severity, code and human-facing message.</summary>
    /// <param name="level">The severity to display.</param>
    /// <param name="code">A stable identifier without whitespace or square brackets.</param>
    /// <param name="message">The non-empty main message on one line, without surrounding whitespace.</param>
    /// <param name="details">Optional explanatory text shown below the main message.</param>
    /// <param name="recovery">An optional single line of inline text that suggests how to recover.</param>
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

    /// <summary>Gets the severity that selects the default marker and colour.</summary>
    public DiagnosticLevel Level { get; }

    /// <summary>Gets the identifier used to look up this diagnostic.</summary>
    public string Code { get; }

    /// <summary>Gets the main single-line message.</summary>
    public string Message { get; }

    /// <summary>Gets the optional explanatory text shown below the message.</summary>
    public string? Details { get; }

    /// <summary>Gets an optional inline recovery suggestion.</summary>
    public IInlineContent? Recovery { get; }

    /// <inheritdoc />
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
