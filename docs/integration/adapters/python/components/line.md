---
type: concept
---

# Line and Inline in Python

Compose inline fragments in order. See [[docs/presentation/components/line|Line]] for the C# contract and versioned JSON definition.

## Responsibilities

Keep ordered fragments together for terminal alignment and wrapping.

## API contract

```text
Inline(*items)
Line(*items)
line.with_alignment(alignment)
```

## Rules

Pass individual InlineContent values and strings or a single iterable of them. Strings become Text and the composer inserts no implicit spaces. An `Inline` group can be nested and reused as a single piece in a line or table cell. The enclosing component determines wrapping and alignment. `BlankLine` and other blocks belong outside both constructors.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Alignment, Inline, Line, Subtext, Session

with Session():
    profile = Inline('Profile ', Subtext('local'))
    Line(profile).with_alignment(Alignment.CENTER).show()
```

The line containing `Profile local` is centred.
