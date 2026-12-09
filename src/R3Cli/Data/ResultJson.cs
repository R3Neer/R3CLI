using System.Collections.Immutable;
using R3Cli.Data;

namespace R3Cli;

/// <summary>Reads and writes R3CLI's optional versioned format for portable application data.</summary>
public static class ResultJson
{
    /// <summary>Encodes application values as a validated result document.</summary>
    /// <param name="data">A supported scalar, semantic value, string-keyed record, or sequence.</param>
    /// <param name="schema">The optional schema that describes the data.</param>
    /// <param name="schemaId">An optional registered identifier to write in place of the supplied schema.</param>
    /// <returns>The complete portable JSON document.</returns>
    public static string Encode(object? data, ResultSchema? schema = null, string? schemaId = null) =>
        new StructuredResult(StructuredResult.Capture(data), schema, schemaId).ToJson();

    /// <summary>Encodes the original rows of a table, including fields omitted from its presentation.</summary>
    /// <param name="table">The source table.</param>
    /// <param name="schema">The optional schema for the sequence of rows.</param>
    /// <returns>The complete portable JSON document.</returns>
    public static string EncodeTable(Table table, ResultSchema? schema = null) =>
        StructuredResult.FromTable(table, schema).ToJson();

    /// <summary>Encodes the captured data and ordered children of each node in a tree.</summary>
    /// <param name="tree">The source tree.</param>
    /// <param name="schema">The optional schema for the root and its descendants.</param>
    /// <returns>The complete portable JSON document.</returns>
    public static string EncodeTree(Tree tree, ResultSchema? schema = null) =>
        StructuredResult.FromTree(tree, schema).ToJson();

    /// <summary>Reads a validated result as C# values while preserving semantic types.</summary>
    /// <param name="json">The complete portable JSON document.</param>
    /// <param name="resolve">An optional local resolver for registered schema identifiers.</param>
    /// <returns>The result data. Records and sequences are read-only collections.</returns>
    public static object? Decode(string json, Func<string, ResultSchema?>? resolve = null) =>
        Materialize(StructuredResult.FromJson(json, resolve).Data);

    private static object? Materialize(PortableValue value) => value switch
    {
        PortableValue.Null => null,
        PortableValue.Boolean item => item.Value,
        PortableValue.Integer item => item.Value,
        PortableValue.Float64 item => item.Value,
        PortableValue.Text item => item.Value,
        PortableValue.Semantic item => SemanticValueCodec.Materialize(item),
        PortableValue.Sequence item => item.Items.Select(Materialize).ToImmutableArray(),
        PortableValue.Record item => MaterializeFields(item),
        PortableValue.Variant item => MaterializeFields(item.Fields).Add("kind", item.Kind),
        _ => throw new InvalidOperationException("Unsupported portable result value.")
    };

    private static ImmutableDictionary<string, object?> MaterializeFields(PortableValue.Record record) =>
        record.Fields.ToImmutableDictionary(field => field.Key, field => Materialize(field.Value), StringComparer.Ordinal);
}
