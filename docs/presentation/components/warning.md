---
type: presentation-component
---

# Warning

Warning is a block message with a fixed indicator and a normal text body by default. ColoredWarning derives from Warning and uses the indicator's semantic colour for its whole body.

## Usage

```csharp
Output.Show(
    new Warning("Optional metadata is missing."),
    new ColoredWarning("Optional metadata is missing."),
    new Warning(new ColoredText("Custom body colour.", "#E879F9")),
    new Warning(new Subtext("Additional details.")));
```

Construction does not print. [[docs/presentation/output/README|Output]] owns Show and output lifetime.

## API contract

These are contract extracts, not implementation bodies or a compiling source file. The primary constructor preserves the IMessageBody overload and body named argument. The string overload constructs Text. Body remains the get-only property inherited from SymbolTextBase.

```csharp
public class Warning(IMessageBody body) : SymbolTextBase(body)
{
    public Warning(string body);
}

public sealed class ColoredWarning(string body)
    : Warning(new ColoredText(
        body ?? throw new ArgumentNullException(nameof(body))));
```

The ordinary class is inheritable so its coloured variant is a real subtype. ColoredWarning exposes only its string constructor: there is no colour, token or IMessageBody argument, and base constructors are not inherited. Its inherited Body is a ColoredText with no explicit colour/token. For a deliberately different colour, construct Warning with an explicit ColoredText.

Language adapters are documented for [[docs/integration/adapters/python/components/warning|Python]], [[docs/integration/adapters/powershell/components/warning|PowerShell]], [[docs/integration/adapters/nushell/components/warning|Nushell]].

## Composition

Both classes use the same normal/ASCII Symbol and indicator token. The ordinary IMessageBody overload preserves Text, Subtext or ColoredText without recolouring explicit choices. ColoredWarning supplies a body that inherits the symbol's effective colour. Neither class is inline or accepts arbitrary nested components.

```mermaid
classDiagram
    SymbolTextBase <|-- Warning
    Warning <|-- ColoredWarning
    SymbolTextBase o-- IMessageBody : Body
    IMessageBody <|.. ColoredText
    ColoredWarning ..> ColoredText : inherited colour
```

## Behavior and validation

Body must be non-null and obey its text contract. Coloured variants reject null strings and reuse Text's conversion/Unicode/control/line behavior through ColoredText. No per-instance indicator selector is introduced. An explicit RGB/token on an ordinary message's ColoredText affects only its body, never its indicator. A reusable inherited-colour body resolves per placement; rendering does not mutate the description. See [[docs/presentation/components/text|Text and ColoredText]].

The message does not change exit status, throw an exception, execute recovery or infer task state. Colour-disabled output suppresses the variant's colours and direct RGB overrides equally. Existing standard token meanings and message layout remain fixed.

## Presentation

The preview compares the normal message, its coloured subtype, a custom body colour and a secondary body. Browser fixtures illustrate the contract without executing R3CLI.

### Colour tokens

| Part | Token or colour |
|---|---|
| Indicator in either type | `warning.symbol.foreground` |
| Ordinary string/Text body | `text.foreground` |
| ColoredWarning body or inherited ColoredText body | `warning.symbol.foreground` |
| Explicit Subtext body | `subtext.foreground` |
| Explicit ColoredText RGB/token | Its supplied colour/token; indicator unchanged |

### Layout

Messages form compact consecutive lists without a lower gap. Wrapped continuations align under the body where width permits. Coloured variants add no separators, margins, symbols or animation.

Shared wrapping, Unicode/control handling and collapsed margins are defined in [[docs/presentation/text-and-layout|Text and layout]]. BlankLine is additional block content.

## Preview

![[docs/assets/captures/warning.png]]

[Open interactive preview](../../assets/previews/warning.html)

### Preview source

```csharp
Output.Show(
    new Warning("Optional metadata is missing."),
    new ColoredWarning("Optional metadata is missing."),
    new Warning(new ColoredText("Custom body colour.", "#E879F9")),
    new Warning(new Subtext("Additional details.")));
```

## JSON representation

Schema definitions for [`warning`](../../schemas/presentation-component-v1.schema.json#/$defs/warning).

The `warning` kind carries a nested `body` description. `ColoredWarning` uses the same message kind and a `colored-text` body with inherited colour. Explicit body colours and Subtext remain visible in the body description.

```csharp
string json = new Warning("Optional metadata is missing.").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "warning",
    "body": {
      "kind": "text",
      "text": "Optional metadata is missing."
    }
  }
}
```

```csharp
string json = new ColoredWarning("Optional metadata is missing.").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "warning",
    "body": {
      "kind": "colored-text",
      "text": "Optional metadata is missing.",
      "colour": {
        "mode": "inherit"
      }
    }
  }
}
```
