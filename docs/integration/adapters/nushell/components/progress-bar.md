---
type: concept
---

# Progress Bar in Nushell

Display a known completed count against a total. See [[docs/presentation/components/progress-bar|Progress Bar in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli progress-bar` captures the two counts and lets the renderer size the visual bar.

## API contract

```text
r3cli progress-bar <completed: int> <total: int> -> record
```

## Rules

Use nonnegative integer counts, with `completed` less than or equal to `total`. Zero of zero shows an empty workload as complete. To add a title, unit and task state, use [[docs/integration/adapters/nushell/components/progress-display|Progress Display]].

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli progress-bar 3 10 | r3cli show)
r3cli close $view
```

The output shows the bar filled to roughly three tenths of its width.
