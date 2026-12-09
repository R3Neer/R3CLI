---
type: concept
---

# Component JSON representation

Component JSON exports a visual composition for consumers that need to inspect or render it elsewhere. Application data encoded through [[docs/integration/structured-results|structured results]] has a separate contract.

The [version 1 JSON Schema](../schemas/presentation-component-v1.schema.json) is the machine-readable contract for the built-in component kinds. Each reference links to its definition. Validate complete exports against the root schema. The schema checks shape, discriminators, required fields and allowed children. The component contracts also govern cross-field relationships such as completed counts not exceeding totals, matching table row widths, selected frame indices and grapheme validity.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Component | Projects captured presentation content and authored options into a ComponentDescription |
| Portable value model | Represents typed values, records, sequences, variants and semantic values inside R3CLI |
| Output | Encodes the description as a JSON document |
| Consumer | Interprets documented component kinds and decides how to present them |

## Rules

A version 1 document has an integer `version` and one root `component`. Each component object carries a stable `kind` and the fields documented on its reference page. Nested components use the same object shape without their own version. The public C# description can be passed to R3CLI for display or JSON export. Components obtain it by composing supported built-in components.

Fields embedded as record values can represent nested component objects. A field declared as a child uses the child's documented `kind` and fields. Ordinary record-valued fields retain their data meaning even if a field happens to be named `kind`. A named variant represents a choice in the structured-result data model. A component description represents visual content.

Use the documented lowercase identifiers for kinds and named options. Preserve ordered sequences and the exact names of record fields. Object member order has no meaning in the JSON document. Omit an optional field when its documented default applies. Keep explicit null distinct from an omitted field when the contract gives them different meanings. Defaults stay part of the versioned schema. Active theme colours, terminal capabilities and available dimensions are resolved at presentation time.

Export uses the captured description. It does not evaluate presentation callbacks again, run a command or start a clock. A View exports its initial children. A spinner exports its description rather than a time-driven frame. Handles, mounted session state, rendered ANSI and terminal coordinates stay with the output session. Component export can run without an output scope. A bound item exports the ordinary presentation snapshot of its current value. See [[docs/presentation/architecture/bound-content|State and bound content]] for binding lifetime and [[docs/integration/component-input|Component input]] for the import mode.

Portable integers are signed 64-bit values. Portable floats must be finite. Sequences preserve order and records have unique, ordinal, case-sensitive keys. Semantic values carry their type and exact common representation. An enclosing data schema can declare a semantic type once instead of repeating it at every value. See [[docs/integration/adapter-boundaries|Adapter boundaries]] for the separate application-data contract.

## API contract

`IComponent.ToDescription()` returns an opaque `ComponentDescription`. Applications implement it by obtaining the description of a built-in component, typically a composition such as `View` or `Section`. R3CLI owns the description's field representation and JSON encoding.

`description.ToJson()` returns the versioned visual JSON string. `component.ToJson()` obtains the component description and serializes it in one call. The output extensions are declared in [[docs/presentation/output/sessions-and-handles|Sessions and handles]].

## Class diagram

```mermaid
classDiagram
    class IComponent {
        <<interface>>
        +ToDescription() ComponentDescription
    }
    class ComponentDescription
    class Output {
        +ToJson(ComponentDescription) string
        +ToJson(IComponent) string
    }
    IComponent ..> ComponentDescription
    Output ..> ComponentDescription
    Output ..> IComponent
```

## Example

```csharp
var warning = new Warning("Two files skipped");
ComponentDescription description = warning.ToDescription();
string json = description.ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "warning",
    "body": {"kind": "text", "text": "Two files skipped"}
  }
}
```

Each [[docs/presentation/README|Presentation Component]] reference specifies its fields and pairs a C# call with its JSON. Shared arguments such as Symbol have their shape documented in the context of an owning component.
