---
type: concept
---

# BlankLine in Nushell

Request one blank output row. See [[docs/presentation/components/blank-line|BlankLine in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli blank-line` creates an explicit spacer.

## API contract

```text
r3cli blank-line -> record
```

## Rules

Place the spacer among block components, for example within a View or Section. Line accepts inline components and cannot contain BlankLine.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli view 'First block' (r3cli blank-line) 'Second block' | r3cli show)
r3cli close $view
```

An empty row separates the two blocks.
