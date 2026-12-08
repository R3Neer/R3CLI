---
type: concept
---

# ActivityDisplay in Python

Show one operation that has no known total. See [[docs/presentation/components/activity-display|ActivityDisplay]] for the C# contract and versioned JSON definition.

## Responsibilities

Display one task with an activity indicator and a declared outcome.

## API contract

```text
ActivityDisplay(title, detail=None, state='running', spinner=None, diagnostic=None)
```

## Rules

The session chooses the live or stable presentation. Pass a new snapshot through the root handle to signal completion. The facade does not poll Python callbacks for state.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ActivityDisplay, Session

with Session():
    handle = ActivityDisplay('Checking files').show()
    handle.update(ActivityDisplay('Checking files', state='succeeded'))
    handle.close()
```

The task moves from a running indicator to a success tick.
