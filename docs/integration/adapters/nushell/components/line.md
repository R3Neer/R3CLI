---
type: concept
---

# Line in Nushell

Compose inline pieces into one logical line. See [[docs/presentation/components/line|Line in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli line` accepts variadic inline records and strings in display order. `r3cli inline` groups reusable pieces within a line or an inline position such as a table cell.

## API contract

```text
r3cli inline [...items: any] -> record
r3cli line [...items: any] [--alignment <string>] -> record
```

## Rules

Strings become Text. Pass a Nushell list with the spread operator to use its items as arguments. The logical line can wrap to several physical rows, applying its own alignment when it governs the block.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let parts = ['Status: ' (r3cli subtext 'cached')]
let status = (r3cli inline ...$parts)
let view = (r3cli line $status --alignment center | r3cli show)
r3cli close $view
```

The two pieces share a centered line and retain their individual styles when supported.
