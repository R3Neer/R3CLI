using System.Collections.Immutable;
using R3Cli.Configuration;

namespace R3Cli;

/// <summary>An ordered set of table cells, with optional field names and an original source object.</summary>
public sealed class Row
{
    private readonly ImmutableArray<object?> _values;
    private readonly ImmutableArray<string> _fieldNames;
    private readonly ImmutableDictionary<string, object?>? _fields;

    /// <summary>Captures a positional row from cell values in column order.</summary>
    /// <param name="values">The cell values in positional order.</param>
    public Row(params IEnumerable<object?> values) : this(values, null) { }

    /// <summary>Captures positional cell values and retains the original source object when supplied.</summary>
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

    /// <summary>Captures a named row from the supplied field map.</summary>
    /// <param name="fields">The named field values to capture.</param>
    public static Row FromFields(IReadOnlyDictionary<string, object?> fields) =>
        new(fields ?? throw new ArgumentNullException(nameof(fields)));

    /// <summary>Gets the number of captured values, including values hidden by column selection.</summary>
    public int Count => _values.Length;

    /// <summary>Gets the captured cell values in row order.</summary>
    public IReadOnlyList<object?> Values => _values;

    /// <summary>Gets the captured field names, or null for a positional row.</summary>
    public IReadOnlyList<string>? FieldNames => _fields is null ? null : _fieldNames;

    /// <summary>Gets the original object when created by typed table projection.</summary>
    public object? Source { get; }

    /// <summary>Gets the cell at the given zero-based position.</summary>
    /// <param name="index">The zero-based index of the cell.</param>
    public object? this[int index] => _values[index];

    /// <summary>Gets the value of a named field. This operation requires a named row.</summary>
    /// <param name="field">The case-sensitive field name.</param>
    public object? this[string field] => _fields is null
        ? throw new KeyNotFoundException($"The row has no field '{field}'.")
        : _fields[field];

    /// <summary>Tries to find a cell by name. Positional rows return false.</summary>
    /// <param name="field">The case-sensitive field name.</param>
    /// <param name="value">The field value on success. A found value can itself be null.</param>
    /// <returns>True when the named field exists.</returns>
    public bool TryGetValue(string field, out object? value)
    {
        value = null;
        return _fields?.TryGetValue(field, out value) ?? false;
    }
}

/// <summary>Describes a table header, a position or field name, and optional cell presentation.</summary>
public sealed class Column
{
    /// <summary>Creates a column that selects one value from each row.</summary>
    /// <param name="header">The heading shown above the column.</param>
    /// <param name="index">The zero-based index of the cell.</param>
    /// <param name="presentation">An optional formatter for the raw cell value.</param>
    /// <param name="alignment">The alignment to apply in display cells.</param>
    public Column(string header, int index, Func<object?, InlineInput>? presentation = null,
        Alignment alignment = Alignment.Auto) : this(header, presentation, alignment)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        Index = index;
    }

    /// <summary>Creates a column that selects one value from each row.</summary>
    /// <param name="header">The heading shown above the column.</param>
    /// <param name="field">The case-sensitive field name.</param>
    /// <param name="presentation">An optional formatter for the raw cell value.</param>
    /// <param name="alignment">The alignment to apply in display cells.</param>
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

    /// <summary>Creates a column with a formatter that receives values of a declared type.</summary>
    /// <typeparam name="TValue">The type the cell formatter accepts.</typeparam>
    /// <param name="header">The heading shown above the column.</param>
    /// <param name="index">The zero-based index of the cell.</param>
    /// <param name="presentation">An optional formatter that receives a cell of the declared value type.</param>
    /// <param name="alignment">The alignment to apply in display cells.</param>
    public static Column For<TValue>(string header, int index,
        Func<TValue, InlineInput> presentation, Alignment alignment = Alignment.Auto) =>
        new(header, index, Typed(presentation), alignment);

    /// <summary>Creates a column with a formatter that receives values of a declared type.</summary>
    /// <typeparam name="TValue">The type the cell formatter accepts.</typeparam>
    /// <param name="header">The heading shown above the column.</param>
    /// <param name="field">The case-sensitive field name.</param>
    /// <param name="presentation">An optional formatter that receives a cell of the declared value type.</param>
    /// <param name="alignment">The alignment to apply in display cells.</param>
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

    /// <summary>Gets the heading displayed above the column.</summary>
    public string Header { get; }

    /// <summary>Gets the source position for a positional column.</summary>
    public int? Index { get; }

    /// <summary>Gets the source field name for a named column.</summary>
    public string? Field { get; }

    /// <summary>Gets the optional formatter for values selected by the column.</summary>
    public Func<object?, InlineInput>? Presentation { get; }

    /// <summary>Gets the cell alignment, which can inherit the configured default.</summary>
    public Alignment Alignment { get; }

    /// <summary>Reads the original cell selected by this column from the captured row.</summary>
    internal object? Select(Row row) => Index is int index ? row[index] : row[Field!];
}

