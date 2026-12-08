---
type: presentation-component
---

# Success

Success is a block message with a fixed indicator and a normal text body by default. ColoredSuccess derives from Success and uses the indicator's semantic colour for its whole body.

## Usage

```csharp
Output.Show(
    new Success("Configuration saved."),
    new ColoredSuccess("Configuration saved."),
    new Success(new ColoredText("Custom body colour.", "#E879F9")),
    new Success(new Subtext("Additional details.")));
```

Construction does not print. [[docs/presentation/output/README|Output]] owns Show and output lifetime.

## API contract

These are contract extracts, not implementation bodies or a compiling source file. The primary constructor preserves the IMessageBody overload and body named argument. The string overload constructs Text. Body remains the get-only property inherited from SymbolTextBase.

```csharp
public class Success(IMessageBody body) : SymbolTextBase(body)
{
    public Success(string body);
}

public sealed class ColoredSuccess(string body)
    : Success(new ColoredText(
        body ?? throw new ArgumentNullException(nameof(body))));
```

The ordinary class is inheritable so its coloured variant is a real subtype. ColoredSuccess exposes only its string constructor: there is no colour, token or IMessageBody argument, and base constructors are not inherited. Its inherited Body is a ColoredText with no explicit colour/token. For a deliberately different colour, construct Success with an explicit ColoredText.

Language adapters are documented for [[docs/integration/adapters/python/components/success|Python]], [[docs/integration/adapters/powershell/components/success|PowerShell]], [[docs/integration/adapters/nushell/components/success|Nushell]].

## Composition

Both classes use the same normal/ASCII Symbol and indicator token. The ordinary IMessageBody overload preserves Text, Subtext or ColoredText without recolouring explicit choices. ColoredSuccess supplies a body that inherits the symbol's effective colour. Neither class is inline or accepts arbitrary nested components.

```mermaid
classDiagram
    SymbolTextBase <|-- Success
    Success <|-- ColoredSuccess
    SymbolTextBase o-- IMessageBody : Body
    IMessageBody <|.. ColoredText
    ColoredSuccess ..> ColoredText : inherited colour
```

## Behavior and validation

Body must be non-null and obey its text contract. Coloured variants reject null strings and reuse Text's conversion/Unicode/control/line behavior through ColoredText. No per-instance indicator selector is introduced. An explicit RGB/token on an ordinary message's ColoredText affects only its body, never its indicator. A reusable inherited-colour body resolves per placement; rendering does not mutate the description. See [[docs/presentation/components/text|Text and ColoredText]].

The message does not change exit status, throw an exception, execute recovery or infer task state. Colour-disabled output suppresses the variant's colours and direct RGB overrides equally. Existing standard token meanings and message layout remain fixed.

## Presentation

The preview compares the normal message, its coloured subtype, a custom body colour and a secondary body. Browser fixtures illustrate the contract without executing R3CLI.

### Colour tokens

| Part | Token or colour |
|---|---|
| Indicator in either type | `success.symbol.foreground` |
| Ordinary string/Text body | `text.foreground` |
| ColoredSuccess body or inherited ColoredText body | `success.symbol.foreground` |
| Explicit Subtext body | `subtext.foreground` |
| Explicit ColoredText RGB/token | Its supplied colour/token; indicator unchanged |

### Layout

Messages form compact consecutive lists without a lower gap. Wrapped continuations align under the body where width permits. Coloured variants add no separators, margins, symbols or animation.

Shared wrapping, Unicode/control handling and collapsed margins are defined in [[docs/presentation/text-and-layout|Text and layout]]. BlankLine is additional block content.

## Preview

![[docs/assets/captures/success.png]]

[Open interactive preview](../../assets/previews/success.html)

### Preview source

```csharp
Output.Show(
    new Success("Configuration saved."),
    new ColoredSuccess("Configuration saved."),
    new Success(new ColoredText("Custom body colour.", "#E879F9")),
    new Success(new Subtext("Additional details.")));
```

## JSON representation

Schema definitions for [`success`](../../schemas/presentation-component-v1.schema.json#/$defs/success).

The `success` kind carries a nested `body` description. `ColoredSuccess` uses the same message kind and a `colored-text` body with inherited colour. Explicit body colours and Subtext remain visible in the body description.

```csharp
string json = new Success("Configuration saved.").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "success",
    "body": {
      "kind": "text",
      "text": "Configuration saved."
    }
  }
}
```

```csharp
string json = new ColoredSuccess("Configuration saved.").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "success",
    "body": {
      "kind": "colored-text",
      "text": "Configuration saved.",
      "colour": {
        "mode": "inherit"
      }
    }
  }
}
```
