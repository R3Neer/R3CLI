using System.Collections.Immutable;

namespace R3Cli;

public sealed class OptionName(string name) : IInlineContent
{
    private readonly string _name = HelpSyntax.CaptureName(name, option: true);

    public ComponentDescription ToDescription() =>
        Description.Create("option-name", ("name", new PortableValue.Text(_name)));
}

public sealed class ArgumentName(string name) : IInlineContent
{
    private readonly string _name = HelpSyntax.CaptureName(name, option: false);

    public ComponentDescription ToDescription() =>
        Description.Create("argument-name", ("name", new PortableValue.Text(_name)));
}

public sealed class SyntaxSequence : IInlineContent
{
    private readonly ImmutableArray<IInlineContent> _items;

    public SyntaxSequence(params IEnumerable<InlineInput> items) : this(ContentCapture.Inline(items)) { }

    public SyntaxSequence(IEnumerable<IInlineContent> items) : this(ContentCapture.Inline(items)) { }

    private SyntaxSequence(ImmutableArray<IInlineContent> items)
    {
        if (items.IsEmpty)
            throw new ArgumentException("Expected at least one syntax item.", nameof(items));
        _items = items;
    }

    public ComponentDescription ToDescription() =>
        Description.Create("syntax-sequence", ("items", ContentCapture.Describe(_items)));
}

public sealed class Optional(InlineInput item) : IInlineContent
{
    private readonly IInlineContent _item = HelpSyntax.CaptureItem(item);

    public ComponentDescription ToDescription() =>
        Description.Create("optional", ("item", Description.AsRecord(_item.ToDescription())));
}

public sealed class Repeated(InlineInput item) : IInlineContent
{
    private readonly IInlineContent _item = HelpSyntax.CaptureItem(item);

    public ComponentDescription ToDescription() =>
        Description.Create("repeated", ("item", Description.AsRecord(_item.ToDescription())));
}

public sealed class Alternatives : IInlineContent
{
    private readonly ImmutableArray<IInlineContent> _items;

    public Alternatives(params IEnumerable<InlineInput> items) : this(ContentCapture.Inline(items)) { }

    public Alternatives(IEnumerable<IInlineContent> items) : this(ContentCapture.Inline(items)) { }

    private Alternatives(ImmutableArray<IInlineContent> items)
    {
        if (items.Length < 2)
            throw new ArgumentException("Expected at least two alternatives.", nameof(items));
        _items = items;
    }

    public ComponentDescription ToDescription() =>
        Description.Create("alternatives", ("items", ContentCapture.Describe(_items)));
}

internal static class HelpSyntax
{
    internal static string CaptureName(string name, bool option)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ContentCapture.RequireSingleLine(name, nameof(name));
        if (name.Any(character => char.IsWhiteSpace(character) || character is '<' or '>' or '[' or ']' or '|')
            || option && name[0] == '-')
            throw new ArgumentException("Supply a syntax name without whitespace or generated delimiters.", nameof(name));
        return name;
    }

    internal static IInlineContent CaptureItem(InlineInput item) => item.Value switch
    {
        IInlineContent component => component,
        string text => new Text(text),
        _ => throw new ArgumentException("Expected inline syntax content or a string.", nameof(item))
    };
}
