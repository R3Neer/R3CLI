using System.Collections.Immutable;

namespace R3Cli;

/// <summary>Displays a command option with its option prefix.</summary>
/// <param name="name">The option name without its leading dashes.</param>
public sealed class OptionName(string name) : IInlineContent
{
    private readonly string _name = HelpSyntax.CaptureName(name, option: true);

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("option-name", ("name", new PortableValue.Text(_name)));
}

/// <summary>Displays an argument placeholder enclosed in angle brackets.</summary>
/// <param name="name">The argument name without angle brackets.</param>
public sealed class ArgumentName(string name) : IInlineContent
{
    private readonly string _name = HelpSyntax.CaptureName(name, option: false);

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("argument-name", ("name", new PortableValue.Text(_name)));
}

/// <summary>Presents an ordered sequence of command syntax elements.</summary>
public sealed class SyntaxSequence : IInlineContent
{
    private readonly ImmutableArray<IInlineContent> _items;

    /// <summary>Captures the elements in the order accepted by the command.</summary>
    /// <param name="items">The inline elements to capture in source order.</param>
    public SyntaxSequence(params IEnumerable<InlineInput> items) : this(ContentCapture.Inline(items)) { }

    /// <summary>Captures the elements in the order accepted by the command.</summary>
    /// <param name="items">The inline elements to capture in source order.</param>
    public SyntaxSequence(IEnumerable<IInlineContent> items) : this(ContentCapture.Inline(items)) { }

    private SyntaxSequence(ImmutableArray<IInlineContent> items)
    {
        if (items.IsEmpty)
            throw new ArgumentException("Expected at least one syntax item.", nameof(items));
        _items = items;
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("syntax-sequence", ("items", ContentCapture.Describe(_items)));
}

/// <summary>Encloses syntax in brackets to indicate that it can be omitted.</summary>
/// <param name="item">The inline syntax element to wrap.</param>
public sealed class Optional(InlineInput item) : IInlineContent
{
    private readonly IInlineContent _item = HelpSyntax.CaptureItem(item);

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("optional", ("item", Description.AsRecord(_item.ToDescription())));
}

/// <summary>Marks syntax with an ellipsis to indicate repetition.</summary>
/// <param name="item">The inline syntax element to wrap.</param>
public sealed class Repeated(InlineInput item) : IInlineContent
{
    private readonly IInlineContent _item = HelpSyntax.CaptureItem(item);

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("repeated", ("item", Description.AsRecord(_item.ToDescription())));
}

/// <summary>Presents a selection of syntax alternatives separated by vertical bars.</summary>
public sealed class Alternatives : IInlineContent
{
    private readonly ImmutableArray<IInlineContent> _items;

    /// <summary>Creates a choice from at least two syntax elements.</summary>
    /// <param name="items">The inline elements to capture in source order.</param>
    public Alternatives(params IEnumerable<InlineInput> items) : this(ContentCapture.Inline(items)) { }

    /// <summary>Creates a choice from at least two syntax elements.</summary>
    /// <param name="items">The inline elements to capture in source order.</param>
    public Alternatives(IEnumerable<IInlineContent> items) : this(ContentCapture.Inline(items)) { }

    private Alternatives(ImmutableArray<IInlineContent> items)
    {
        if (items.Length < 2)
            throw new ArgumentException("Expected at least two alternatives.", nameof(items));
        _items = items;
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("alternatives", ("items", ContentCapture.Describe(_items)));
}

/// <summary>Normalizes and validates the inline elements accepted by help syntax components.</summary>
internal static class HelpSyntax
{
    /// <summary>Validates a bare parameter or option name before it receives any syntax decoration.</summary>
    internal static string CaptureName(string name, bool option)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ContentCapture.RequireSingleLine(name, nameof(name));
        if (name.Any(character => char.IsWhiteSpace(character) || character is '<' or '>' or '[' or ']' or '|')
            || option && name[0] == '-')
            throw new ArgumentException("Supply a syntax name without whitespace or generated delimiters.", nameof(name));
        return name;
    }

    /// <summary>Captures one inline element for a help syntax wrapper.</summary>
    internal static IInlineContent CaptureItem(InlineInput item) => item.Value switch
    {
        IInlineContent component => component,
        string text => new Text(text),
        _ => throw new ArgumentException("Expected inline syntax content or a string.", nameof(item))
    };
}
