---
type: concept
---

# Separator in Nushell

Fill a line with a divider. See [[docs/presentation/components/separator|Separator in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli separator` accepts a positional custom pattern and lets the renderer measure available terminal cells.

## API contract

```text
r3cli separator [symbol: string] -> record
```

## Rules

Omit the symbol to select the normal continuous rule. For fill within a line, use [[docs/integration/adapters/nushell/components/tab-leader|TabLeader]].

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli show (r3cli title 'Installed mods') (r3cli separator) 'No pending updates')
r3cli close $view
```

A separator runs across the available width below the title.
