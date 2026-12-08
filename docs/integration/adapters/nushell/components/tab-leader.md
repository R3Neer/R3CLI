---
type: concept
---

# TabLeader in Nushell

Fill the space up to a target column within a line. See [[docs/presentation/components/tab-leader|TabLeader in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli tab-leader` captures a target width and an optional repeating symbol.

## API contract

```text
r3cli tab-leader <width: int> [symbol: string] -> record
```

## Rules

Width is a target terminal column measured in cells. Omitting the symbol supplies spaces. If the preceding text already reaches the target, a single ordinary space separates it from the next part.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli line 'Profile' (r3cli tab-leader 18 '.') 'Demo' | r3cli show)
r3cli close $view
```

Dots fill the gap up to the value.
