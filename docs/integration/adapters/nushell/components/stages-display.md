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

The adapter wraps each supplied task in a stage view. Use the returned root handle and reconstruct the group to update a stage from Nushell. The Nushell plugin exposes only the root handle.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let prepare = (r3cli activity-display 'Prepare' --state pending)
let download = (r3cli progress-display 'Download' 0 3 --state pending)
let view = (r3cli stages-display 'Build' $prepare $download | r3cli show)
r3cli close $view
```

The tasks appear under Build in their supplied order.
