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
stages.stage_at(index) -> TaskHandle
task.update(display)
task.succeed(*, progress=None)
task.fail(diagnostic=None, *, progress=None)
task.cancel(*, progress=None)
```

## Rules

A stage is ActivityDisplay or ProgressDisplay. Supply stages as positional values or a single iterable. Use `stage_at` to reserve a handle for an individual stage. Once the group is mounted, update that stage by handle or finish it with an explicit outcome. Finishing freezes the task at its last counts and detail. Supply a `TaskProgress` with a known total to publish final counts and the outcome together.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ActivityDisplay, ProgressDisplay, StagesDisplay, TaskProgress, Session

with Session():
    stages = StagesDisplay('Import', ActivityDisplay('Scan'),
                           ProgressDisplay('Copy', TaskProgress(2, 5)))
    stages.show()
    stages.stage_at(0).succeed()
```

`Scan` appears as complete and `Copy` appears at 40%.
