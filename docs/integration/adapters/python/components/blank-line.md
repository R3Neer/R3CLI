---
type: concept
---

# BlankLine in Python

Request one deliberate empty output row. See [[docs/presentation/components/blank-line|BlankLine]] for the C# contract and versioned JSON definition.

## Responsibilities

Insert an explicit empty row between assembled blocks.

## API contract

```text
BlankLine()
```

## Rules

Use between block children of a View or Section. BlankLine is outside the inline vocabulary and stays distinct from automatic section margins.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import BlankLine, View, Session

with Session():
    View('Before', BlankLine(), 'After').show()
```

One empty row separates `Before` and `After`.
