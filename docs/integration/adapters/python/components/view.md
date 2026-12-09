---
type: concept
---

# View in Python

Group ordered output under a root handle. See [[docs/presentation/components/view|View]] for the C# contract and versioned JSON definition.

## Responsibilities

Collect related fragments and give the caller a root handle to replace or close the group.

## API contract

```text
View(*content)
View.bind(source, build) -> View
view.handle -> ViewHandle
session.show(*content) -> ViewHandle | TaskHandle
handle.update(*content) -> ViewHandle
handle.close()
handle.remove()
```

## Rules

Strings become Text. A single iterable is accepted. A root handle belongs to its session. Close freezes it, and Remove invalidates it. Update a nested View through `view.handle` once it is mounted. A retained nested View keeps its current contents through parent replacement. `View.bind` builds a snapshot of its linked state at each assignment.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Field, View, Session

with Session():
    handle = View(Field('Files', 2), 'Running').show()
    handle.update(View(Field('Files', 3), 'Complete'))
    handle.close()
```

The replacement shows `Files: 3` and the handle is closed.
