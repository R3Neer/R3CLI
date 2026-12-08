---
type: concept
---

# ProgressDisplay in Python

Show a named task with a known total. See [[docs/presentation/components/progress-display|ProgressDisplay]] for the C# contract and versioned JSON definition.

## Responsibilities

Present a named operation and its progress figures as one task snapshot.

## API contract

```text
TaskProgress(completed, total=None, unit=None)
ProgressDisplay(title, progress, detail=None, state='running', spinner=None, diagnostic=None)
```

## Rules

ProgressDisplay requires a TaskProgress with a total. Use a short unit string when helpful. Supply a fresh task snapshot via Update for new counts.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ProgressDisplay, TaskProgress, Session

with Session():
    handle = ProgressDisplay('Copying', TaskProgress(2, 5, 'files')).show()
    handle.update(ProgressDisplay('Copying', TaskProgress(5, 5, 'files'), state='succeeded'))
    handle.close()
```

The replacement changes `2/5 files` at 40% to `5/5 files` at 100%.
