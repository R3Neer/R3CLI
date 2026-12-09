---
type: concept
---

# Component input

A presentation request carries either construction arguments or a versioned presentation export. [Component input v1](../schemas/component-input-v1.schema.json) defines the input inside such a request. The schema covers construction for Warning and Table and import of versioned presentation documents. Session messages define how this input is delivered.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Adapter facade | Collect the consumer's arguments and portable values |
| Input codec | Decode the selected input mode and validate its shape |
| C# construction path | Apply component validation, conversion and capture |
| C# presentation path | Interpret a ComponentDescription and share the existing layout and renderer |

## Rules

`mode: construct` supplies a `component` with its arguments. The Warning shape reuses the message body definition from the presentation schema. A Table input supplies ordered columns and at least one original row. Each column selects exactly one named field or positional index. Alignment defaults to Auto when omitted. Original rows are records or positional arrays. An optional `rowSchema` declares named-row field types once, inline or by a known record-schema identifier. Use tagged semantic values where a field cannot be described uniformly. C# validates all row selectors and the source value types before showing the table.

The construction path can produce a Warning directly, with its inline body. For Table, it decodes values such as ByteSize, builds Row and Column arguments, and constructs the component. CapturedTable keeps the original rows and captured cell presentations. Formatting callbacks owned by an adapter run where their state lives. A callback can supply a description of its result while the original value remains separate. Callback transport and additional component construction shapes belong to the session design.

`mode: description` supplies a full `document` validated against [[docs/presentation/component-json|Component JSON representation]]. C# can decode it to a ComponentDescription. Simple descriptions can use ordinary component constructors. A described table already contains headers and cells. It uses the same table layout as a constructed table, with available width and styles resolved during the pass. Data export from a constructed table uses its original rows. Replaying a presentation document retains its own captured contents. Adapters may supply `tableColumnCategories` alongside the document to retain automatic alignment when replaying a composed table. Each entry contains a `path` of field names and array indices starting at `document.component`, and one category per column. For a table nested first within a View, the path is `["children", 0]`. Categories describe the original data and leave alignment policy to the renderer. The sidecar is session input metadata and does not appear in component exports.

Each mode feeds the C# presentation session. The session mounts the content and the compositor produces physical rows. The renderer writes those rows to the agreed [[docs/integration/output-destinations|destination]]. Session identities, request IDs, errors and framing belong to [[docs/integration/adapter-session|the session protocol]].

## Example

A construction input supplies original rows and requests the automatic ByteSize presentation.

```json
{
  "mode": "construct",
  "component": {
    "kind": "table",
    "columns": [
      {"header": "File", "field": "name"},
      {"header": "Size", "field": "size"}
    ],
    "rowSchema": {"fields": {"size": {"type": "bytesize"}}},
    "rows": [{"name": "demo.jar", "size": 2048}]
  }
}
```

A presentation input reuses the versioned export shape.

```json
{
  "mode": "description",
  "document": {
    "version": 1,
    "component": {
      "kind": "warning",
      "body": {"kind": "text", "text": "Two files skipped"}
    }
  }
}
```
