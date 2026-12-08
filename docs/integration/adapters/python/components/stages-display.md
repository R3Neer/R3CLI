---
type: concept
---

# StagesDisplay in Python

Show several related operations as a single display. See [[docs/presentation/components/stages-display|StagesDisplay]] for the C# contract and versioned JSON definition.

## Responsibilities

Lay out child task snapshots in the order supplied by the caller.

## API contract

```text
StagesDisplay(title, *stages)
```

## Rules

A stage is ActivityDisplay or ProgressDisplay. Supply stages as positional values or a single iterable. The adapter exposes the root handle, so replace the root to change an individual stage.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ActivityDisplay, ProgressDisplay, StagesDisplay, TaskProgress, Session

with Session():
    StagesDisplay('Import', ActivityDisplay('Scan', state='succeeded'),
                  ProgressDisplay('Copy', TaskProgress(2, 5))).show()
```

`Scan` appears as complete and `Copy` appears at 40%.
