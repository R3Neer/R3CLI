---
type: concept
---

# Section in Python

Group content under a heading. See [[docs/presentation/components/section|Section]] for the C# contract and versioned JSON definition.

## Responsibilities

Declare a titled group and let the renderer supplies its heading depth, rules and indentation.

## API contract

```text
Section(title, *children, count=None)
```

## Rules

Children may include strings and nested Sections. The shared renderer derives the heading level from nesting. An optional number prefixes the heading; use count= for clarity.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Field, Section, Session

with Session():
    Section('Scan', Section('Files', Field('Checked', 3)), count=1).show()
```

The outer heading has a numeric prefix and the inner heading is indented.
