using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace R3Cli.Data;

/// <summary>Reads and writes portable JSON values with optional schema validation.</summary>
internal static class PortableValueCodec
{
    /// <summary>Reads a portable JSON value and validates it against the supplied schema, when present.</summary>
    internal static PortableValue Decode(JsonElement value, ResultSchema? schema = null)
    {
        try
        {
            return DecodeValue(value, schema);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or FormatException or OverflowException)
        {
            throw new JsonException("Invalid portable value.", error);
        }
    }

    /// <summary>Writes a portable value as JSON, emitting explicit semantic tags where the schema cannot carry type information.</summary>
    internal static void Encode(Utf8JsonWriter writer, PortableValue value, ResultSchema? schema = null) =>
        EncodeValue(writer, value, schema, tagSemantics: false);

    private static PortableValue DecodeValue(JsonElement value, ResultSchema? schema)
    {
        switch (schema)
        {
            case ResultSchema.Nullable nullable:
                return value.ValueKind == JsonValueKind.Null ? new PortableValue.Null() : DecodeValue(value, nullable.Value);
            case ResultSchema.Union union:
                return DecodeUnion(value, union);
        }

        if (TryReadTag(value, out var tag, out var payload))
            return DecodeTag(tag, payload, schema);

        return schema switch
        {
            null => DecodeUntyped(value),
            ResultSchema.Scalar scalar => DecodeScalar(value, scalar.Type),
            ResultSchema.Sequence sequence => DecodeSequence(value, sequence.Items),
            ResultSchema.Tuple tuple => DecodeTuple(value, tuple),
            ResultSchema.Record record => DecodeRecord(value, record),
            ResultSchema.Variant variant => DecodeVariant(value, variant),
            _ => throw ReadError("Unsupported portable schema.")
        };
    }

    private static PortableValue DecodeUntyped(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => new PortableValue.Null(),
        JsonValueKind.True or JsonValueKind.False => new PortableValue.Boolean(value.GetBoolean()),
        JsonValueKind.String => new PortableValue.Text(ReadText(value)),
        JsonValueKind.Number => IsIntegerToken(value) ? ReadInteger(value) : ReadFloat(value),
        JsonValueKind.Array => DecodeSequence(value, null),
        JsonValueKind.Object => DecodeRecord(value, null),
        _ => throw ReadError("Unsupported JSON value.")
    };

    private static PortableValue DecodeScalar(JsonElement value, string type)
    {
        if (SemanticValueCodec.IsSemantic(type))
            return ReadSemantic(type, value);

        return type switch
        {
            "null" when value.ValueKind == JsonValueKind.Null => new PortableValue.Null(),
            "boolean" when value.ValueKind is JsonValueKind.True or JsonValueKind.False => new PortableValue.Boolean(value.GetBoolean()),
            "string" => new PortableValue.Text(ReadText(value)),
            "integer" => ReadInteger(value),
            "float64" => ReadFloat(value),
            _ => throw ReadError($"Expected a value of type '{type}'.")
        };
    }

    private static bool TryReadTag(JsonElement value, out JsonElement tag, out JsonElement payload)
    {
        tag = default;
        payload = default;
        if (value.ValueKind != JsonValueKind.Object)
            return false;

        var properties = value.EnumerateObject();
        return properties.MoveNext() && properties.MoveNext() && !properties.MoveNext()
            && value.TryGetProperty("$type", out tag) && value.TryGetProperty("value", out payload);
    }

    private static PortableValue DecodeTag(JsonElement tag, JsonElement payload, ResultSchema? schema)
    {
        string type = ReadText(tag);
        if (type == "record")
        {
            if (schema is not (null or ResultSchema.Record))
                throw ReadError("The record tag does not match the applicable schema.");
            return DecodeRecord(payload, schema as ResultSchema.Record);
        }

        if (!SemanticValueCodec.IsSemantic(type))
            throw ReadError($"Unknown portable tag '{type}'.");
        if (schema is not null && (schema is not ResultSchema.Scalar scalar || scalar.Type != type))
            throw ReadError($"The tag '{type}' does not match the applicable schema.");

        return ReadSemantic(type, payload);
    }

    private static PortableValue.Semantic ReadSemantic(string type, JsonElement value)
    {
        try
        {
            return SemanticValueCodec.Encode(SemanticValueCodec.Decode(type, value));
        }
        catch (ArgumentException error)
        {
            throw new JsonException($"Invalid '{type}' value.", error);
        }
    }

