---
type: concept
---

# Text and ColoredText in Nushell

Build plain text or text with an explicit colour source. See [[docs/presentation/components/text|Text and ColoredText in C#]] for the shared behavior and JSON representation.

## Responsibilities

The adapter converts a Nushell value to display text and captures its optional alignment and colour choice.

## API contract

```text
r3cli text <value: any> [--alignment <string>] -> record
r3cli colored-text <value: any> [--colour <string> | --token <string>] [--alignment <string>] -> record
r3cli bound-text <state: record> <project: closure> [--alignment <string>] -> record
r3cli bound-colored-text <state: record> <project: closure> [--colour <string> | --token <string>] [--alignment <string>] -> record
```

## Rules

Strings are retained. The adapter converts scalar values with `into string`, uses NUON where that conversion is unavailable, and displays `null` for a null value. Alignment accepts `left`, `center`, `right` or `justify` when the component governs its own block. Omit both colour options to inherit the placement's colour. The bound factories project a native value through the same conversions. See [[docs/integration/adapters/nushell/bindings|State bindings]].

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli show (r3cli text 42 --alignment right) (r3cli colored-text 'Updated' --colour '#149F84'))
r3cli close $view
```

The renderer places the plain number at the right and draws the second line with the supplied RGB when colour is available.
