---
type: concept
---

# Text in Python

Capture a value as ordinary text. See [[docs/presentation/components/text|Text]] for the C# contract and versioned JSON definition.

## Responsibilities

Capture the display string and select ordinary text, a literal colour, a named token, or an inherited colour.

## API contract

```text
Text(value)
ColoredText(value, colour=None)
ColoredText.from_token(value, token)
Text.bind(source, format=None)
ColoredText.bind(source, colour=None, format=None)
ColoredText.bind_from_token(source, token, format=None)
text.with_alignment(alignment)
```

## Rules

Text and ColoredText capture str(value) at construction. None is displayed as null. Use an RGB literal such as #B75A40, a configured token, or inherited colour from the containing message. Alignment returns a copy. Use `bind` with a `State` to update mounted text on assignment. Bound text fits in a `Line`, message body or table cell.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ColoredText, Line, Session

with Session():
    Line('Status ', ColoredText.from_token('ready', 'success.symbol.foreground')).show()
```

The output reads `Status ready`. The configured success colour applies to `ready` when colour is enabled.
