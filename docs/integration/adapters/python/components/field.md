---
type: concept
---

# Field in Python

Display a single labelled value. See [[docs/presentation/components/field|Field]] for the C# contract and versioned JSON definition.

## Responsibilities

Keep the label, value and optional padding together as one display item.

## API contract

```text
Field(label, value, separator=None)
Field.bind(label, source, separator=None)
```

## Rules

The value becomes display text. Portable semantic values use the bridge's default presentation. An optional TabLeader controls the gap. Use `Field.bind` to keep the value in sync with a `State`.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ByteSize, Field, Symbol, TabLeader, Session

with Session():
    Field('Size', ByteSize(2048), TabLeader(12, Symbol('.'))).show()
```

The label and value appear on one line, with dots filling the gap.
