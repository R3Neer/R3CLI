---
type: concept
---

# Command in Python

Display a command fragment as inline content. See [[docs/presentation/components/command|Command]] for the C# contract and versioned JSON definition.

## Responsibilities

Mark command text for inline presentation and usage examples.

## API contract

```text
Command(value: str)
```

## Rules

Use for the text of a command or usage example. It is an inline component for Line and a diagnostic's recovery hint. Command execution belongs to the calling application.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Command, Line, Session

with Session():
    Line('Try ', Command('modpack project list')).show()
```

`modpack project list` appears on the same line as `Try`.
