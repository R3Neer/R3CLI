---
type: concept
---

# Stages Display in Nushell

Group related task displays under one heading. See [[docs/presentation/components/stages-display|Stages Display in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli stages-display` accepts Activity Display and Progress Display records in the desired order.

## API contract

```text
r3cli stages-display <title: string> [...stages: record] -> record
```

## Rules

The adapter wraps a bare task display in a stage view. To update a stage independently, pass a view created with `r3cli view --mount` containing one task display. Show the group and retrieve the task handle with `r3cli mounted-view`. Update it with one task display, or finish it with `r3cli finish-task`.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let prepare = (r3cli activity-display 'Prepare' --state pending)
let download = (r3cli view --mount (r3cli progress-display 'Download' 0 3 --state pending))
let view = (r3cli stages-display 'Build' $prepare $download | r3cli show)
let stage = (r3cli mounted-view $download)
r3cli finish-task $stage succeeded --progress (r3cli task-progress 3 3)
r3cli close $view
```

The tasks appear under Build in their supplied order.
