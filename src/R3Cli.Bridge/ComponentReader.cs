using System.Collections.Immutable;
using System.Text.Json;
using R3Cli;
using R3Cli.Data;

namespace R3Cli.Bridge;

internal static class ComponentReader
{
    internal static IComponent Read(JsonElement input) => input.GetProperty("mode").GetString() switch
    {
        "construct" => Construct(input.GetProperty("component")),
        "description" => new ReplayedComponent(PresentationInput.Read(input.GetProperty("document"),
            input.TryGetProperty("tableColumnCategories", out var categories) ? categories : null)),
        _ => throw new ArgumentException("Unsupported input mode.")
    };

    private static IComponent Construct(JsonElement component) => Kind(component) switch
    {
        "warning" => new Warning(Body(component.GetProperty("body"))),
        "table" => ConstructTable(component),
        _ => throw new ArgumentException("Unsupported construction kind in this slice.")
    };

    private static Table ConstructTable(JsonElement component)
    {
        var columns = component.GetProperty("columns").EnumerateArray().Select(column =>
        {
            string header = GetText(column, "header");
            var alignment = column.TryGetProperty("alignment", out var align) ? ReadAlignment(align.GetString()) : Alignment.Auto;
            bool indexed = column.TryGetProperty("index", out var index);
            bool named = column.TryGetProperty("field", out var field);
            if (indexed == named)
                throw new ArgumentException("A column needs one selector.");
            return indexed ? new Column(header, index.GetInt32(), alignment: alignment)
                : new Column(header, field.GetString()!, alignment: alignment);
        }).ToArray();

        ResultSchema.Record? rowSchema = component.TryGetProperty("rowSchema", out var schema)
            ? ReadRowSchema(schema) : null;

        return new Table(columns, component.GetProperty("rows").EnumerateArray().Select(row =>
        {
            if (row.ValueKind == JsonValueKind.Array && rowSchema is null)
                return new Row(row.EnumerateArray().Select(value => ReadValue(value, null)));

            var values = row.EnumerateObject().ToDictionary(field => field.Name,
                field => ReadValue(field.Value, rowSchema?.Fields.GetValueOrDefault(field.Name)), StringComparer.Ordinal);
            if (rowSchema is not null && rowSchema.Fields.Keys.Any(field =>
                    !rowSchema.Optional.Contains(field) && !values.ContainsKey(field)))
                throw new ArgumentException("A row is missing a required schema field.");
            return Row.FromFields(values);
        }));
    }

    private static ResultSchema.Record ReadRowSchema(JsonElement schema)
    {
        if (schema.ValueKind == JsonValueKind.String)
            throw new ArgumentException("No named table schema is registered. Supply an inline row schema.");

        var properties = schema.EnumerateObject().Select(field => field.Name).ToArray();
        if (properties.Any(property => property is not ("fields" or "optional"))
            || properties.Distinct(StringComparer.Ordinal).Count() != properties.Length)
            throw new ArgumentException("Unexpected or duplicate row schema property.");

        var fields = schema.GetProperty("fields").EnumerateObject().ToImmutableDictionary(
            field => field.Name, field => ResultSchema.Read(field.Value), StringComparer.Ordinal);
        ImmutableHashSet<string>? optional = null;
        if (schema.TryGetProperty("optional", out var entries))
        {
            var names = entries.EnumerateArray().Select(entry =>
                entry.GetString() ?? throw new ArgumentException("An optional field requires a name.")).ToArray();
            optional = names.ToImmutableHashSet(StringComparer.Ordinal);
            if (optional.Count != names.Length)
                throw new ArgumentException("Duplicate optional field name.");
        }
        return new ResultSchema.Record(fields, optional);
    }

    private static object? ReadValue(JsonElement value, ResultSchema? schema) =>
        DomainValue(PortableValueCodec.Decode(value, schema));

    private static object? DomainValue(PortableValue value) => value switch
    {
        PortableValue.Null => null,
        PortableValue.Boolean item => item.Value,
        PortableValue.Text item => item.Value,
        PortableValue.Integer item => item.Value,
        PortableValue.Float64 item => item.Value,
        PortableValue.Semantic item => SemanticValueCodec.Materialize(item),
        PortableValue.Record item => item.Fields.ToImmutableDictionary(
            field => field.Key, field => DomainValue(field.Value), StringComparer.Ordinal),
        PortableValue.Sequence item => item.Items.Select(DomainValue).ToImmutableArray(),
        _ => value
    };

    private static IMessageBody Body(JsonElement component) => Kind(component) switch
    {
        "text" => new Text(GetText(component, "text")),
        "subtext" => new Subtext(GetText(component, "text")),
        _ => throw new ArgumentException("Unsupported message body in this slice.")
    };

    private static string Kind(JsonElement component) => GetText(component, "kind");

    private static Alignment ReadAlignment(string? value) => value switch
    {
        "auto" => Alignment.Auto,
        "left" => Alignment.Left,
        "right" => Alignment.Right,
        "center" => Alignment.Center,
        _ => throw new ArgumentException("Invalid column alignment.")
    };

    private static string GetText(JsonElement element, string property) =>
        element.GetProperty(property).GetString() ?? throw new ArgumentException($"A string is required at '{property}'.");

    private sealed class ReplayedComponent(ComponentDescription description) : IComponent
    {
        public ComponentDescription ToDescription() => description;
    }
}
