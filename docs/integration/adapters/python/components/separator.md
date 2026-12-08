---
type: concept
---

# Separator in Python

Draw a standalone horizontal divider. See [[docs/presentation/components/separator|Separator]] for the C# contract and versioned JSON definition.

## Responsibilities

Provide a standalone rule that fills the space allocated by the renderer.

## API contract

```text
Separator(symbol=None)
```

## Rules

Omit the Symbol for the default continuous rule. For a custom rule, supply a Symbol to repeat across the available cells.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Separator, Symbol, View, Session

with Session():
    View('Before', Separator(Symbol('─')), 'After').show()
```

A rule separates `Before` and `After`.
