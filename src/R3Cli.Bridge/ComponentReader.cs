using System.Text.Json;
using R3Cli;

namespace R3Cli.Bridge;

internal static class ComponentReader
{
    internal static IComponent Read(JsonElement input) => input.GetProperty("mode").GetString() switch
    {
        "construct" => Construct(input.GetProperty("component")),
        "description" => new ReplayedComponent(PresentationInput.Read(input.GetProperty("document"))),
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

        Dictionary<string, string> types = new(StringComparer.Ordinal);
        bool hasSchema = component.TryGetProperty("rowSchema", out var schema);
        if (hasSchema)
        {
            foreach (var field in schema.GetProperty("fields").EnumerateObject())
            {
                string type = GetText(field.Value, "type");
                if (!SemanticValueCodec.IsSemantic(type) && type is not ("string" or "integer" or "float64" or "boolean" or "null"))
                    throw new ArgumentException($"Unsupported field type '{type}' in this slice.");
                types.Add(field.Name, type);
            }
        }

        return new Table(columns, component.GetProperty("rows").EnumerateArray().Select(row =>
        {
            if (row.ValueKind == JsonValueKind.Array && !hasSchema)
                return new Row(row.EnumerateArray().Select(value => ReadValue(value, null)));

            var values = row.EnumerateObject().ToDictionary(field => field.Name,
                field => ReadValue(field.Value, types.GetValueOrDefault(field.Name)), StringComparer.Ordinal);
            if (types.Keys.Any(field => !values.ContainsKey(field)))
                throw new ArgumentException("A row is missing a schema field.");
            return Row.FromFields(values);
        }));
    }

    private static object? ReadValue(JsonElement value, string? type)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("$type", out var tag))
        {
            string tagType = tag.GetString() ?? throw new ArgumentException("Expected a semantic type tag.");
            if (!SemanticValueCodec.IsSemantic(tagType)
                || value.EnumerateObject().Count() != 2 || !value.TryGetProperty("value", out var explicitValue))
                throw new ArgumentException("Invalid semantic value tag.");
            if (type is not null && type != tagType)
                throw new ArgumentException("The semantic tag does not match the field schema.");
            return SemanticValueCodec.Decode(tagType, explicitValue);
        }

        if (type is not null && SemanticValueCodec.IsSemantic(type))
            return SemanticValueCodec.Decode(type, value);

        if (type is not null)
        {
            return type switch
            {
                "string" => value.GetString() ?? throw new ArgumentException("Expected a string."),
                "integer" => value.GetInt64(),
                "float64" => Finite(value.GetDouble()),
                "boolean" => value.GetBoolean(),
                "null" when value.ValueKind == JsonValueKind.Null => null,
                _ => throw new ArgumentException($"Invalid value for '{type}'.")
            };
        }

        return value.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when value.TryGetInt64(out long integer) => integer,
            JsonValueKind.Number when value.GetRawText().IndexOfAny(['.', 'e', 'E']) >= 0 => Finite(value.GetDouble()),
            _ => throw new ArgumentException("Unsupported source value in this slice.")
        };
    }

    private static double Finite(double value) => double.IsFinite(value) ? value
        : throw new ArgumentException("A portable number must be finite.");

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
