using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace R3Cli;

public sealed class Line : IComponent
{
    private readonly ImmutableArray<IInlineContent> _items;
    private readonly Alignment _alignment;

    public Line(params IEnumerable<InlineInput> items)
        : this(ContentCapture.Inline(items), Alignment.Auto) { }

    public Line(IEnumerable<IInlineContent> items)
        : this(ContentCapture.Inline(items), Alignment.Auto) { }

    private Line(ImmutableArray<IInlineContent> items, Alignment alignment)
    {
        _items = items;
        _alignment = alignment;
    }

    public IReadOnlyList<IInlineContent> Items => _items;

    public Line With(Alignment alignment)
    {
        if (alignment is not (Alignment.Left or Alignment.Center or Alignment.Right or Alignment.Justify))
            throw new ArgumentOutOfRangeException(nameof(alignment));
        return new Line(_items, alignment);
    }

    public ComponentDescription ToDescription()
    {
        var items = ContentCapture.Describe(_items);
        return _alignment == Alignment.Auto ? Description.Create("line", ("items", items))
            : Description.Create("line", ("items", items),
                ("alignment", new PortableValue.Text(_alignment.ToString().ToLowerInvariant())));
    }
}

public sealed class BlankLine : IComponent
{
    public ComponentDescription ToDescription() => Description.Create("blank-line");
}

public sealed class Field : IComponent
{
    public Field(string label, object? value, TabLeader? separator = null)
    {
        ValidateLabel(label);
        Value = value is ISemanticValue semantic ? CaptureSemanticText(semantic) : ContentCapture.Text(value);
        ContentCapture.RequireSingleLine(Value, nameof(value));
        Label = label;
        OriginalValue = value;
        Separator = separator;
    }

    public static IComponent Bind<T>(string label, State<T> source, TabLeader? separator = null)
    {
        ValidateLabel(label);
        return new BoundComponent<T, IComponent>(source, value => new Field(label, value, separator));
    }

    private static void ValidateLabel(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        ContentCapture.RequireSingleLine(label, nameof(label));
    }

    public string Label { get; }
    public object? OriginalValue { get; }
    public Type? OriginalType => OriginalValue?.GetType();
    public string Value { get; }
    public TabLeader? Separator { get; }

    public ComponentDescription ToDescription()
    {
        var label = new PortableValue.Text(Label);
        var text = new PortableValue.Text(Value);
        return Separator is { } separator
            ? Description.Create("field", ("label", label), ("text", text),
                ("separator", Description.AsRecord(separator.ToDescription())))
            : Description.Create("field", ("label", label), ("text", text));
    }

    private static string CaptureSemanticText(ISemanticValue value)
    {
        var presentation = value.Presentation?.ToDescription();
        if (presentation?.Fields.Fields.GetValueOrDefault("text") is PortableValue.Text text)
            return text.Value;
        throw new ArgumentException("A semantic value used in a field must provide text.", nameof(value));
    }
}

public readonly record struct Symbol
{
    private readonly string? _value;

    public Symbol(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        ContentCapture.RequireSingleLine(value, nameof(value));
        if (char.IsWhiteSpace(value[0]))
            throw new ArgumentException("A pattern cannot start with a space.", nameof(value));

        var graphemes = StringInfo.GetTextElementEnumerator(value);
        while (graphemes.MoveNext())
        {
            string grapheme = graphemes.GetTextElement();
            if (grapheme != " " && !grapheme.EnumerateRunes().Any(IsVisibleBase))
                throw new ArgumentException("A pattern must contain only printable graphemes and ordinary spaces.", nameof(value));
        }

        _value = value;
    }

    public string Value => _value ?? throw new InvalidOperationException("The default symbol is invalid.");

    internal void RequireValid(string parameterName)
    {
        if (_value is null)
            throw new ArgumentException("The default symbol is invalid.", parameterName);
    }

    private static bool IsVisibleBase(Rune rune) =>
        rune.Value is not (0x115F or 0x1160 or 0x2800 or 0x3164 or 0xFFA0)
        && Rune.GetUnicodeCategory(rune) is not
            (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark or UnicodeCategory.Format or UnicodeCategory.SpaceSeparator);
}

