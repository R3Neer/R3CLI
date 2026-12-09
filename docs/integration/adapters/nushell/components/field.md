---
type: concept
---

# Field in Nushell

Display a label and its value together. See [[docs/presentation/components/field|Field in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli field` converts the value to display text and accepts an optional TabLeader.

## API contract

```text
r3cli field <label: string> <value: any> [separator: record] -> record
r3cli bound-field <label: string> <state: record> <project: closure> [separator: record] -> record
```

## Rules

The separator is a third positional argument. Reuse a TabLeader with the same target to align neighbouring values. A native or tagged semantic value uses the shared Field formatting. The exported Field contains display text. Use a Table or structured result to retain data for filtering. Use `r3cli bound-field` to project a changing value from [[docs/integration/adapters/nushell/bindings|observable state]].

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let leader = (r3cli tab-leader 14 '.')
let view = (r3cli show (r3cli field 'Size' 4kib $leader) (r3cli field 'Mode' 'Safe' $leader))
r3cli close $view
```

Both values start at the same target column.
