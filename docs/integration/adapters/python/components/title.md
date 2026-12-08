---
type: concept
---

# Title in Python

Supply a standalone heading. See [[docs/presentation/components/title|Title]] for the C# contract and versioned JSON definition.

## Responsibilities

Mark text with the heading role outside a Section.

## API contract

```text
Title(value: str)
```

## Rules

The title uses the heading role. For a heading that owns children, use Section.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Title, View, Session

with Session():
    View(Title('Inventory'), '3 files').show()
```

`Inventory` appears as the heading above `3 files`.
