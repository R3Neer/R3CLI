using System.Collections.Immutable;
using System.Text.Json;

namespace R3Cli;

/// <summary>Describes the shape and domain types of a structured result.</summary>
public abstract record ResultSchema
{
    private ResultSchema() { }

    /// <summary>Writes the members of this schema node inside its enclosing JSON object.</summary>
    internal abstract void WriteMembers(Utf8JsonWriter writer);

    /// <summary>Describes a primitive or semantic scalar by its registered name.</summary>
    /// <param name="Type">The registered scalar type name.</param>
    public sealed record Scalar(string Type) : ResultSchema
    {
        /// <summary>Gets the validated scalar type name used in the wire schema.</summary>
        public string Type { get; } = IsScalar(Type) ? Type
            : throw new ArgumentException($"Unsupported scalar schema type '{Type}'.", nameof(Type));

        /// <inheritdoc />
        internal override void WriteMembers(Utf8JsonWriter writer) => writer.WriteString("type", Type);
    }

    /// <summary>Describes a variable-length sequence with one item schema.</summary>
    /// <param name="Items">The schema applied to each sequence item.</param>
    public sealed record Sequence(ResultSchema Items) : ResultSchema
    {
        /// <summary>Gets the item schema applied at every position.</summary>
        public ResultSchema Items { get; } = Items ?? throw new ArgumentNullException(nameof(Items));

        /// <inheritdoc />
        internal override void WriteMembers(Utf8JsonWriter writer)
        {
            writer.WriteString("type", "sequence");
            writer.WritePropertyName("items");
            Items.Write(writer);
        }
    }

    /// <summary>Describes a fixed-length sequence with a separate schema per position.</summary>
    /// <param name="Items">The ordered schema for each position.</param>
    public sealed record Tuple(ImmutableArray<ResultSchema> Items) : ResultSchema
    {
        /// <summary>Gets the element schemas in tuple order.</summary>
        public ImmutableArray<ResultSchema> Items { get; } = CaptureItems(Items, minimum: 0, nameof(Items));

        /// <inheritdoc />
        internal override void WriteMembers(Utf8JsonWriter writer)
        {
            writer.WriteString("type", "tuple");
            WriteItems(writer, "items", Items);
        }
    }

    /// <summary>Describes a closed set of named fields and identifies any optional fields.</summary>
    /// <param name="Fields">The map of allowed field schemas.</param>
    /// <param name="Optional">The names of fields allowed to be absent.</param>
    public sealed record Record(ImmutableDictionary<string, ResultSchema> Fields,
        ImmutableHashSet<string>? Optional = null) : ResultSchema
    {
        /// <summary>Gets each allowed field name and its schema.</summary>
        public ImmutableDictionary<string, ResultSchema> Fields { get; } = CaptureMap(Fields, nameof(Fields));

        /// <summary>Gets the set of fields which can be absent.</summary>
        public ImmutableHashSet<string> Optional { get; } = CaptureOptional(Fields, Optional);

        /// <inheritdoc />
        internal override void WriteMembers(Utf8JsonWriter writer)
        {
            writer.WriteString("type", "record");
            WriteMap(writer, "fields", Fields);
            if (Optional.IsEmpty)
                return;
            writer.WriteStartArray("optional");
            foreach (string field in Optional.Order(StringComparer.Ordinal))
                writer.WriteStringValue(field);
            writer.WriteEndArray();
        }
    }

    /// <summary>Describes a result selected by a case name.</summary>
    /// <param name="Cases">The schemas keyed by permitted case name.</param>
    public sealed record Variant(ImmutableDictionary<string, Record> Cases) : ResultSchema
    {
        /// <summary>Gets the case names and the schema of each case's fields.</summary>
        public ImmutableDictionary<string, Record> Cases { get; } = Cases is { Count: 0 }
            ? throw new ArgumentException("A variant needs at least one case.", nameof(Cases)) : CaptureMap(Cases, nameof(Cases));

        /// <inheritdoc />
        internal override void WriteMembers(Utf8JsonWriter writer)
        {
            writer.WriteString("type", "variant");
            WriteMap(writer, "cases", Cases);
        }
    }

