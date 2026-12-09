using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

internal static class NuValues
{
    internal static JsonNode? Read(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new JsonException("Expected a Nushell value object.");

        var properties = value.EnumerateObject();
        if (!properties.MoveNext())
            throw new JsonException("Expected a Nushell value tag.");
        var tag = properties.Current;
        if (properties.MoveNext() || tag.Value.ValueKind != JsonValueKind.Object)
            throw new JsonException("Expected one Nushell value tag with an object payload.");

        return tag.Name switch
        {
            "Nothing" => null,
            "Bool" => JsonValue.Create(Property(tag.Value, "val").GetBoolean()),
            "Int" => JsonValue.Create(Property(tag.Value, "val").GetInt64()),
            "Float" => ReadFloat(Property(tag.Value, "val")),
            "String" => JsonValue.Create(ReadString(Property(tag.Value, "val"))),
            "List" => ReadList(Property(tag.Value, "vals")),
            "Record" => ReadRecord(Property(tag.Value, "val")),
            "Filesize" => ReadFilesize(Property(tag.Value, "val")),
            "Duration" => PortableTag("duration", JsonValue.Create(Property(tag.Value, "val").GetInt64())),
            "Date" => ReadDate(Property(tag.Value, "val")),
            "Binary" => ReadBinary(Property(tag.Value, "val")),
            _ => throw new JsonException($"Nushell value type '{tag.Name}' is unsupported in R3CLI.")
        };
    }

    internal static JsonObject Write(JsonNode? value, JsonElement span, bool semanticTags = false, bool preserveTypes = false)
    {
        if (span.ValueKind != JsonValueKind.Object
            || !span.TryGetProperty("start", out var start) || start.ValueKind != JsonValueKind.Number
            || !start.TryGetUInt64(out ulong first)
            || !span.TryGetProperty("end", out var end) || end.ValueKind != JsonValueKind.Number
            || !end.TryGetUInt64(out ulong last) || last < first)
            throw new JsonException("Expected a valid Nushell span.");

        return new Writer(new JsonObject { ["start"] = first, ["end"] = last }, semanticTags, preserveTypes).Write(value);
    }

    private static JsonElement Property(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property)
            ? property
            : throw new JsonException($"Nushell value requires '{name}'.");

    private static string ReadString(JsonElement value) =>
        value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new JsonException("Expected a Nushell string.");

