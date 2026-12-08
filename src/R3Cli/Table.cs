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
        ContentCapture.RequireSingleLine(header, nameof(header));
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
        return value =>
        {
            if (value is TValue typed)
                return presentation(typed);
            if (value is null && default(TValue) is null)
                return presentation(default!);
            throw new ArgumentException($"The selected value is not compatible with {typeof(TValue)}.");
        };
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
        if (capturedRows.IsEmpty || capturedRows.Contains(null!))
            throw new ArgumentException("A table needs at least one row and cannot contain null rows.", nameof(rows));
        if (capturedColumns.Contains(null!))
            throw new ArgumentException("A table cannot contain null columns.", nameof(columns));

        // Validate every structural selection before invoking any presentation callback.
        var selected = new object?[capturedRows.Length][];
        for (int row = 0; row < selected.Length; row++)
        {
            selected[row] = new object?[capturedColumns.Length];
            for (int column = 0; column < capturedColumns.Length; column++)
            {
                var definition = capturedColumns[column];
                selected[row][column] = AtCell(row, column, definition.Header, () => definition.Select(capturedRows[row]));
            }
        }

        var columnDescriptions = ImmutableArray.CreateBuilder<PortableValue>(capturedColumns.Length);
        for (int column = 0; column < capturedColumns.Length; column++)
        {
            var definition = capturedColumns[column];
            var description = new PortableValue.Record(new Dictionary<string, PortableValue>
            {
                ["header"] = new PortableValue.Text(definition.Header),
                ["alignment"] = new PortableValue.Text(definition.Alignment.ToString().ToLowerInvariant())
            }.ToImmutableDictionary(StringComparer.Ordinal));
            if (definition.Alignment == Alignment.Auto)
                TableColumnAlignment.Register(description, TableColumnAlignment.Classify(selected.Select(row => row[column])));
            columnDescriptions.Add(description);
        }

        var cellDescriptions = ImmutableArray.CreateBuilder<PortableValue>(selected.Length);
        for (int row = 0; row < selected.Length; row++)
        {
            var cells = ImmutableArray.CreateBuilder<PortableValue>(capturedColumns.Length);
            for (int column = 0; column < capturedColumns.Length; column++)
            {
                var definition = capturedColumns[column];
                cells.Add(AtCell(row, column, definition.Header, () =>
                    Description.AsRecord(Present(definition, selected[row][column]).ToDescription())));
            }
            cellDescriptions.Add(new PortableValue.Sequence(cells.MoveToImmutable()));
        }

        _capture = new(capturedRows, capturedColumns, Description.Create("table",
            ("columns", new PortableValue.Sequence(columnDescriptions.MoveToImmutable())),
            ("rows", new PortableValue.Sequence(cellDescriptions.MoveToImmutable()))));
    }

    public static Table From<TData>(IEnumerable<Column<TData>> columns,
        TData firstRow, params IEnumerable<TData> remainingRows) =>
        From(columns, remainingRows.Prepend(firstRow));

    public static Table From<TData>(IEnumerable<Column<TData>> columns, IEnumerable<TData> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        var selectors = columns.ToArray();
        if (selectors.Contains(null!))
            throw new ArgumentException("A table cannot contain null columns.", nameof(columns));

        var displayColumns = selectors.Select((column, index) =>
            new Column(column.Header, index, column.Presentation, column.Alignment)).ToArray();
        var values = rows.Select((row, rowIndex) => new Row(selectors.Select((column, columnIndex) =>
            AtCell(rowIndex, columnIndex, column.Header, () => column.Value(row))), row));
        return new Table(displayColumns, values);
    }

    public IReadOnlyList<Row> Rows => _capture.Rows;
    public IReadOnlyList<Column> Columns => _capture.Columns;
    public ComponentDescription ToDescription() => _capture.Description;

    private static IInlineContent Present(Column column, object? value)
    {
        if (column.Presentation is not { } presentation)
        {
            return value switch
            {
                IInlineContent content => content,
                ISemanticValue semantic => semantic.Presentation
                    ?? throw new ArgumentException("A semantic value must provide an inline presentation."),
                null => new Subtext(null),
                _ => new Text(value)
            };
        }

        return presentation(value).Value switch
        {
            IInlineContent content => content,
            string text => new Text(text),
            _ => throw new ArgumentException("Expected inline content or a string.")
        };
    }

    private static TResult AtCell<TResult>(int row, int column, string header, Func<TResult> capture)
    {
        try
        {
            return capture();
        }
        catch (Exception exception)
        {
            throw new ArgumentException(
                $"Cannot capture row {row + 1}, column {column + 1} ('{header}'): {exception.Message}", exception);
        }
    }
}

internal readonly record struct CapturedTable(
    ImmutableArray<Row> Rows,
    ImmutableArray<Column> Columns,
    ComponentDescription Description);
