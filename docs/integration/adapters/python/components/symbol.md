---
type: concept
---

# Symbol in Python

Supply a pattern to a component that owns the pattern's layout. See [[docs/presentation/components/symbol|Symbol]] for the C# contract and versioned JSON definition.

## Responsibilities

Supply a repeatable pattern or a frame to the component that controls its display.

## API contract

```text
Symbol(value: str)
```

## Rules

The value is a nonempty string pattern. A Symbol is input for a component such as Separator, TabLeader, Banner or Spinner. The receiving component determines repetition and width.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Separator, Symbol, Session

with Session():
    Separator(Symbol('─')).show()
```

A continuous horizontal rule uses the given line character.
