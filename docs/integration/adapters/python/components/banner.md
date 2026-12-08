---
type: concept
---

# Banner in Python

Frame a standalone heading with two rules. See [[docs/presentation/components/banner|Banner]] for the C# contract and versioned JSON definition.

## Responsibilities

Frame a title using the same pattern for its upper and lower rules.

## API contract

```text
Banner(title, symbol=None)
```

## Rules

The same Symbol is used above and below. An omitted Symbol uses the default equals pattern. Help pages use their own section headings.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Banner, Symbol, Session

with Session():
    Banner('Inventory', Symbol('═')).show()
```

`Inventory` appears between two double-line rules.
