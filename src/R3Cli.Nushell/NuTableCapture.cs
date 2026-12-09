using System.Text.Json.Nodes;
using R3Cli.Configuration;

namespace R3Cli.Nushell;

/// <summary>Captures Nushell-selected table values through the core table model.</summary>
internal static class NuTableCapture
{
    /// <summary>Produces a replayable table while preserving the original values' alignment categories.</summary>
    internal static JsonObject Describe(JsonObject authored, JsonArray cells, object[] path, JsonArray hints,
        NuPlacement? placement, int inputIndex)
    {
        if (authored["component"] is not JsonObject tableInput || tableInput["columns"] is not JsonArray declaredColumns ||
            tableInput["rows"] is not JsonArray sourceRows || sourceRows.Count != cells.Count)
            throw new ArgumentException("Expected a complete table capture.");
        var columns = declaredColumns.Select((column, index) => new Column(
            column?["header"]?.GetValue<string>() ?? throw new ArgumentException("Every column needs a header."), index,
            alignment: column["alignment"]?.GetValue<string>() switch
            {
                null or "auto" => Alignment.Auto,
                "left" => Alignment.Left,
                "center" => Alignment.Center,
                "right" => Alignment.Right,
                _ => throw new ArgumentException("Expected auto, left, center or right table alignment.")
            })).ToArray();

        var rowSchema = NuResultInput.TableRowSchema(tableInput);
        var displayedRows = cells.Select((row, index) =>
        {
            var typed = rowSchema is null ? null
                : NuResultInput.Decode(sourceRows[index], rowSchema) as IReadOnlyDictionary<string, object?>
                    ?? throw new ArgumentException("A table row schema requires named rows.");
            if (row is not JsonArray entries || entries.Count != columns.Length)
                throw new ArgumentException("A captured row must provide one value per column.");
            return new Row(entries.Select(cell =>
            {
                if (cell is not JsonObject entry || !entry.ContainsKey("value"))
                    throw new ArgumentException("A captured table cell requires a source value.");
                string? field = entry["field"]?.GetValue<string>();
                if (field is not null && typed is not null)
                    return typed.GetValueOrDefault(field);
                return entry["value"] is JsonObject record && NuResultInput.IsPresentationRecord(record)
                    ? null : NuResultInput.Decode(entry["value"]);
            }));
        });

        var table = new Table(columns, displayedRows);
        var description = table.ToDescription();
        var describedColumns = (PortableValue.Sequence)description.Fields.Fields["columns"];
        hints.Add(new JsonObject
        {
            ["path"] = NuPresentationInput.PathArray(path),
            ["columns"] = new JsonArray([.. describedColumns.Items.Cast<PortableValue.Record>()
                .Select(column => JsonValue.Create(CategoryName(TableColumnAlignment.For(column))))])
        });

        var snapshot = NuPresentationInput.Snapshot(table);
        var visualRows = (JsonArray)snapshot["rows"]!;
        for (int row = 0; row < cells.Count; row++)
        {
            var overrides = (JsonArray)cells[row]!;
            for (int column = 0; column < overrides.Count; column++)
                if (overrides[column]!["presentation"] is { } presentation)
                    visualRows[row]![column] = NuPresentationInput.Resolve(presentation, [.. path, "rows", row, column], hints, placement, inputIndex);
        }
        return snapshot;
    }

    private static string CategoryName(TableColumnCategory category) => category == TableColumnCategory.DateTime
        ? "date-time" : category.ToString().ToLowerInvariant();
}