/// <summary>Selects a value from a source object for a column in a typed table.</summary>
/// <typeparam name="TData">The type of the original source object.</typeparam>
/// <param name="header">The heading shown above the column.</param>
/// <param name="value">The selector that extracts a raw value from each source object.</param>
/// <param name="presentation">An optional formatter to use after selecting the raw value.</param>
/// <param name="alignment">The alignment to apply in display cells.</param>
public sealed class Column<TData>(string header, Func<TData, object?> value,
    Func<object?, InlineInput>? presentation = null, Alignment alignment = Alignment.Auto)
{
    /// <summary>Gets the heading displayed above the column.</summary>
    public string Header { get; } = header;

    /// <summary>Gets the selector used to extract the raw value from a source object.</summary>
    public Func<TData, object?> Value { get; } = value ?? throw new ArgumentNullException(nameof(value));

    /// <summary>Gets the optional formatter for values returned by the selector.</summary>
    public Func<object?, InlineInput>? Presentation { get; } = presentation;

    /// <summary>Gets the cell alignment, which can inherit the configured default.</summary>
    public Alignment Alignment { get; } = alignment;
}

/// <summary>Presents captured rows through an ordered list of columns while retaining original cell values.</summary>
/// <remarks>The original values remain available to structured consumers. Column formatters affect display only.</remarks>
public sealed class Table : IComponent
{
    private readonly CapturedTable _capture;

    /// <summary>Creates a table with at least one column and one row.</summary>
    /// <param name="columns">The column definitions in display order.</param>
    /// <param name="firstRow">The first source row.</param>
    /// <param name="remainingRows">Any remaining source rows in display order.</param>
    /// <exception cref="ArgumentException">The columns or rows are empty, or a required column value is missing.</exception>
    public Table(IEnumerable<Column> columns, Row firstRow, params IEnumerable<Row> remainingRows)
        : this(columns, remainingRows.Prepend(firstRow)) { }

    /// <summary>Creates a table with at least one column and one row.</summary>
    /// <param name="columns">The headings for consecutive cell positions, in display order.</param>
    /// <param name="firstRow">The first source row.</param>
    /// <param name="remainingRows">Any remaining source rows in display order.</param>
    /// <exception cref="ArgumentException">The columns or rows are empty, or a required column value is missing.</exception>
    public Table(IEnumerable<string> columns, Row firstRow, params IEnumerable<Row> remainingRows)
        : this(columns, remainingRows.Prepend(firstRow)) { }

    /// <summary>Creates a table with at least one column and one row.</summary>
    /// <param name="columns">The headings for consecutive cell positions, in display order.</param>
    /// <param name="rows">The source rows in display order. At least one row is required.</param>
    /// <exception cref="ArgumentException">The columns or rows are empty, or a required column value is missing.</exception>
    public Table(IEnumerable<string> columns, IEnumerable<Row> rows)
        : this(columns.Select((header, index) => new Column(header, index)), rows) { }

    /// <summary>Creates a table with at least one column and one row.</summary>
    /// <param name="columns">The column definitions in display order.</param>
    /// <param name="rows">The source rows in display order. At least one row is required.</param>
    /// <exception cref="ArgumentException">The columns or rows are empty, or a required column value is missing.</exception>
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

    /// <summary>Builds a table by applying typed column selectors to the source objects.</summary>
    /// <remarks>Column selectors run while constructing the table, before rendering.</remarks>
    /// <typeparam name="TData">The type of the original source object.</typeparam>
    /// <param name="columns">The column definitions in display order.</param>
    /// <param name="firstRow">The first source row.</param>
    /// <param name="remainingRows">Any remaining source rows in display order.</param>
    /// <returns>A table that retains the original objects and their captured cell values.</returns>
    /// <exception cref="ArgumentException">The columns or rows are empty or the supplied data is invalid.</exception>
    public static Table From<TData>(IEnumerable<Column<TData>> columns,
        TData firstRow, params IEnumerable<TData> remainingRows) =>
        From(columns, remainingRows.Prepend(firstRow));

    /// <summary>Builds a table by applying typed column selectors to the source objects.</summary>
    /// <remarks>Column selectors run while constructing the table, before rendering.</remarks>
    /// <typeparam name="TData">The type of the original source object.</typeparam>
    /// <param name="columns">The column definitions in display order.</param>
    /// <param name="rows">The source rows in display order. At least one row is required.</param>
    /// <returns>A table that retains the original objects and their captured cell values.</returns>
    /// <exception cref="ArgumentException">The columns or rows are empty or the supplied data is invalid.</exception>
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

    /// <summary>Gets the captured rows, including values outside the displayed columns.</summary>
    public IReadOnlyList<Row> Rows => _capture.Rows;

    /// <summary>Gets the ordered column definitions used for rendering.</summary>
    public IReadOnlyList<Column> Columns => _capture.Columns;

    /// <inheritdoc />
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

/// <summary>Keeps a table's presentation snapshot and the associated source rows and column definitions.</summary>
/// <param name="Rows">The ordered source rows, including fields omitted from display.</param>
/// <param name="Columns">The column definitions used when selecting and presenting cells.</param>
/// <param name="Description">The finished visual description of the table.</param>
internal readonly record struct CapturedTable(
    ImmutableArray<Row> Rows,
    ImmutableArray<Column> Columns,
    ComponentDescription Description);
