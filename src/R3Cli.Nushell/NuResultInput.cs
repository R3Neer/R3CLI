using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

internal static class NuResultInput
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { MaxDepth = 256 };
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 256 };

    internal static JsonObject Project(JsonNode? input, JsonElement named, JsonElement span)
    {
        try
        {
            string json = input switch
            {
                JsonObject record => record.ToJsonString(SerializerOptions),
                JsonValue scalar when scalar.TryGetValue<string>(out string? text) && text is not null => text,
                _ => throw new JsonException("Expected a Nushell record or JSON text containing a version 1 structured result.")
            };

            JsonObject? registry = ReadRegistry(named);
            var result = StructuredResult.FromJson(json, identifier => ResolveSchema(registry, identifier));
            string normalized = new StructuredResult(result.Data).ToJson();
            var data = JsonNode.Parse(normalized, documentOptions: DocumentOptions)!["data"];
            return NuValues.Write(data, span, semanticTags: true, preserveTypes: HasFlag(named, "preserve-types"));
        }
        catch (Exception error) when (error is JsonException or ArgumentException or FormatException or InvalidOperationException)
        {
            throw new BridgeRequestException("Result.Invalid", error.Message);
        }
    }

    /// <summary>Encodes native values or captured component data through the core result codec.</summary>
    internal static string Encode(string command, JsonNode? value, JsonElement named)
    {
        try
        {
            var schema = NamedValue(named, "schema") as JsonObject;
            string? schemaId = NamedValue(named, "schema-id")?.GetValue<string>();
            if (command == "r3cli to-json-table-result")
            {
                var table = value is JsonObject wrapper && wrapper["component"] is JsonObject component
                    && component["kind"]?.GetValue<string>() == "table" ? component
                    : throw new ArgumentException("Expected an R3CLI table.");
                if (schema is null && TableRowSchema(table) is { } rowSchema)
                    schema = new JsonObject { ["type"] = "sequence", ["items"] = rowSchema };
                value = table["rows"];
            }
            else if (command == "r3cli to-json-tree-result")
            {
                var tree = value as JsonObject;
                if (tree?["kind"]?.GetValue<string>() != "tree" || tree["root"] is not JsonObject root)
                    throw new ArgumentException("Expected an R3CLI tree.");
                value = CaptureTree(root);
            }

            return (Read(value, schema) with { SchemaId = schemaId }).ToJson();
        }
        catch (Exception error) when (error is JsonException or ArgumentException or FormatException or InvalidOperationException)
        {
            throw new BridgeRequestException("Result.Invalid", error.Message);
        }
    }

    /// <summary>Decodes a native Nushell value after conversion to the portable wire representation.</summary>
    internal static object? Decode(JsonNode? data, JsonObject? schema = null) =>
        ResultJson.Decode(Envelope(data, schema).ToJsonString(SerializerOptions));

    /// <summary>Gets the result schema corresponding to a table's optional named-row schema.</summary>
    internal static JsonObject? TableRowSchema(JsonObject table)
    {
        if (table["rowSchema"] is null)
            return null;
        if (table["rowSchema"] is not JsonObject row || row.ContainsKey("type"))
            throw new ArgumentException("Expected an inline table row schema with fields and optional names.");
        var schema = (JsonObject)row.DeepClone();
        schema.Add("type", "record");
        return schema;
    }

    private static StructuredResult Read(JsonNode? data, JsonObject? schema) =>
        StructuredResult.FromJson(Envelope(data, schema).ToJsonString(SerializerOptions));

    private static JsonObject Envelope(JsonNode? data, JsonObject? schema)
    {
        var document = new JsonObject { ["version"] = 1, ["data"] = Portable(data) };
        if (schema is not null)
            document["schema"] = schema.DeepClone();
        return document;
    }

    /// <summary>Identifies authored records that carry adapter state rather than portable application data.</summary>
    internal static bool IsPresentationRecord(JsonObject record) =>
        record.Any(field => field.Key is "_r3cliProjection" or "_r3cliStateId" or "_r3cliMount" or "_r3cliCells"
            or "_r3cliField" or "_r3cliTreeNode" or "_r3cliHelpOriginal" or "_r3cliHelpAnchors" or "_r3cliOutputConfiguration");

    private static JsonNode? Portable(JsonNode? value)
    {
        if (value is JsonArray list)
            return new JsonArray([.. list.Select(Portable)]);
        if (value is not JsonObject record)
            return value?.DeepClone();
        if (IsPresentationRecord(record))
            throw new ArgumentException("Presentation records cannot be exported as structured data. Export their original data or use r3cli to-json.");

        if (record.Count == 3 && record["_r3cliSemantic"]?.GetValue<bool>() == true &&
            record["$type"] is JsonValue type && record.ContainsKey("value"))
            return new JsonObject { ["$type"] = type.DeepClone(), ["value"] = Portable(record["value"]) };

        var fields = new JsonObject();
        foreach (var (name, field) in record)
            fields.Add(name, Portable(field));
        return fields.Count == 2 && fields.ContainsKey("$type") && fields.ContainsKey("value")
            ? new JsonObject { ["$type"] = "record", ["value"] = fields }
            : fields;
    }

    private static JsonObject CaptureTree(JsonObject node)
    {
        if (node["children"] is not JsonArray children || node["line"] is not JsonObject ||
            (node["data"] is not null && node["data"] is not JsonObject))
            throw new ArgumentException("Expected a tree node with a line, named data and children.");
        return new JsonObject
        {
            ["data"] = node["data"]?.DeepClone() ?? new JsonObject(),
            ["children"] = new JsonArray([.. children.Select(child => CaptureTree(child as JsonObject
                ?? throw new ArgumentException("Expected a tree node.")))])
        };
    }

    private static JsonNode? NamedValue(JsonElement named, string name)
    {
        foreach (var argument in named.EnumerateArray())
            if (argument[0].GetProperty("item").GetString() == name)
                return NuValues.Read(argument[1]);
        return null;
    }

    private static bool HasFlag(JsonElement named, string name) =>
        named.EnumerateArray().Any(argument => argument[0].GetProperty("item").GetString() == name);

    private static JsonObject? ReadRegistry(JsonElement named)
    {
        foreach (var argument in named.EnumerateArray())
        {
            if (argument[0].GetProperty("item").GetString() != "schemas")
                continue;

            return NuValues.Read(argument[1]) as JsonObject
                ?? throw new JsonException("Expected --schemas to contain a record of schema identifiers to inline schemas.");
        }

        return null;
    }

    private static ResultSchema ResolveSchema(JsonObject? registry, string identifier)
    {
        if (registry is null || !registry.TryGetPropertyValue(identifier, out var entry))
            throw new BridgeRequestException("Result.UnknownSchema", $"Unknown result schema '{identifier}'.");
        if (entry is not JsonObject record)
            throw new JsonException($"Expected an inline schema object for '{identifier}'.");

        return ResultSchema.Parse(record.ToJsonString(SerializerOptions));
    }
}
