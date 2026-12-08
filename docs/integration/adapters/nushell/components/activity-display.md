---
type: concept
---

# Activity Display in Nushell

Present a task whose completion has no numeric total. See [[docs/presentation/components/activity-display|Activity Display in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli activity-display` describes the title, task state and optional secondary content.

## API contract

```text
r3cli activity-display <title: string> [--state <string>] [--detail <string>] [--spinner <record>] [--diagnostic <record>] -> record
```

## Rules

The initial state defaults to `running`. Update the same root handle with an explicit replacement when task information changes. Close freezes the last state. Task execution remains in the caller.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli activity-display 'Checking dependencies' | r3cli show)
r3cli activity-display 'Checking dependencies' --state succeeded | r3cli update $view | ignore
r3cli close $view
```

The final presentation shows the task as succeeded.
