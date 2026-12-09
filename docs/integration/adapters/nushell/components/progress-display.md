---
type: concept
---

# Progress Display in Nushell

Present a named task with a measurable total. See [[docs/presentation/components/progress-display|Progress Display in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli progress-display` captures a progress bar together with task state and optional content.

## API contract

```text
r3cli task-progress <completed: int> [total: int] [--unit <string>] -> record
r3cli show --task <display: record> [--output <string>] -> record
r3cli finish-task <handle: record> <outcome: string> [--progress <record>] [--diagnostic <record>] -> nothing
r3cli progress-display <title: string> ([completed: int] [total: int] | --progress <record>) [--unit <string>] [--state <string>] [--detail <string>] [--spinner <record>] [--diagnostic <record>] -> record
```

## Rules

The initial state defaults to `running`. Use a TaskProgress record with a known total or supply both counts positionally. Supply a fresh value on each replacement. The unit labels the counts and the renderer derives percentage from them. Finish a handle from `r3cli show --task` or a mounted stage with `succeeded`, `failed` or `cancelled`. Supply `--progress` when the final count differs from the last rendered count. It requires a known total. Only `failed` accepts a diagnostic. The outcome, count and optional diagnostic are published together, and the handle freezes.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let progress = (r3cli task-progress 2 10 --unit files)
let view = (r3cli progress-display 'Download' --progress $progress | r3cli show --task)
r3cli finish-task $view succeeded --progress (r3cli task-progress 10 10 --unit files)
```

The final view displays ten of ten files and success.
