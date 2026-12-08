---
type: concept
---

# ProgressBar in Python

Show a determinate bar without a task heading. See [[docs/presentation/components/progress-bar|ProgressBar]] for the C# contract and versioned JSON definition.

## Responsibilities

Render the completed fraction of a known total as a standalone bar.

## API contract

```text
ProgressBar(completed, total)
```

## Rules

Both counts are signed-64-bit nonnegative integers. Completed cannot exceed the total. Update the root with a new bar when the count changes.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ProgressBar, Session

with Session():
    handle = ProgressBar(2, 5).show()
    handle.update(ProgressBar(5, 5))
    handle.close()
```

The replacement advances the bar from two fifths to full.
