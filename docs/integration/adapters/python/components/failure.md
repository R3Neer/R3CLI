---
type: concept
---

# Failure in Python

Report a failed outcome. See [[docs/presentation/components/failure|Failure]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair a failed outcome with the fixed failure symbol.

## API contract

```text
Failure(body: MessageBody | str)
ColoredFailure(body: str)
```

## Rules

A plain string uses ordinary text. The colored variant assigns the symbol's colour to the supplied string. Use Failure(ColoredText(...)) for a custom literal or token, and Subtext for supporting text.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ColoredFailure, Failure, View, Session

with Session():
    View(Failure('Could not read the file'), ColoredFailure('Could not read the file')).show()
```

Both messages show the failure symbol and the supplied text.
