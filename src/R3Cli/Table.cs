using System.Collections.Immutable;

namespace R3Cli;

public sealed class Row
{
    private readonly ImmutableArray<object?> _values;
    private readonly ImmutableArray<string> _fieldNames;
    private readonly ImmutableDictionary<string, object?>? _fields;

    public Row(params IEnumerable<object?> values) : this(values, null) { }

    internal Row(IEnumerable<object?> values, object? source)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = [.. values];
        Source = source;
    }

    private Row(IReadOnlyDictionary<string, object?> fields)
    {
        var entries = fields.ToArray();
        _fieldNames = [.. entries.Select(entry => entry.Key)];
        _values = [.. entries.Select(entry => entry.Value)];
        _fields = entries.ToImmutableDictionary(StringComparer.Ordinal);
    }

    public static Row FromFields(IReadOnlyDictionary<string, object?> fields) =>
        new(fields ?? throw new ArgumentNullException(nameof(fields)));

    public int Count => _values.Length;
    public IReadOnlyList<object?> Values => _values;
    public IReadOnlyList<string>? FieldNames => _fields is null ? null : _fieldNames;
    public object? Source { get; }
    public object? this[int index] => _values[index];
    public object? this[string field] => _fields is null
        ? throw new KeyNotFoundException($"The row has no field '{field}'.")
        : _fields[field];

    public bool TryGetValue(string field, out object? value)
    {
        value = null;
        return _fields?.TryGetValue(field, out value) ?? false;
    }
}

public sealed class Column
{
    public Column(string header, int index, Func<object?, InlineInput>? presentation = null,
        Alignment alignment = Alignment.Auto) : this(header, presentation, alignment)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        Index = index;
    }

    public Column(string header, string field, Func<object?, InlineInput>? presentation = null,
        Alignment alignment = Alignment.Auto) : this(header, presentation, alignment)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        Field = field;
    }

    private Column(string header, Func<object?, InlineInput>? presentation, Alignment alignment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(header);
        TextValidation.RequireUnicode(header);
        if (header.Any(TextValidation.IsUnsafeControl))
            throw new ArgumentException("A header must fit on one logical line.", nameof(header));
        if (alignment is not (Alignment.Auto or Alignment.Left or Alignment.Right or Alignment.Center))
            throw new ArgumentOutOfRangeException(nameof(alignment));
        Header = header;
        Presentation = presentation;
        Alignment = alignment;
    }

    public static Column For<TValue>(string header, int index,
        Func<TValue, InlineInput> presentation, Alignment alignment = Alignment.Auto) =>
        new(header, index, Typed(presentation), alignment);

    public static Column For<TValue>(string header, string field,
        Func<TValue, InlineInput> presentation, Alignment alignment = Alignment.Auto) =>
        new(header, field, Typed(presentation), alignment);

    private static Func<object?, InlineInput> Typed<TValue>(Func<TValue, InlineInput> presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        return value => presentation((TValue)value!);
    }

    public string Header { get; }
    public int? Index { get; }
    public string? Field { get; }
    public Func<object?, InlineInput>? Presentation { get; }
    public Alignment Alignment { get; }

    internal object? Select(Row row) => Index is int index ? row[index] : row[Field!];
}

public sealed class Column<TData>(string header, Func<TData, object?> value,
    Func<object?, InlineInput>? presentation = null, Alignment alignment = Alignment.Auto)
{
    public string Header { get; } = header;
    public Func<TData, object?> Value { get; } = value ?? throw new ArgumentNullException(nameof(value));
    public Func<object?, InlineInput>? Presentation { get; } = presentation;
    public Alignment Alignment { get; } = alignment;
}

public sealed class Table : IComponent
{
    private readonly CapturedTable _capture;

    public Table(IEnumerable<Column> columns, Row firstRow, params IEnumerable<Row> remainingRows)
        : this(columns, remainingRows.Prepend(firstRow)) { }

    public Table(IEnumerable<string> columns, Row firstRow, params IEnumerable<Row> remainingRows)
        : this(columns, remainingRows.Prepend(firstRow)) { }

    public Table(IEnumerable<string> columns, IEnumerable<Row> rows)
        : this(columns.Select((header, index) => new Column(header, index)), rows) { }

    public Table(IEnumerable<Column> columns, IEnumerable<Row> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        ImmutableArray<Column> capturedColumns = [.. columns];
        ImmutableArray<Row> capturedRows = [.. rows];
        if (capturedColumns.IsEmpty || capturedRows.IsEmpty || capturedColumns.Contains(null!) || capturedRows.Contains(null!))
            throw new ArgumentException("A table needs at least one column and one row.");

        var columnDescriptions = capturedColumns.Select(column =>
            (PortableValue)new PortableValue.Record(new Dictionary<string, PortableValue>
            {
                ["header"] = new PortableValue.Text(column.Header),
                ["alignment"] = new PortableValue.Text(column.Alignment.ToString().ToLowerInvariant())
            }.ToImmutableDictionary(StringComparer.Ordinal)));

        var capturedCells = capturedRows.Select(row =>
            (PortableValue)new PortableValue.Sequence([.. capturedColumns.Select(column =>
            {
                var value = column.Select(row);
                var inline = column.Presentation is { } presentation
                    ? presentation(value).Value switch { IInlineContent item => item, string text => new Text(text), _ => throw new ArgumentException("Expected inline content.") }
                    : value switch
                    {
                        IInlineContent content => content,
                        ISemanticValue semantic => semantic.Presentation,
                        _ => new Text(value)
                    };
                return (PortableValue)Description.AsRecord(inline.ToDescription());
            })]));

        _capture = new(capturedRows, capturedColumns, Description.Create("table",
            ("columns", new PortableValue.Sequence([.. columnDescriptions])),
            ("rows", new PortableValue.Sequence([.. capturedCells]))));
    }

    public static Table From<TData>(IEnumerable<Column<TData>> columns,
        TData firstRow, params IEnumerable<TData> remainingRows) =>
        From(columns, remainingRows.Prepend(firstRow));

    public static Table From<TData>(IEnumerable<Column<TData>> columns, IEnumerable<TData> rows)
    {
        var selectors = columns.ToArray();
        return new Table(
            selectors.Select((column, index) => new Column(column.Header, index, column.Presentation, column.Alignment)),
            rows.Select(row => new Row(selectors.Select(column => column.Value(row)), row)));
    }

    public IReadOnlyList<Row> Rows => _capture.Rows;
    public IReadOnlyList<Column> Columns => _capture.Columns;
    public ComponentDescription ToDescription() => _capture.Description;
}

internal readonly record struct CapturedTable(
    ImmutableArray<Row> Rows,
    ImmutableArray<Column> Columns,
    ComponentDescription Description);
