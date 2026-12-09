using System.Collections;
using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using R3Cli.Data;

namespace R3Cli;

/// <summary>Packages portable data with an optional inline schema or reference to a registered schema.</summary>
/// <param name="Data">The portable result payload.</param>
/// <param name="Schema">The optional inline or resolved result schema.</param>
/// <param name="SchemaId">The optional registered schema identifier used on the wire.</param>
internal sealed record StructuredResult(
    PortableValue Data,
    ResultSchema? Schema = null,
    string? SchemaId = null)
{
    /// <summary>Serializes this result as a version 1 structured result envelope.</summary>
    /// <returns>The encoded result envelope as JSON text.</returns>
    internal string ToJson()
    {
        ArgumentNullException.ThrowIfNull(Data);
        if (SchemaId is not null)
        {
            ValidateSchemaId(SchemaId);
            if (Schema is null)
                throw new ArgumentException("A named result needs its resolved schema before encoding.", nameof(Schema));
        }

        return Description.Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            if (SchemaId is not null)
                writer.WriteString("schema", SchemaId);
            else if (Schema is not null)
            {
                writer.WritePropertyName("schema");
                Schema.Write(writer);
            }
            writer.WritePropertyName("data");
            PortableValueCodec.Encode(writer, Data, Schema);
            writer.WriteEndObject();
        });
    }

    /// <summary>Reads a version 1 structured result and resolves any named schema with the supplied resolver.</summary>
    /// <param name="json">The JSON document to read.</param>
    /// <param name="resolve">An optional resolver for schema identifiers used by the document.</param>
    /// <returns>The portable data and schema resolved from the document.</returns>
    /// <exception cref="System.Text.Json.JsonException">The document is malformed, the schema cannot be resolved, or the data does not conform to it.</exception>
    internal static StructuredResult FromJson(string json, Func<string, ResultSchema?>? resolve = null)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 256 });
        var envelope = document.RootElement;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (envelope.ValueKind != JsonValueKind.Object)
            throw Invalid("Expected an object.");
        foreach (var property in envelope.EnumerateObject())
        {
            if (property.Name is not ("version" or "data" or "schema") || !seen.Add(property.Name))
                throw Invalid($"Unexpected or duplicate property '{property.Name}'.");
        }
        if (!envelope.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out int number) || number != 1 || !envelope.TryGetProperty("data", out var data))
            throw Invalid("Expected version 1 and a data field.");

        string? schemaId = null;
        ResultSchema? schema = null;
        if (envelope.TryGetProperty("schema", out var entry))
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                schemaId = entry.GetString()!;
                ValidateSchemaId(schemaId);
                schema = resolve?.Invoke(schemaId) ?? throw Invalid($"Unknown result schema '{schemaId}'.");
            }
            else
                schema = ResultSchema.Read(entry);
        }

        return new StructuredResult(PortableValueCodec.Decode(data, schema), schema, schemaId);
    }

    /// <summary>Captures the original row data of a table, including fields hidden by presentation columns.</summary>
    /// <param name="table">The table whose original row data to export.</param>
    /// <param name="schema">The optional schema that describes the result payload.</param>
    internal static StructuredResult FromTable(Table table, ResultSchema? schema = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ImmutableArray<PortableValue> rows = [.. table.Rows.Select(row =>
        {
            if (row.FieldNames is not { } names)
                return (PortableValue)new PortableValue.Sequence([.. row.Values.Select(Capture)]);

            return new PortableValue.Record(names.ToImmutableDictionary(name => name,
                name => Capture(row[name]), StringComparer.Ordinal));
        })];
        return new(new PortableValue.Sequence(rows), schema);
    }

    /// <summary>Captures each node's structured fields and children in traversal order.</summary>
    /// <param name="tree">The tree whose captured node data to export.</param>
    /// <param name="schema">The optional schema that describes the result payload.</param>
    internal static StructuredResult FromTree(Tree tree, ResultSchema? schema = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return new(CaptureNode(tree.Root), schema);
    }

    /// <summary>Converts a supported .NET value to the portable data model.</summary>
    /// <param name="value">The original value to capture.</param>
    /// <returns>The recursively captured portable value.</returns>
    internal static PortableValue Capture(object? value) => Capture(value, new HashSet<object>(ReferenceEqualityComparer.Instance));

    private static PortableValue.Record CaptureNode(TreeNode node)
    {
        var captured = Tree.GetCapture(node);
        var data = new PortableValue.Record(captured.Data.ToImmutableDictionary(
            field => field.Key, field => Capture(field.Value), StringComparer.Ordinal));
        return new(ImmutableDictionary<string, PortableValue>.Empty
            .Add("data", data)
            .Add("children", new PortableValue.Sequence([.. captured.Children.Select(CaptureNode)])));
    }

    private static PortableValue Capture(object? value, HashSet<object> visiting) => value switch
    {
        null => new PortableValue.Null(),
        PortableValue item => item,
        ISemanticValue item => SemanticValueCodec.Encode(item),
        string item => new PortableValue.Text(item),
        char item => new PortableValue.Text(item.ToString()),
        bool item => new PortableValue.Boolean(item),
        sbyte or byte or short or ushort or int or uint or long =>
            new PortableValue.Integer(Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)),
        ulong item when item <= long.MaxValue => new PortableValue.Integer((long)item),
        BigInteger item when item >= long.MinValue && item <= long.MaxValue => new PortableValue.Integer((long)item),
        nint item => new PortableValue.Integer(item),
        nuint item when item <= (ulong)long.MaxValue => new PortableValue.Integer((long)item),
        float item when float.IsFinite(item) => new PortableValue.Float64(item),
        double item when double.IsFinite(item) => new PortableValue.Float64(item),
        Half item when Half.IsFinite(item) => new PortableValue.Float64((double)item),
        IReadOnlyDictionary<string, object?> fields => CaptureContainer(fields, visiting, () =>
            new PortableValue.Record(fields.ToImmutableDictionary(field => field.Key,
                field => Capture(field.Value, visiting), StringComparer.Ordinal))),
        IDictionary dictionary => CaptureContainer(dictionary, visiting, () => CaptureDictionary(dictionary, visiting)),
        IEnumerable sequence => CaptureContainer(sequence, visiting, () =>
            new PortableValue.Sequence([.. sequence.Cast<object?>().Select(item => Capture(item, visiting))])),
        _ => throw new ArgumentException($"'{value.GetType().Name}' has no exact portable representation.", nameof(value))
    };

    private static PortableValue.Record CaptureDictionary(IDictionary dictionary, HashSet<object> visiting)
    {
        var fields = ImmutableDictionary.CreateBuilder<string, PortableValue>(StringComparer.Ordinal);
        foreach (DictionaryEntry item in dictionary)
        {
            if (item.Key is not string key)
                throw new ArgumentException("Portable records require string keys.", nameof(dictionary));
            fields.Add(key, Capture(item.Value, visiting));
        }
        return new(fields.ToImmutable());
    }

    private static PortableValue CaptureContainer(object source, HashSet<object> visiting, Func<PortableValue> convert)
    {
        if (!visiting.Add(source))
            throw new ArgumentException("A portable result cannot contain a cycle.", nameof(source));
        try
        {
            return convert();
        }
        finally
        {
            visiting.Remove(source);
        }
    }

    private static void ValidateSchemaId(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var identifier) || !identifier.IsWellFormedOriginalString())
            throw Invalid("Expected an absolute result schema identifier.");
    }

    private static ArgumentException Invalid(string message) => new($"Invalid structured result. {message}");
}