public readonly record struct TabLeader : IInlineContent
{
    public TabLeader(int width, Symbol? symbol = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        symbol?.RequireValid(nameof(symbol));
        Width = width;
        Symbol = symbol;
    }

    public int Width { get; }
    public Symbol? Symbol { get; }

    public ComponentDescription ToDescription()
    {
        var width = new PortableValue.Integer(Width);
        return Symbol is { } symbol
            ? Description.Create("tab-leader", ("width", width), ("symbol", new PortableValue.Text(symbol.Value)))
            : Description.Create("tab-leader", ("width", width));
    }
}

public sealed class Separator : IComponent
{
    private readonly Symbol? _symbol;

    public Separator() { }

    public Separator(Symbol symbol)
    {
        symbol.RequireValid(nameof(symbol));
        _symbol = symbol;
    }

    public ComponentDescription ToDescription() => _symbol is { } symbol
        ? Description.Create("separator", ("symbol", new PortableValue.Text(symbol.Value)))
        : Description.Create("separator");
}

public sealed class View : IComponent
{
    private readonly ImmutableArray<IComponent> _initialContent;

    public View(params IEnumerable<ComponentInput> content) => _initialContent = ContentCapture.Blocks(content);
    public View(IEnumerable<IComponent> content) => _initialContent = ContentCapture.Blocks(content);

    public static View Bind<T>(State<T> source, Func<T, IComponent> build) =>
        new(new BoundComponent<T, IComponent>(source, build));

    public IReadOnlyList<IComponent> InitialContent => _initialContent;
    public ViewHandle Handle { get; } = new();

    public ComponentDescription ToDescription() =>
        Description.Create("view", ("children", ContentCapture.Describe(_initialContent)));
}

internal static class ContentCapture
{
    internal static string Text(object? value)
    {
        if (value is null)
            return "null";
        try
        {
            return value.ToString() ?? string.Empty;
        }
        catch (Exception exception)
        {
            throw new ArgumentException($"Could not capture text from {value.GetType()}.", nameof(value), exception);
        }
    }

    internal static ImmutableArray<IInlineContent> Inline(IEnumerable<InlineInput> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return [.. content.Select(item => item.Value switch
        {
            IInlineContent component => component,
            string text => new Text(text),
            _ => throw new ArgumentException("Expected inline content or a string.", nameof(content))
        })];
    }

    internal static ImmutableArray<IInlineContent> Inline(IEnumerable<IInlineContent> content) => Components(content);

    internal static ImmutableArray<IComponent> Blocks(IEnumerable<ComponentInput> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return [.. content.Select(item => item.Value switch
        {
            IComponent component => component,
            string text => new Text(text),
            _ => throw new ArgumentException("Expected a component or a string.", nameof(content))
        })];
    }

    internal static ImmutableArray<IComponent> Blocks(IEnumerable<IComponent> content) => Components(content);

    internal static PortableValue.Sequence Describe<T>(ImmutableArray<T> content) where T : IComponent =>
        new([.. content.Select(component => (PortableValue)Description.AsRecord(component.ToDescription()))]);

    internal static void RequireSingleLine(string value, string parameterName)
    {
        TextValidation.RequireUnicode(value);
        if (value.Any(character => TextValidation.IsUnsafeControl(character) || character is '\u2028' or '\u2029'))
            throw new ArgumentException("A single-line string cannot contain control characters.", parameterName);
    }

    private static ImmutableArray<T> Components<T>(IEnumerable<T> content) where T : IComponent
    {
        ArgumentNullException.ThrowIfNull(content);
        return [.. content.Select(item => item
            ?? throw new ArgumentException("A component collection cannot contain null.", nameof(content)))];
    }
}