    private static PortableValue.Sequence DecodeSequence(JsonElement value, ResultSchema? items)
    {
        RequireKind(value, JsonValueKind.Array);
        return new([.. value.EnumerateArray().Select(item => DecodeValue(item, items))]);
    }

    private static PortableValue.Sequence DecodeTuple(JsonElement value, ResultSchema.Tuple tuple)
    {
        RequireKind(value, JsonValueKind.Array);
        if (value.GetArrayLength() != tuple.Items.Length)
            throw ReadError("The tuple does not have the declared number of items.");

        var items = ImmutableArray.CreateBuilder<PortableValue>(tuple.Items.Length);
        int index = 0;
        foreach (var item in value.EnumerateArray())
            items.Add(DecodeValue(item, tuple.Items[index++]));
        return new(items.MoveToImmutable());
    }

    private static PortableValue.Record DecodeRecord(JsonElement value, ResultSchema.Record? schema, bool skipKind = false)
    {
        RequireKind(value, JsonValueKind.Object);
        var fields = ImmutableDictionary.CreateBuilder<string, PortableValue>(StringComparer.Ordinal);
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            string key = property.Name;
            TextValidation.RequireUnicode(key);
            if (!names.Add(key))
                throw ReadError($"Duplicate record field '{key}'.");
            if (skipKind && key == "kind")
                continue;

            fields.Add(key, DecodeValue(property.Value, schema?.Fields.GetValueOrDefault(key)));
        }

