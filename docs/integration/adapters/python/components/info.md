---
type: concept
---

# Info in Python

Provide an informational message. See [[docs/presentation/components/info|Info]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair an informational message with the fixed information symbol.

## API contract

```text
Info(body: MessageBody | str)
ColoredInfo(body: str)
```

## Rules

A plain string uses ordinary text. The colored variant assigns the symbol's colour to the supplied string. Use Info(ColoredText(...)) for a custom literal or token, and Subtext for supporting text.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ColoredInfo, Info, View, Session

with Session():
    View(Info('Profile loaded from cache'), ColoredInfo('Profile loaded from cache')).show()
```

Both messages show an informational bullet.