    private static JsonNode ReadFloat(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number))
            throw new JsonException("Expected a finite Nushell float.");

        // Preserve the float kind when crossing into the bridge's untyped portable JSON.
        string token = number.ToString("R", CultureInfo.InvariantCulture);
        return JsonNode.Parse(IsIntegerToken(token) ? token + ".0" : token)!;
    }

    private static bool IsIntegerToken(string token) => !token.Contains('.') && !token.Contains('e') && !token.Contains('E');

    private static JsonArray ReadList(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Array)
            throw new JsonException("Expected a Nushell list.");

        var result = new JsonArray();
        foreach (var item in input.EnumerateArray())
            result.Add(Read(item));
        return result;
    }

    private static JsonObject ReadRecord(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object)
            throw new JsonException("Expected a Nushell record.");

        var result = new JsonObject();
        foreach (var item in input.EnumerateObject())
        {
            if (result.ContainsKey(item.Name))
                throw new JsonException($"Duplicate Nushell record field '{item.Name}'.");
            // Keep the engine's closure opaque until it is sent back in EvalClosure.
            result.Add(item.Name, item.Name == "_r3cliProjection" && item.Value.TryGetProperty("Closure", out var closure)
                ? JsonNode.Parse(closure.GetRawText())
                : Read(item.Value));
        }
        return result;
    }

    private static JsonNode ReadFilesize(JsonElement input)
    {
        long bytes = input.GetInt64();
        JsonValue number = JsonValue.Create(bytes);
        return bytes >= 0 ? PortableTag("bytesize", number) : number;
    }

    private static JsonNode ReadDate(JsonElement input)
    {
        string timestamp = ReadString(input);
        JsonValue text = JsonValue.Create(timestamp);
        // Nushell permits finer time precision and larger offset ranges than DateTimeOffset.
        int fraction = timestamp.IndexOf('.');
        if (fraction >= 0 && timestamp.Length > fraction + 8 && char.IsAsciiDigit(timestamp[fraction + 8]))
            return text;
        return input.TryGetDateTimeOffset(out _) ? PortableTag("timestamp", text) : text;
    }

    private static JsonObject ReadBinary(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Array)
            throw new JsonException("Expected Nushell binary bytes.");

        byte[] bytes = new byte[input.GetArrayLength()];
        int index = 0;
        foreach (var item in input.EnumerateArray())
            bytes[index++] = item.GetByte();
        return PortableTag("binary", JsonValue.Create(Convert.ToBase64String(bytes)));
    }

    private static JsonObject PortableTag(string type, JsonNode? value) =>
        new() { ["$type"] = type, ["value"] = value, ["_r3cliSemantic"] = true };

    private sealed class Writer(JsonObject span, bool semanticTags, bool preserveTypes)
    {
        internal JsonObject Write(JsonNode? node) => node switch
        {
            null => Tagged("Nothing"),
            JsonArray list => Tagged("List", new JsonArray([.. list.Select(item => (JsonNode?)Write(item))]), "vals"),
            JsonObject record when semanticTags && record.Count == 2 && record.ContainsKey("value")
                && record["$type"] is JsonValue type && type.TryGetValue<string>(out string? name) =>
                preserveTypes && name != "record" ? WriteRecord(PortableTag(name, record["value"]?.DeepClone()))
                    : WriteSemantic(name, record["value"]),
            JsonObject record => WriteRecord(record),
            JsonValue value => value.GetValueKind() switch
            {
                JsonValueKind.True or JsonValueKind.False => Tagged("Bool", value.DeepClone()),
                JsonValueKind.Number => WriteNumber(value),
                JsonValueKind.String => Tagged("String", value.DeepClone()),
                _ => throw new JsonException("Unsupported JSON scalar for Nushell.")
            },
            _ => throw new JsonException("Unsupported JSON value for Nushell.")
        };

        private JsonObject WriteRecord(JsonObject record)
        {
            var fields = new JsonObject();
            foreach (var (key, value) in record)
                fields.Add(key, Write(value));
            return Tagged("Record", fields);
        }

        private JsonObject WriteNumber(JsonValue value)
        {
            // A JsonValue created from a CLR float already carries its type. Parsed JSON
            // values carry only the token, which is also the portable scalar convention.
            if (!value.TryGetValue<JsonElement>(out _) &&
                (value.TryGetValue<double>(out _) || value.TryGetValue<float>(out _)
                    || value.TryGetValue<decimal>(out _)))
                return Tagged("Float", ReadFloat(JsonSerializer.SerializeToElement(value)));

            string token = value.ToJsonString();
            if (IsIntegerToken(token))
            {
                if (!long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer))
                    throw new JsonException("The JSON integer exceeds Nushell's signed 64-bit range.");
                return Tagged("Int", JsonValue.Create(integer));
            }
            return Tagged("Float", ReadFloat(JsonSerializer.SerializeToElement(value)));
        }

        private JsonObject WriteSemantic(string type, JsonNode? payload) => type switch
        {
            "record" when payload is JsonObject record => WriteRecord(record),
            "bytesize" => Tagged("Filesize", NativeInteger(type, payload)),
            "duration" => Tagged("Duration", NativeInteger(type, payload)),
            "timestamp" => Tagged("Date", JsonValue.Create(NativeString(type, payload))),
            "binary" => Tagged("Binary", WriteBinary(NativeString(type, payload))),
            "calendar-date" or "time-of-day" or "semver" or "percentage" or "transfer-rate" =>
                Tagged("String", JsonValue.Create(NativeString(type, payload))),
            _ => throw new JsonException($"Unsupported portable Nushell value tag '{type}'.")
        };

        private static JsonValue NativeInteger(string type, JsonNode? value)
        {
            if (value is JsonValue scalar && scalar.GetValueKind() == JsonValueKind.Number
                && long.TryParse(scalar.ToJsonString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long raw)
                && (type != "bytesize" || raw >= 0))
                return JsonValue.Create(raw);

            throw new JsonException($"Expected an exact integer for portable '{type}'.");
        }

        private static string NativeString(string type, JsonNode? value) =>
            value is JsonValue scalar && scalar.TryGetValue<string>(out string? text) && text is not null
                ? text
                : throw new JsonException($"Expected a string for portable '{type}'.");

        private static JsonArray WriteBinary(string value)
        {
            var bytes = new JsonArray();
            foreach (byte item in Convert.FromBase64String(value))
                bytes.Add(JsonValue.Create(item));
            return bytes;
        }

        private JsonObject Tagged(string type, JsonNode? value = null, string key = "val")
        {
            var fields = new JsonObject { ["span"] = span.DeepClone() };
            if (value is not null)
                fields.Add(key, value);
            return new JsonObject { [type] = fields };
        }
    }
}
