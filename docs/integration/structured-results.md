---
type: concept
---

# Structured results

A structured result carries an operation's values to another program. A result can contain a scalar, a sequence, a record, a tree or a named variant. [Structured result v1](../schemas/structured-result-v1.schema.json) defines the JSON envelope and the syntax for value schemas.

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

Use `StructuredResult.Capture(value)` to turn a supported CLR value, semantic value or collection into a portable value. `new StructuredResult(data, schema).ToJson()` validates and encodes the result. `StructuredResult.FromJson(json)` validates incoming data and returns the portable value and its schema. When a result uses a schema identifier, supply a local resolver to FromJson. The codec does not retrieve schemas over the network.

`ResultSchema.Parse` reads an inline value schema. The programmatic constructors cover scalars, sequences, tuples, records, nullable values, variants and unions. A result with a schema identifier carries the resolved schema in memory when it is encoded.

`StructuredResult.FromTable(table)` projects every original row, preserving unselected fields. The default `StructuredResult.FromTree(tree)` projection returns a data record and ordered children at every node. The wrapper keeps a source field named children alongside the actual child relationship. Applications can author a different portable shape when their schema defines it.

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