        if (MissingField(fields, schema) is { } missing)
            throw ReadError($"Missing required record field '{missing}'.");
        return new(fields.ToImmutable());
    }

    private static PortableValue.Variant DecodeVariant(JsonElement value, ResultSchema.Variant variant)
    {
        RequireKind(value, JsonValueKind.Object);
        if (!value.TryGetProperty("kind", out var discriminator))
            throw ReadError("A variant requires a 'kind' field.");

        string kind = ReadText(discriminator);
        if (!variant.Cases.TryGetValue(kind, out var selected) || selected.Fields.ContainsKey("kind"))
            throw ReadError($"Unknown or invalid variant case '{kind}'.");
        return new(kind, DecodeRecord(value, selected, skipKind: true));
    }

    private static PortableValue DecodeUnion(JsonElement value, ResultSchema.Union union)
    {
        PortableValue? selected = null;
        foreach (var option in union.Options)
        {
            PortableValue alternative;
            try
            {
                alternative = DecodeValue(value, option);
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException)
            {
                continue;
            }

            if (selected is not null)
                throw ReadError("The value matches more than one union alternative.");
            selected = alternative;
        }

        return selected ?? throw ReadError("The value does not match any union alternative.");
    }

    private static void EncodeValue(Utf8JsonWriter writer, PortableValue value, ResultSchema? schema, bool tagSemantics)
    {
        ArgumentNullException.ThrowIfNull(value);
        switch (schema)
        {
            case ResultSchema.Nullable nullable:
                EncodeValue(writer, value, value is PortableValue.Null ? null : nullable.Value, tagSemantics);
                return;
            case ResultSchema.Union union:
                EncodeUnion(writer, value, union, tagSemantics);
                return;
            case ResultSchema.Scalar scalar:
                EncodeScalar(writer, value, scalar.Type, tagSemantics);
                return;
            case ResultSchema.Sequence sequence when value is PortableValue.Sequence items:
                EncodeSequence(writer, items, sequence.Items, tagSemantics);
                return;
            case ResultSchema.Tuple tuple when value is PortableValue.Sequence positional:
                EncodeTuple(writer, positional, tuple, tagSemantics);
                return;
            case ResultSchema.Record record when value is PortableValue.Record fields:
                EncodeRecord(writer, fields, record, tagSemantics);
                return;
            case ResultSchema.Variant variant when value is PortableValue.Variant selected:
                EncodeVariant(writer, selected, variant, tagSemantics);
                return;
            case ResultSchema.Variant variant when value is PortableValue.Record record:
                if (!record.Fields.TryGetValue("kind", out var discriminator) || discriminator is not PortableValue.Text kind)
                    throw WriteError("A variant requires a string 'kind' field.");
                EncodeVariant(writer, new(kind.Value, new(record.Fields.Remove("kind"))), variant, tagSemantics);
                return;
            case null:
                EncodeUntyped(writer, value, tagSemantics);
                return;
            default:
                throw WriteError("Value does not match the applicable schema.");
        }
    }

    private static void EncodeUntyped(Utf8JsonWriter writer, PortableValue value, bool tagSemantics)
    {
        switch (value)
        {
            case PortableValue.Semantic semantic:
                EncodeSemantic(writer, semantic, tagged: true);
                break;
            case PortableValue.Sequence sequence:
                EncodeSequence(writer, sequence, null, tagSemantics);
                break;
            case PortableValue.Record record:
                EncodeRecord(writer, record, null, tagSemantics);
                break;
            case PortableValue.Variant variant:
                EncodeVariant(writer, variant, null, tagSemantics);
                break;
            default:
                EncodePrimitive(writer, value);
                break;
        }
    }

    private static void EncodeScalar(Utf8JsonWriter writer, PortableValue value, string type, bool tagSemantics)
    {
        if (value is PortableValue.Semantic semantic && type == semantic.Type)
        {
            EncodeSemantic(writer, semantic, tagSemantics);
            return;
        }

        bool matches = (type, value) switch
        {
            ("null", PortableValue.Null) or ("boolean", PortableValue.Boolean) or ("integer", PortableValue.Integer)
                or ("float64", PortableValue.Float64) or ("string", PortableValue.Text) => true,
            _ => false
        };
        if (!matches)
            throw WriteError($"Expected a value of type '{type}'.");

        EncodePrimitive(writer, value);
    }

    private static void EncodePrimitive(Utf8JsonWriter writer, PortableValue value)
    {
        switch (value)
        {
            case PortableValue.Null: writer.WriteNullValue(); return;
            case PortableValue.Boolean item: writer.WriteBooleanValue(item.Value); return;
            case PortableValue.Integer item: writer.WriteNumberValue(item.Value); return;
            case PortableValue.Float64 item when double.IsFinite(item.Value):
                string number = item.Value.ToString("R", CultureInfo.InvariantCulture);
                // Keep integral-valued floats distinguishable from integer tokens without a schema.
                writer.WriteRawValue(number.AsSpan().IndexOfAny('.', 'e', 'E') < 0 ? number + ".0" : number);
                return;
            case PortableValue.Text item:
                RequireUnicode(item.Value);
                writer.WriteStringValue(item.Value);
                return;
            default: throw WriteError("Expected a portable primitive or a finite float.");
        }
    }

    private static void EncodeSemantic(Utf8JsonWriter writer, PortableValue.Semantic semantic, bool tagged)
    {
        if (semantic.Value is not (PortableValue.Integer or PortableValue.Text))
            throw WriteError("A semantic value requires its exact primitive representation.");
        using var encoded = JsonDocument.Parse(Description.Json(primitive => EncodePrimitive(primitive, semantic.Value)));
        var canonical = SemanticValueCodec.Encode(SemanticValueCodec.Decode(semantic.Type, encoded.RootElement));

        if (tagged)
        {
            writer.WriteStartObject();
            writer.WriteString("$type", canonical.Type);
            writer.WritePropertyName("value");
        }
        EncodePrimitive(writer, canonical.Value);
        if (tagged)
            writer.WriteEndObject();
    }

    private static void EncodeSequence(Utf8JsonWriter writer, PortableValue.Sequence sequence, ResultSchema? items,
        bool tagSemantics)
    {
        if (sequence.Items.IsDefault)
            throw WriteError("A sequence must contain an initialized item list.");

        writer.WriteStartArray();
        foreach (var item in sequence.Items)
            EncodeValue(writer, item, items, tagSemantics);
        writer.WriteEndArray();
    }

    private static void EncodeTuple(Utf8JsonWriter writer, PortableValue.Sequence sequence, ResultSchema.Tuple tuple,
        bool tagSemantics)
    {
        if (sequence.Items.IsDefault || sequence.Items.Length != tuple.Items.Length)
            throw WriteError("The tuple does not have the declared number of items.");

        writer.WriteStartArray();
        for (int index = 0; index < sequence.Items.Length; index++)
            EncodeValue(writer, sequence.Items[index], tuple.Items[index], tagSemantics);
        writer.WriteEndArray();
    }

    private static void EncodeRecord(Utf8JsonWriter writer, PortableValue.Record record, ResultSchema.Record? schema,
        bool tagSemantics)
    {
        var fields = record.Fields?.WithComparers(StringComparer.Ordinal) ?? throw WriteError("A record requires a field mapping.");
        bool escape = fields.Count == 2 && fields.ContainsKey("$type") && fields.ContainsKey("value");
        if (escape)
        {
            writer.WriteStartObject();
            writer.WriteString("$type", "record");
            writer.WritePropertyName("value");
        }

        writer.WriteStartObject();
        EncodeFields(writer, fields, schema, tagSemantics);
        writer.WriteEndObject();
        if (escape)
            writer.WriteEndObject();
    }

    private static void EncodeVariant(Utf8JsonWriter writer, PortableValue.Variant variant, ResultSchema.Variant? schema,
        bool tagSemantics)
    {
        var fields = variant.Fields?.Fields?.WithComparers(StringComparer.Ordinal) ?? throw WriteError("A variant requires a field mapping.");
        if (fields.ContainsKey("kind"))
            throw WriteError("A variant's fields cannot contain the reserved key 'kind'.");

        string kind = RequireUnicode(variant.Kind);
        ResultSchema.Record? selected = null;
        if (schema is not null && (!schema.Cases.TryGetValue(kind, out selected) || selected.Fields.ContainsKey("kind")))
            throw WriteError($"Unknown or invalid variant case '{kind}'.");

        writer.WriteStartObject();
        writer.WriteString("kind", kind);
        EncodeFields(writer, fields, selected, tagSemantics);
        writer.WriteEndObject();
    }

    private static void EncodeFields(Utf8JsonWriter writer, ImmutableDictionary<string, PortableValue> fields,
        ResultSchema.Record? schema, bool tagSemantics)
    {
        if (MissingField(fields, schema) is { } missing)
            throw WriteError($"Missing required record field '{missing}'.");

        foreach (var (key, value) in fields.OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            writer.WritePropertyName(RequireUnicode(key));
            EncodeValue(writer, value, schema?.Fields.GetValueOrDefault(key), tagSemantics);
        }
    }

    private static void EncodeUnion(Utf8JsonWriter writer, PortableValue value, ResultSchema.Union union, bool tagSemantics)
    {
        ResultSchema? selected = null;
        byte[]? encoded = null;
        foreach (var option in union.Options)
        {
            byte[] candidate;
            try
            {
                candidate = EncodeCandidate(value, option, tagSemantics);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (selected is not null)
                throw WriteError("The value matches more than one union alternative.");
            selected = option;
            encoded = candidate;
        }

        if (selected is null || encoded is null)
            throw WriteError("The value does not match any union alternative.");

        // Select on the wire as well as in memory. An explicit semantic tag can resolve a syntactic overlap.
        if (!DecodesUnambiguously(encoded, union))
        {
            if (tagSemantics)
                throw WriteError("The encoded value does not select exactly one union alternative.");

            encoded = EncodeCandidate(value, selected, tagSemantics: true);
            if (!DecodesUnambiguously(encoded, union))
                throw WriteError("The encoded value does not select exactly one union alternative.");
        }
        writer.WriteRawValue(encoded, skipInputValidation: true);
    }

    private static byte[] EncodeCandidate(PortableValue value, ResultSchema schema, bool tagSemantics)
    {
        var destination = new ArrayBufferWriter<byte>();
        using (var candidate = new Utf8JsonWriter(destination))
            EncodeValue(candidate, value, schema, tagSemantics);
        return destination.WrittenSpan.ToArray();
    }

    private static bool DecodesUnambiguously(byte[] candidate, ResultSchema.Union union)
    {
        try
        {
            using var document = JsonDocument.Parse(candidate, new JsonDocumentOptions { MaxDepth = 256 });
            Decode(document.RootElement, union);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? MissingField(IReadOnlyDictionary<string, PortableValue> fields, ResultSchema.Record? schema) =>
        schema?.Fields.Keys.FirstOrDefault(name => !schema.Optional.Contains(name) && !fields.ContainsKey(name));

    private static PortableValue.Integer ReadInteger(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long integer) ? new(integer)
            : throw ReadError("Expected a signed 64-bit integer.");

    private static PortableValue.Float64 ReadFloat(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number) ? new(number)
            : throw ReadError("Expected a finite binary64 float.");

    private static bool IsIntegerToken(JsonElement value) => value.GetRawText().AsSpan().IndexOfAny('.', 'e', 'E') < 0;

    private static string ReadText(JsonElement value)
    {
        RequireKind(value, JsonValueKind.String);
        return RequireUnicode(value.GetString());
    }

    private static string RequireUnicode(string? text)
    {
        if (text is null)
            throw WriteError("Text cannot be null.");
        TextValidation.RequireUnicode(text);
        return text;
    }

    private static void RequireKind(JsonElement value, JsonValueKind expected)
    {
        if (value.ValueKind != expected)
            throw ReadError($"Expected JSON {expected.ToString().ToLowerInvariant()}.");
    }

    private static JsonException ReadError(string message) => new(message);
    private static ArgumentException WriteError(string message) => new(message, "value");
}
