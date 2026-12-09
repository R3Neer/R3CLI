---
type: concept
---

# Tree in Nushell

Construct a presentation tree with one root and ordered children. See [[docs/presentation/components/tree|Tree in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli tree-node` captures the line, named data and ordered children. `r3cli tree` wraps a root. `r3cli tree-from` projects one root value and its descendants.

## API contract

```text
r3cli tree-node <line: any> [...children: record] [--data <record>] [--max-children <int>] -> record
r3cli tree <root: record> -> record
r3cli tree-from <source: any> --data <closure> --children <closure> --presentation <closure> -> record
```

## Rules

The line argument accepts an existing Line, an inline component or a string. The renderer derives branch characters and adapts to narrow output. Each `r3cli tree-from` closure receives the current source value. The data closure returns a record, the children closure returns the ordered source values for the next level, and the presentation closure returns a Line, an inline component or a string.

## Structured data

`r3cli to-json` exports the visible lines and hierarchy. `r3cli to-json-tree-result` exports the same hierarchy as records with `data` and `children` fields. The `data` record includes the original named values for that node.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let source = {name: workspace, size: 4kib, children: [{name: profile.toml, size: 4kib, children: []}]}
let tree = (r3cli tree-from $source
    --data {|item| {name: $item.name, size: $item.size} }
    --children {|item| $item.children }
    --presentation {|item| $item.name })
let view = ($tree | r3cli show)
r3cli close $view
```

The output shows `workspace` as the root and `profile.toml` as its child.
