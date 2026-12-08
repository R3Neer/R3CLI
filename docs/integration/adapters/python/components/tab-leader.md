---
type: concept
---

# TabLeader in Python

Fill an inline gap up to a target column. See [[docs/presentation/components/tab-leader|TabLeader]] for the C# contract and versioned JSON definition.

## Responsibilities

Set the target for inline padding relative to the preceding text.

## API contract

```text
TabLeader(width=0, symbol=None)
```

## Rules

Width is a target in display cells measured from the start of the logical line. Earlier content on the line reduces the remaining filler. The omitted Symbol fills with spaces. If the preceding content reaches the target, the filler still includes a space.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Field, Symbol, TabLeader, Session

with Session():
    Field('Profile', 'local', TabLeader(16, Symbol('.'))).show()
```

Dots fill the gap between `Profile` and `local`.