    /// <summary>Allows either null or the specified underlying schema.</summary>
    /// <param name="Value">The schema for non-null values.</param>
    public sealed record Nullable(ResultSchema Value) : ResultSchema
    {
        /// <summary>Gets the schema used for a non-null value.</summary>
        public ResultSchema Value { get; } = Value ?? throw new ArgumentNullException(nameof(Value));

        /// <inheritdoc />
        internal override void WriteMembers(Utf8JsonWriter writer)
        {
            writer.WriteString("type", "nullable");
            writer.WritePropertyName("value");
            Value.Write(writer);
        }
    }

    /// <summary>Describes alternative value shapes without a named case.</summary>
    /// <param name="Options">The allowed alternative schemas.</param>
    public sealed record Union(ImmutableArray<ResultSchema> Options) : ResultSchema
    {
        /// <summary>Gets the allowed alternatives.</summary>
        public ImmutableArray<ResultSchema> Options { get; } = CaptureUnion(Options);

        /// <inheritdoc />
        internal override void WriteMembers(Utf8JsonWriter writer)
        {
            writer.WriteString("type", "union");
            WriteItems(writer, "options", Options);
        }
    }

    /// <summary>Parses an inline value schema from the structured result v1 format.</summary>
    /// <param name="json">The schema object as JSON, without a result envelope.</param>
    /// <returns>The validated schema.</returns>
    /// <exception cref="JsonException">The JSON is malformed or declares an unsupported schema shape.</exception>
    public static ResultSchema Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 256 });
        return Read(document.RootElement);
    }

    /// <summary>Reads a schema from a JSON object and validates its declaration.</summary>
    internal static ResultSchema Read(JsonElement element)
    {
        try
        {
            return ReadCore(element);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            throw new JsonException(exception.Message, exception);
        }
    }

    /// <summary>Writes this schema node as one complete JSON object.</summary>
    internal void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        WriteMembers(writer);
        writer.WriteEndObject();
    }

    private static ResultSchema ReadCore(JsonElement element)
    {
        var properties = ReadMembers(element);
        string type = ReadString(Required(properties, "type"), "type");

        switch (type)
        {
            case "sequence":
                CheckMembers(properties, "items");
                return new Sequence(ReadCore(Required(properties, "items")));
            case "tuple":
                CheckMembers(properties, "items");
                return new Tuple(ReadItems(Required(properties, "items")));
            case "record":
                CheckMembers(properties, "fields", "optional");
                return new Record(ReadFields(Required(properties, "fields")),
                    properties.TryGetValue("optional", out var optional) ? ReadOptional(optional) : null);
            case "variant":
                CheckMembers(properties, "cases");
                return new Variant(ReadCases(Required(properties, "cases")));
            case "nullable":
                CheckMembers(properties, "value");
                return new Nullable(ReadCore(Required(properties, "value")));
            case "union":
                CheckMembers(properties, "options");
                return new Union(ReadItems(Required(properties, "options")));
            default:
                CheckMembers(properties);
                return new Scalar(type);
        }
    }

    private static bool IsScalar(string? type) => type is "null" or "boolean" or "integer" or "float64" or "string"
        or "bytesize" or "duration" or "timestamp" or "calendar-date" or "time-of-day" or "semver"
        or "percentage" or "transfer-rate" or "binary";

    private static ImmutableArray<ResultSchema> CaptureItems(ImmutableArray<ResultSchema> items, int minimum, string parameter)
    {
        if (items.IsDefault || items.Length < minimum || items.Contains(null!))
            throw new ArgumentException($"Expected at least {minimum} non-null schema items.", parameter);
        return items;
    }

    private static ImmutableArray<ResultSchema> CaptureUnion(ImmutableArray<ResultSchema> options)
    {
        CaptureItems(options, minimum: 2, nameof(Union.Options));

        // Canonical member ordering and optional-field ordering let equivalent declarations compare structurally.
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in options)
        {
            if (!signatures.Add(Description.Json(option.Write)))
                throw new ArgumentException("Union options must be distinct.", nameof(Union.Options));
        }
        return options;
    }

    private static ImmutableDictionary<string, T> CaptureMap<T>(ImmutableDictionary<string, T> map, string parameter)
        where T : ResultSchema
    {
        ArgumentNullException.ThrowIfNull(map, parameter);
        var ordinal = map.WithComparers(StringComparer.Ordinal);
        if (ordinal.Count != map.Count)
            throw new ArgumentException("Schema names must be distinct.", parameter);
        foreach (var (name, value) in ordinal)
        {
            TextValidation.RequireUnicode(name);
            if (value is null)
                throw new ArgumentException($"The schema of '{name}' cannot be null.", parameter);
        }
        return ordinal;
    }

    private static ImmutableHashSet<string> CaptureOptional(ImmutableDictionary<string, ResultSchema> fields,
        ImmutableHashSet<string>? optional)
    {
        if (optional is null)
            return ImmutableHashSet<string>.Empty;

        var names = fields.Keys.ToHashSet(StringComparer.Ordinal);
        var ordinal = optional.WithComparer(StringComparer.Ordinal);
        if (ordinal.Count != optional.Count)
            throw new ArgumentException("Optional field names must be distinct.", nameof(Record.Optional));
        foreach (string name in ordinal)
        {
            if (name is null || !names.Contains(name))
                throw new ArgumentException($"Optional field '{name}' is not declared.", nameof(Record.Optional));
        }
        return ordinal;
    }

    private static Dictionary<string, JsonElement> ReadMembers(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new JsonException("Expected a schema object.");

        var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!properties.TryAdd(property.Name, property.Value))
                throw new JsonException($"Duplicate schema member '{property.Name}'.");
        }
        return properties;
    }

    private static JsonElement Required(Dictionary<string, JsonElement> members, string name) =>
        members.TryGetValue(name, out var value) ? value : throw new JsonException($"Missing schema member '{name}'.");

    private static void CheckMembers(Dictionary<string, JsonElement> members, params string[] others)
    {
        foreach (string name in members.Keys)
        {
            if (name != "type" && !others.Contains(name, StringComparer.Ordinal))
                throw new JsonException($"Unknown schema member '{name}'.");
        }
    }

    private static string ReadString(JsonElement value, string member) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()!
            : throw new JsonException($"Expected a string for schema member '{member}'.");

    private static ImmutableArray<ResultSchema> ReadItems(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new JsonException("Expected an array of schemas.");
        return [.. element.EnumerateArray().Select(ReadCore)];
    }

    private static ImmutableDictionary<string, ResultSchema> ReadFields(JsonElement element) =>
        ReadMembers(element).ToImmutableDictionary(pair => pair.Key, pair => ReadCore(pair.Value), StringComparer.Ordinal);

    private static ImmutableHashSet<string> ReadOptional(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new JsonException("Expected an array of optional field names.");

        var names = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        foreach (var item in element.EnumerateArray())
        {
            string name = ReadString(item, "optional");
            if (!names.Add(name))
                throw new JsonException($"Duplicate optional field '{name}'.");
        }
        return names.ToImmutable();
    }

    private static ImmutableDictionary<string, Record> ReadCases(JsonElement element) =>
        ReadMembers(element).ToImmutableDictionary(pair => pair.Key,
            pair => ReadCore(pair.Value) as Record
                ?? throw new JsonException($"Variant case '{pair.Key}' must have a record schema."),
            StringComparer.Ordinal);

    private static void WriteItems(Utf8JsonWriter writer, string name, ImmutableArray<ResultSchema> items)
    {
        writer.WriteStartArray(name);
        foreach (var item in items)
            item.Write(writer);
        writer.WriteEndArray();
    }

    private static void WriteMap<T>(Utf8JsonWriter writer, string name, ImmutableDictionary<string, T> map)
        where T : ResultSchema
    {
        writer.WriteStartObject(name);
        foreach (var (key, schema) in map.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            writer.WritePropertyName(key);
            schema.Write(writer);
        }
        writer.WriteEndObject();
    }
}
