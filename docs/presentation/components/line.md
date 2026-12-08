---
type: presentation-component
---

# Line

An ordered inline composition represented as one block. A logical line may wrap or contain permitted text line breaks.

## Usage

```csharp
new Line(
    "Project: ",
    new Command("demo"),
    new Subtext("  selected")).Show();
```

Constructing the description does not print. `Show` is the explicit output boundary; see [[docs/presentation/output/README|Output]].

## API contract

These are API extracts, not implementation bodies or a compiling source file.

```csharp
public sealed class Line : IComponent
{
    public Line(params IEnumerable<InlineInput> items);
    public Line(IEnumerable<IInlineContent> items);
    public IReadOnlyList<IInlineContent> Items { get; }
    public Line With(Alignment alignment);
}
```

Language adapters are documented for [[docs/integration/adapters/python/components/line|Python]], [[docs/integration/adapters/powershell/components/line|PowerShell]], [[docs/integration/adapters/nushell/components/line|Nushell]].

## Composition

Items normalize from string or IInlineContent and are stored as IInlineContent. Text, Subtext, Command, Spinner, TabLeader and supported inline syntax pieces qualify. Line itself is not IInlineContent. BlankLine, Title, Section and standard messages cannot be inserted.

## Behavior and validation

Normalize input strings to Text; reject null/default inputs. Existing component sequences use the collection overload without element wrapping. Empty calls select the variadic overload; use a typed collection for explicit empty sequences. Snapshot the ordered input sequence. Null arrays/items are invalid. Preserve item order and do not insert implicit spaces between pieces. An empty sequence has no visible inline content.

## Presentation

The preview shows the semantic arrangement. Browser rendering is illustrative; it does not verify terminal cell measurement.

### Colour tokens

This component owns no colour token; its children retain theirs.

### Layout

No lower margin. Inline pieces share a block and flow in order; do not force one physical terminal row. `With(Alignment.Center)` returns a description of the same type with a local alignment override and shares the captured content. It accepts Left, Center, Right and Justify. Auto and undefined values are invalid. The override applies when the description governs its own block. The containing flow governs alignment for embedded text. See [[docs/presentation/text-and-layout|Text and layout]].

Shared wrapping, Unicode and control handling are defined in [[docs/presentation/text-and-layout|Text and layout]]. Automatic margins collapse by maximum; explicit [[docs/presentation/components/blank-line|BlankLine]] remains additional content.

## Preview

![[docs/assets/captures/line.png]]

[Open interactive preview](../../assets/previews/line.html)

### Preview source

```csharp
new Line(
    "Project: ",
    new Command("demo"),
    new Subtext("  selected")).Show();
```

## JSON representation

Schema definitions for [`line`](../../schemas/presentation-component-v1.schema.json#/$defs/line).

The `line` kind carries the ordered `items` array of inline descriptions and an optional local `alignment` override. String items normalize to `text`. Wrapping happens during layout.

```csharp
string json = new Line("Project: ", new Command("demo"))
    .With(Alignment.Center)
    .ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "line",
    "items": [
      {
        "kind": "text",
        "text": "Project: "
      },
      {
        "kind": "command",
        "text": "demo"
      }
    ],
    "alignment": "center"
  }
}
```

## Additional examples

```csharp
IEnumerable<IInlineContent> pieces =
    [new Command("demo"), new Subtext(" selected")];
var fromSequence = new Line(pieces);
var mixed = new Line("Project: ", new Command("demo"));
var centered = mixed.With(Alignment.Center);
// Invalid: BlankLine is block-only.
// new Line(new BlankLine());
```
