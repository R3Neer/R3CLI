---
type: presentation-component
---

# Activity

Activity is a block message with a fixed indicator and a normal text body by default. ColoredActivity derives from Activity and uses the indicator's semantic colour for its whole body.

Activity and ColoredActivity are static; use Spinner or ActivityDisplay for animation.

## Usage

```csharp
Output.Show(
    new Activity("Checking package metadata."),
    new ColoredActivity("Checking package metadata."),
    new Activity(new ColoredText("Custom body colour.", "#E879F9")),
    new Activity(new Subtext("Additional details.")));
```

Construction does not print. [[docs/presentation/output/README|Output]] owns Show and output lifetime.

## API contract

These are contract extracts, not implementation bodies or a compiling source file. The primary constructor preserves the IMessageBody overload and body named argument. The string overload constructs Text. Body remains the get-only property inherited from SymbolTextBase.

```csharp
public class Activity(IMessageBody body) : SymbolTextBase(body)
{
    public Activity(string body);
}

public sealed class ColoredActivity(string body)
    : Activity(new ColoredText(
        body ?? throw new ArgumentNullException(nameof(body))));
```

The ordinary class is inheritable so its coloured variant is a real subtype. ColoredActivity exposes only its string constructor: there is no colour, token or IMessageBody argument, and base constructors are not inherited. Its inherited Body is a ColoredText with no explicit colour/token. For a deliberately different colour, construct Activity with an explicit ColoredText.

Language adapters are documented for [[docs/integration/adapters/python/components/activity|Python]], [[docs/integration/adapters/powershell/components/activity|PowerShell]], [[docs/integration/adapters/nushell/components/activity|Nushell]].

## Composition

Both classes use the same normal/ASCII Symbol and indicator token. The ordinary IMessageBody overload preserves Text, Subtext or ColoredText without recolouring explicit choices. ColoredActivity supplies a body that inherits the symbol's effective colour. Neither class is inline or accepts arbitrary nested components.

```mermaid
classDiagram
    SymbolTextBase <|-- Activity
    Activity <|-- ColoredActivity
    SymbolTextBase o-- IMessageBody : Body
    IMessageBody <|.. ColoredText
    ColoredActivity ..> ColoredText : inherited colour
```

## Behavior and validation

Body must be non-null and obey its text contract. Coloured variants reject null strings and reuse Text's conversion/Unicode/control/line behavior through ColoredText. No per-instance indicator selector is introduced. An explicit RGB/token on an ordinary message's ColoredText affects only its body, never its indicator. A reusable inherited-colour body resolves per placement; rendering does not mutate the description. See [[docs/presentation/components/text|Text and ColoredText]].

The message does not change exit status, throw an exception, execute recovery or infer task state. Colour-disabled output suppresses the variant's colours and direct RGB overrides equally. Existing standard token meanings and message layout remain fixed.

## Presentation

The preview compares the normal message, its coloured subtype, a custom body colour and a secondary body. Browser fixtures illustrate the contract without executing R3CLI.

### Colour tokens

| Part | Token or colour |
|---|---|
| Indicator in either type | `accent.foreground` |
| Ordinary string/Text body | `text.foreground` |
| ColoredActivity body or inherited ColoredText body | `accent.foreground` |
| Explicit Subtext body | `subtext.foreground` |
| Explicit ColoredText RGB/token | Its supplied colour/token; indicator unchanged |

### Layout

Messages form compact consecutive lists without a lower gap. Wrapped continuations align under the body where width permits. Coloured variants add no separators, margins, symbols or animation.

Shared wrapping, Unicode/control handling and collapsed margins are defined in [[docs/presentation/text-and-layout|Text and layout]]. BlankLine is additional block content.

## Preview

![[docs/assets/captures/activity.png]]

[Open interactive preview](../../assets/previews/activity.html)

### Preview source

```csharp
Output.Show(
    new Activity("Checking package metadata."),
    new ColoredActivity("Checking package metadata."),
    new Activity(new ColoredText("Custom body colour.", "#E879F9")),
    new Activity(new Subtext("Additional details.")));
```

## JSON representation

Schema definitions for [`activity`](../../schemas/presentation-component-v1.schema.json#/$defs/activity).

The `activity` kind carries a nested `body` description. `ColoredActivity` uses the same message kind and a `colored-text` body with inherited colour. Explicit body colours and Subtext remain visible in the body description.

```csharp
string json = new Activity("Checking package metadata.").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "activity",
    "body": {
      "kind": "text",
      "text": "Checking package metadata."
    }
  }
}
```

```csharp
string json = new ColoredActivity("Checking package metadata.").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "activity",
    "body": {
      "kind": "colored-text",
      "text": "Checking package metadata.",
      "colour": {
        "mode": "inherit"
      }
    }
  }
}
```
