---
type: presentation-component
---

# Line and Inline

`Line` lays out inline pieces as a block. `Inline` groups reusable pieces for an inline position, such as a table cell or an item in a line. A logical line may wrap or contain permitted text line breaks.

## Usage

```csharp
var subject = new Inline(new Command("demo"), new Subtext("  selected"));
new Line("Project: ", subject).Show();
```

Constructing the description does not print. `Show` is the explicit output boundary; see [[docs/presentation/output/README|Output]].

## API contract

These are API extracts, not implementation bodies or a compiling source file.

```csharp
public sealed class Inline : IInlineContent
{
    public Inline(params IEnumerable<InlineInput> items);
    public Inline(IEnumerable<IInlineContent> items);
    public IReadOnlyList<IInlineContent> Items { get; }
    public ComponentDescription ToDescription();
}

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

Both constructors capture strings and `IInlineContent` in order. Eligible pieces include `Text`, `Subtext`, `Command`, `Spinner`, `TabLeader`, usage syntax and other `Inline` groups. Supply an `Inline` wherever the contract accepts general inline content. Symbol messages require `IMessageBody` and diagnostic recovery requires single-line text.

```mermaid
classDiagram
    IComponent <|.. Line
    IComponent <|-- IInlineContent
    IInlineContent <|.. Inline
    Line o-- IInlineContent : items
    Inline o-- IInlineContent : items
```

## Behavior and validation

Normalize input strings to Text; reject null/default inputs. Existing component sequences use the collection overload without element wrapping. Empty calls select the variadic overload; use a typed collection for explicit empty sequences. Snapshot the ordered input sequence. Null arrays/items are invalid. Preserve item order and do not insert implicit spaces between pieces. An empty sequence has no visible inline content. A mounted group's bindings belong to the enclosing view. Exporting the group captures the current values as a snapshot.

## Presentation

The preview shows the semantic arrangement. Browser rendering is illustrative; it does not verify terminal cell measurement.

### Colour tokens

This component owns no colour token; its children retain theirs.

### Layout

Both components have zero lower margin. An `Inline` group shares the surrounding flow across nested group boundaries. It adds zero spacing of its own. Wrapping and width-dependent pieces such as `TabLeader` see the prefix of the surrounding logical line or cell. A group has no alignment override or keep-together policy. `With(Alignment.Center)` returns a description of the same type with a local alignment override and shares the captured content. It accepts Left, Center, Right and Justify. Auto and undefined values are invalid. The override applies when the description governs its own block. The containing flow governs alignment for embedded text. See [[docs/presentation/text-and-layout|Text and layout]].

Shared wrapping, Unicode and control handling are defined in [[docs/presentation/text-and-layout|Text and layout]]. Automatic margins collapse by maximum; explicit [[docs/presentation/components/blank-line|BlankLine]] remains additional content.

## Preview

![[docs/assets/captures/line.png]]

[Open interactive preview](../../assets/previews/line.html)

### Preview source

```csharp
var subject = new Inline(new Command("demo"), new Subtext("  selected"));
new Line("Project: ", subject).Show();
```

## JSON representation

Schema definitions for [`line`](../../schemas/presentation-component-v1.schema.json#/$defs/line) and [`inline`](../../schemas/presentation-component-v1.schema.json#/$defs/inline).

The `line` kind carries the ordered `items` array of inline descriptions and an optional local `alignment` override. String items normalize to `text`. The `inline` kind carries its own ordered `items` array. The wire description preserves group boundaries. Wrapping happens during layout.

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

An inline group can also be exported on its own.

```csharp
string json = new Inline("demo.jar ", new Subtext("(from cache)")).ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "inline",
    "items": [
      { "kind": "text", "text": "demo.jar " },
      { "kind": "subtext", "text": "(from cache)" }
    ]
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
var cell = new Inline("demo.jar ", new Subtext("(from cache)"));
var table = new Table(new[] { "File" }, new Row(cell));
// Invalid: BlankLine is block-only.
// new Line(new BlankLine());
```
