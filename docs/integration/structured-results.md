---
type: concept
---

# Structured results

Choose the R3CLI structured result format when another program needs to recover the logical types of an operation's values. A result can contain a scalar, a sequence, a record, a tree or a named variant. An application can also return native values or use its own JSON format. [Structured result v1](../schemas/structured-result-v1.schema.json) defines the JSON envelope and the syntax for value schemas.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Application | Select the result and declare the meaning of its values |
| Result codec | Encode the envelope, original values and any required type information |
| Adapter | Validate and decode the result into native values or exact common representations |
| Human presentation | Format components separately and write them to the selected destination |

## Rules

A result carries integer `version` and `data`. The optional `schema` is an inline value schema or an identifier for a versioned schema already known to the consumer. Resolve identifiers locally. A standalone document with semantic types can include its schema. When an identifier is used, an unknown identifier is a decoding error. The envelope schema validates the document structure and the value-schema syntax. The decoder also checks the actual data against the selected value schema.

Preserve logical values, field spelling and sequence order, including repeated elements. Positional rows remain arrays. Named rows remain records. A portable tuple has an ordered position for each declared item. Named field presence is independent of nullability. Fields declared by a record schema are required unless listed in `optional`; fields with a nullable schema may contain explicit null. Extra original fields retain their values and are decoded using the general portable rules. An optional name must be declared in that record's fields.

Portable elementary values are null, boolean, string, signed 64-bit integer and finite binary64 float. The codec preserves integer precision and uses schema information where necessary to distinguish numeric types. A semantic value uses an exact representation from [[docs/integration/semantic-values|Semantic values]]. Use the field schema to declare a common type such as ByteSize once. For a standalone semantic value or a heterogeneous field, a value can carry a `$type` tag alongside its `value`. A typed tag must agree with the applicable schema. The exact two-key tag shape is reserved in untyped data. To carry an ordinary record with those exact keys, use the `record` tag around the original record.

Derived display values, headers, colours and rendering geometry belong to [[docs/presentation/component-json|Component JSON representation]]. A table result keeps its original ordered rows and named fields, including those omitted from the human table. A tree result represents each node's fields and ordered child relationship. Related nodes may declare explicit identity if the application needs it. A named variant uses `kind` and the fields for that case. Its schema selects the case by that key. For a typed union, require an unambiguous alternative. Never infer semantic types from display labels or field names.

For a one-shot command, the tool selects structured mode explicitly, writes one complete result document to stdout and sends human progress or diagnostics to stderr. Adapters decode only a successful, complete response. An application outcome such as `unavailable` can be a declared result variant. The process failure path remains separate. Destination redirection controls human presentation policy. See [[docs/integration/output-destinations|Output destinations]].

## C# authoring

Use `ResultJson.Encode(data)` when an application chooses the portable result format. Supply CLR values, supported semantic values, or nested records and sequences. R3CLI validates the values and writes the envelope, semantic type tags and binary encoding. The caller chooses where to send the resulting JSON string.

```csharp
public static class ResultJson
{
    public static string Encode(
        object? data, ResultSchema? schema = null, string? schemaId = null);
    public static string EncodeTable(Table table, ResultSchema? schema = null);
    public static string EncodeTree(Tree tree, ResultSchema? schema = null);
    public static object? Decode(
        string json, Func<string, ResultSchema?>? resolve = null);
}
```

`EncodeTable` projects all captured row values, including fields omitted from the visual columns. `EncodeTree` returns a data record and ordered children at every node. The wrapper keeps a source field named `children` alongside the actual child relationship. Use `Encode` with an application-supplied shape when needed.

`Decode` validates the result and returns its application data. Records implement `IReadOnlyDictionary<string, object?>` and sequences implement `IReadOnlyList<object?>`. Semantic values retain their exact representation through the C# [[docs/integration/semantic-values|semantic types]], so a decoded size retains its meaning when re-encoded.

`ResultSchema.Parse` reads an inline value schema. The programmatic constructors cover scalars, sequences, tuples, records, nullable values, variants and unions. To emit a named schema reference, supply both `schema` and `schemaId`. To decode it, supply a local resolver. Schema identifiers are resolved locally.

```csharp
var fields = new Dictionary<string, object?>
{
    ["name"] = "demo.jar",
    ["size"] = new ByteSize(2048),
    ["enabled"] = true
};

string json = ResultJson.Encode(fields);
```

## Example

An item schema declares ByteSize once. The result retains both files and the original `enabled` field even if the table hides it.

```json
{
  "version": 1,
  "schema": {
    "type": "sequence",
    "items": {
      "type": "record",
      "fields": {
        "name": {"type": "string"},
        "size": {"type": "bytesize"},
        "enabled": {"type": "boolean"}
      }
    }
  },
  "data": [
    {"name": "demo.jar", "size": 2048, "enabled": true},
    {"name": "extra.jar", "size": 1024, "enabled": false}
  ]
}
```

A standalone size carries its type with its value.

```json
{
  "version": 1,
  "data": {"$type": "bytesize", "value": 2048}
}
```

A recursive file tree can refer to an application-owned schema already known to its adapter.

```json
{
  "version": 1,
  "schema": "urn:example:file-tree:v1",
  "data": {
    "kind": "folder",
    "name": "mods",
    "children": [
      {"kind": "file", "name": "demo.jar", "size": 2048},
      {"kind": "folder", "name": "optional", "children": []}
    ]
  }
}
```

A result with a variant schema distinguishes an empty successful scan from an unavailable scan.

```json
{
  "version": 1,
  "schema": {
    "type": "variant",
    "cases": {
      "completed": {
        "type": "record",
        "fields": {"files": {"type": "sequence", "items": {"type": "string"}}}
      },
      "unavailable": {
        "type": "record",
        "fields": {
          "path": {"type": "string"},
          "reason": {"type": "string"}
        }
      }
    }
  },
  "data": {"kind": "completed", "files": []}
}
```
