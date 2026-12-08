---
type: concept
---

# Success in Python

Report a successful outcome. See [[docs/presentation/components/success|Success]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair a successful outcome with the fixed success symbol.

## API contract

```text
Success(body: MessageBody | str)
ColoredSuccess(body: str)
```

## Rules

A plain string uses ordinary text. The colored variant assigns the symbol's colour to the supplied string. Use Success(ColoredText(...)) for a custom literal or token, and Subtext for supporting text.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ColoredSuccess, Success, View, Session

with Session():
    View(Success('Project loaded'), ColoredSuccess('Project loaded')).show()
```

Both messages show a success tick.
