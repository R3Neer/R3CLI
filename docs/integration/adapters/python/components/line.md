---
type: concept
---

# Line in Python

Compose inline fragments in order. See [[docs/presentation/components/line|Line]] for the C# contract and versioned JSON definition.

## Responsibilities

Keep ordered fragments together for terminal alignment and wrapping.

## API contract

```text
Line(*items)
line.with_alignment(alignment)
```

## Rules

Pass individual InlineContent values and strings or a single iterable of them. Strings become Text and the composer inserts no implicit spaces. BlankLine and block components belong outside Line.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Alignment, Line, Subtext, Session

with Session():
    Line('Profile ', Subtext('local')).with_alignment(Alignment.CENTER).show()
```

The line containing `Profile local` is centred.
