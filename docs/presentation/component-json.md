---
type: concept
---

# Component JSON representation

Component JSON exports a presentation description for consumers that need to inspect or render a composition. The structured result of an application operation has a separate contract and may use the same portable value model.

The [version 1 JSON Schema](../schemas/presentation-component-v1.schema.json) is the machine-readable contract for the built-in component kinds. Each reference links to its definition. Validate complete exports against the root schema. The schema checks shape, discriminators, required fields and allowed children. The component contracts also govern cross-field relationships such as completed counts not exceeding totals, matching table row widths, selected frame indices and grapheme validity.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Component | Projects captured presentation content and authored options into a ComponentDescription |
| Portable value model | Represents typed values, records, sequences, variants and declared semantic values |
| Output | Encodes the description as a JSON document |
| Consumer | Interprets documented component kinds and decides how to present them |

## Rules

A version 1 document has an integer `version` and one root `component`. Each component object carries a stable `kind` and the fields documented on its reference page. Nested components use the same object shape without their own version. A component description keeps its kind separate from its field record in memory. Encoding puts the kind at the `kind` key of the component object. Reserve that key for the component discriminator when building its fields.

Fields embedded as record values can represent nested component objects. A field declared as a child uses the child's documented `kind` and fields. Ordinary record-valued fields retain their data meaning even if a field happens to be named `kind`. A `PortableValue.Variant` describes a choice in the data model. `ComponentDescription` identifies a presentation component. Both use the same portable field representation.

Use the documented lowercase identifiers for kinds and named options. Preserve ordered sequences and the exact names of record fields. Object member order has no meaning in the JSON document. Omit an optional field when its documented default applies. Keep explicit null distinct from an omitted field when the contract gives them different meanings. Defaults stay part of the versioned schema. Active theme colours, terminal capabilities and available dimensions are resolved at presentation time.

Export uses the captured description. It does not evaluate presentation callbacks again, run a command or start a clock. A View exports its initial children. A spinner exports its description rather than a time-driven frame. Handles, mounted session state, rendered ANSI and terminal coordinates stay with the output session. Component export can run without an output scope. A bound item exports the ordinary presentation snapshot of its current value. See [[docs/presentation/architecture/bound-content|State and bound content]] for binding lifetime and [[docs/integration/component-input|Component input]] for the import mode.

Portable integers are signed 64-bit values. Portable floats must be finite. Sequences preserve order and records have unique, ordinal, case-sensitive keys. Semantic values carry their type and exact common representation. An enclosing data schema can declare a semantic type once instead of repeating it at every value. See [[docs/integration/adapter-boundaries|Adapter boundaries]] for the separate application-data contract.

## API contract

These are C# contract extracts. The facade extensions are declared in [[docs/presentation/output/sessions-and-handles|Sessions and handles]].

```csharp
using System.Collections.Immutable;

public abstract record PortableValue
{
    public sealed record Null : PortableValue;
    public sealed record Boolean(bool Value) : PortableValue;
    public sealed record Integer(long Value) : PortableValue;
    public sealed record Float64(double Value) : PortableValue;
    public sealed record Text(string Value) : PortableValue;
    public sealed record Sequence(
        ImmutableArray<PortableValue> Items) : PortableValue;
    public sealed record Record(
        ImmutableDictionary<string, PortableValue> Fields) : PortableValue;
    public sealed record Variant(string Kind, Record Fields) : PortableValue;
    public sealed record Semantic(string Type, PortableValue Value) : PortableValue;
}

public sealed record ComponentDescription(
    string Kind,
    PortableValue.Record Fields);
```

`IComponent.ToDescription()` returns the structured description. `description.ToJson()` returns the versioned JSON string. `component.ToJson()` applies those two operations in order and returns the same JSON.

## Class diagram

```mermaid
classDiagram
    class IComponent {
        <<interface>>
        +ToDescription() ComponentDescription
    }
    class Output {
        +ToJson(ComponentDescription) string
        +ToJson(IComponent) string
    }
    IComponent ..> ComponentDescription
    ComponentDescription --> Record : fields
    PortableValue <|-- Record
    PortableValue <|-- Variant
    PortableValue <|-- Semantic
    Variant --> Record : fields
    Semantic --> PortableValue : representation
    Output ..> ComponentDescription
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
