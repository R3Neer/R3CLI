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
            return NuValues.Write(data, span, semanticTags: true);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or FormatException or InvalidOperationException)
        {
            throw new BridgeRequestException("Result.Invalid", error.Message);
        }
    }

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
