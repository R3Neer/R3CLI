using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Groups reusable inline content in its surrounding flow.</summary>
public sealed class Inline : IInlineContent
{
    private readonly ImmutableArray<IInlineContent> _items;

    /// <summary>Captures inline items and strings in source order.</summary>
    /// <param name="items">The items to capture.</param>
    public Inline(params IEnumerable<InlineInput> items) => _items = ContentCapture.Inline(items);

    /// <summary>Captures a sequence of inline items in source order.</summary>
    /// <param name="items">The items to capture.</param>
    public Inline(IEnumerable<IInlineContent> items) => _items = ContentCapture.Inline(items);

    /// <summary>Gets the items in presentation order.</summary>
    public IReadOnlyList<IInlineContent> Items => _items;

    /// <inheritdoc />
    public ComponentDescription ToDescription() => Description.Create("inline", ("items", ContentCapture.Describe(_items)));
}

/// <summary>Composes inline pieces into a single logical line that can wrap at render time.</summary>
public sealed class Line : IComponent
{
    private readonly ImmutableArray<IInlineContent> _items;
    private readonly Alignment _alignment;

    /// <summary>Captures inline items in the order they will be laid out.</summary>
    /// <param name="items">The inline elements to capture in source order.</param>
    public Line(params IEnumerable<InlineInput> items)
        : this(ContentCapture.Inline(items), Alignment.Auto) { }

    /// <summary>Captures inline items in the order they will be laid out.</summary>
    /// <param name="items">The inline elements to capture in source order.</param>
    public Line(IEnumerable<IInlineContent> items)
        : this(ContentCapture.Inline(items), Alignment.Auto) { }

    private Line(ImmutableArray<IInlineContent> items, Alignment alignment)
    {
        _items = items;
        _alignment = alignment;
    }

    /// <summary>Gets the inline items in presentation order.</summary>
    public IReadOnlyList<IInlineContent> Items => _items;

    /// <summary>Copies the line with an explicit alignment while retaining its inline items.</summary>
    /// <param name="alignment">The alignment to apply in display cells.</param>
    /// <returns>A new component with the requested alignment.</returns>
    public Line With(Alignment alignment)
    {
        if (alignment is not (Alignment.Left or Alignment.Center or Alignment.Right or Alignment.Justify))
            throw new ArgumentOutOfRangeException(nameof(alignment));
        return new Line(_items, alignment);
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription()
    {
        var items = ContentCapture.Describe(_items);
        return _alignment == Alignment.Auto ? Description.Create("line", ("items", items))
            : Description.Create("line", ("items", items),
                ("alignment", new PortableValue.Text(_alignment.ToString().ToLowerInvariant())));
    }
}

/// <summary>Inserts an explicit empty output line between components.</summary>
public sealed class BlankLine : IComponent
{
    /// <inheritdoc />
    public ComponentDescription ToDescription() => Description.Create("blank-line");
}

/// <summary>Displays a label next to a formatted value with optional column padding.</summary>
public sealed class Field : IComponent
{
    /// <summary>Captures a label and the text representation of its value.</summary>
    /// <param name="label">The label shown before the field value.</param>
    /// <param name="value">The original value to capture.</param>
    /// <param name="separator">An optional tab leader. A field uses its default spacing when omitted.</param>
    public Field(string label, object? value, TabLeader? separator = null)
    {
        ValidateLabel(label);
        Value = value is ISemanticValue semantic ? CaptureSemanticText(semantic) : ContentCapture.Text(value);
        ContentCapture.RequireSingleLine(Value, nameof(value));
        Label = label;
        OriginalValue = value;
        Separator = separator;
    }

    /// <summary>Keeps a field value in sync with a state value after mounting.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="label">The label shown before the field value.</param>
    /// <param name="source">The state whose value the component observes.</param>
    /// <param name="separator">An optional tab leader. A field uses its default spacing when omitted.</param>
    /// <returns>A field component that reads the latest value when mounted or described.</returns>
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

    /// <summary>Gets the label printed before the value.</summary>
    public string Label { get; }

    /// <summary>Gets the original captured value before formatting.</summary>
    public object? OriginalValue { get; }

    /// <summary>Gets the runtime type of the captured value, when available.</summary>
    public Type? OriginalType => OriginalValue?.GetType();

    /// <summary>Gets the display text captured for the value.</summary>
    public string Value { get; }

    /// <summary>Gets the optional tab leader applied after the label.</summary>
    public TabLeader? Separator { get; }

