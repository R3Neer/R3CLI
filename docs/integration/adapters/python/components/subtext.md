---
type: concept
---

# Subtext in Python

Show supporting text with the subtext role. See [[docs/presentation/components/subtext|Subtext]] for the C# contract and versioned JSON definition.

## Responsibilities

Mark supporting words with the configured subtext role inside a line or message.

## API contract

```text
Subtext(value)
Subtext.bind(source, format=None)
subtext.with_alignment(alignment)
```

## Rules

The constructor captures str(value). None becomes null. It fits in Line and can be the body of a symbol message. Alignment returns a copy. Use `bind` with a `State` to refresh mounted subtext on assignment.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Line, Subtext, Session

with Session():
    Line('Profile ', Subtext('(from cache)')).show()
```

The label and parenthetical note appear on the same line.
