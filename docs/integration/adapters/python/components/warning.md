---
type: concept
---

# Warning in Python

Call attention to a recoverable issue. See [[docs/presentation/components/warning|Warning]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair a recoverable issue with the fixed warning symbol.

## API contract

```text
Warning(body: MessageBody | str)
ColoredWarning(body: str)
```

## Rules

A plain string uses ordinary text. The colored variant assigns the symbol's colour to the supplied string. Use Warning(ColoredText(...)) for a custom literal or token, and Subtext for supporting text.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ColoredWarning, Warning, View, Session

with Session():
    View(Warning('Two files skipped'), ColoredWarning('Two files skipped')).show()
```

Both messages show the warning symbol and the supplied text.