    /// <inheritdoc />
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

/// <summary>Captures a non-empty visible symbol or repeating pattern.</summary>
public readonly record struct Symbol
{
    private readonly string? _value;

    /// <summary>Creates a symbol after validating its characters.</summary>
    /// <param name="value">The original value to capture.</param>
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

    /// <summary>Gets the validated pattern. A default-initialized symbol has no value.</summary>
    public string Value => _value ?? throw new InvalidOperationException("The default symbol is invalid.");

    /// <summary>Rejects an uninitialized symbol at the point where a component captures it.</summary>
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

/// <summary>Fills display cells up to a target offset within the line.</summary>
public readonly record struct TabLeader : IInlineContent
{
    /// <summary>Creates a tab stop with optional fill.</summary>
    /// <param name="width">The target offset measured from the start of the line in display cells.</param>
    /// <param name="symbol">The symbol or repeating pattern to display.</param>
    public TabLeader(int width, Symbol? symbol = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        symbol?.RequireValid(nameof(symbol));
        Width = width;
        Symbol = symbol;
    }

    /// <summary>Gets the target offset in display cells from the start of the line.</summary>
    public int Width { get; }

    /// <summary>Gets the optional repeating fill pattern. Spaces are used when it is absent.</summary>
    public Symbol? Symbol { get; }

    /// <inheritdoc />
    public ComponentDescription ToDescription()
    {
        var width = new PortableValue.Integer(Width);
        return Symbol is { } symbol
            ? Description.Create("tab-leader", ("width", width), ("symbol", new PortableValue.Text(symbol.Value)))
            : Description.Create("tab-leader", ("width", width));
    }
}

/// <summary>Draws a horizontal rule across the available cells.</summary>
public sealed class Separator : IComponent
{
    private readonly Symbol? _symbol;

    /// <summary>Creates a horizontal rule with the supplied pattern or the default line glyph.</summary>
    public Separator() { }

    /// <summary>Creates a horizontal rule with the supplied pattern or the default line glyph.</summary>
    /// <param name="symbol">The symbol or repeating pattern to display.</param>
    public Separator(Symbol symbol)
    {
        symbol.RequireValid(nameof(symbol));
        _symbol = symbol;
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription() => _symbol is { } symbol
        ? Description.Create("separator", ("symbol", new PortableValue.Text(symbol.Value)))
        : Description.Create("separator");
}

/// <summary>Groups ordered components under a stable handle that becomes active once mounted.</summary>
public sealed class View : IComponent
{
    private readonly ImmutableArray<IComponent> _initialContent;

    /// <summary>Captures the initial components and reserves the group's handle.</summary>
    /// <param name="content">The content to capture in presentation order.</param>
    public View(params IEnumerable<ComponentInput> content) => _initialContent = ContentCapture.Blocks(content);

    /// <summary>Captures the initial components and reserves the group's handle.</summary>
    /// <param name="content">The content to capture in presentation order.</param>
    public View(IEnumerable<IComponent> content) => _initialContent = ContentCapture.Blocks(content);

    /// <summary>Builds a view that can replace its contents when the bound state changes.</summary>
    /// <typeparam name="T">The type stored in the state.</typeparam>
    /// <param name="source">The state whose value the component observes.</param>
    /// <param name="build">A factory that builds the component from the current state value.</param>
    /// <returns>A view whose handle can be mounted like any other view.</returns>
    public static View Bind<T>(State<T> source, Func<T, IComponent> build) =>
        new(new BoundComponent<T, IComponent>(source, build));

    /// <summary>Gets the components supplied at construction.</summary>
    public IReadOnlyList<IComponent> InitialContent => _initialContent;

    /// <summary>Gets the handle reserved by this view. Updates require a mounted view.</summary>
    public ViewHandle Handle { get; } = new();

    /// <inheritdoc />
    public ComponentDescription ToDescription() =>
        Description.Create("view", ("children", ContentCapture.Describe(_initialContent)));
}

/// <summary>Captures immutable presentation inputs and converts plain strings into text components.</summary>
internal static class ContentCapture
{
    /// <summary>Captures an object's display text and reports conversion failures with the source type.</summary>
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

    /// <summary>Captures inline components in order, converting plain strings to text.</summary>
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

    /// <summary>Captures an existing sequence of inline components without converting its elements.</summary>
    internal static ImmutableArray<IInlineContent> Inline(IEnumerable<IInlineContent> content) => Components(content);

    /// <summary>Captures block components in order, converting plain strings to text.</summary>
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

    /// <summary>Captures an existing sequence of components without converting its elements.</summary>
    internal static ImmutableArray<IComponent> Blocks(IEnumerable<IComponent> content) => Components(content);

    /// <summary>Describes captured components in order for inclusion in another component description.</summary>
    internal static PortableValue.Sequence Describe<T>(ImmutableArray<T> content) where T : IComponent =>
        new([.. content.Select(component => (PortableValue)Description.AsRecord(component.ToDescription()))]);

    /// <summary>Validates that a value can appear in a single presentation line.</summary>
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
