---
type: concept
---

# Tree in Nushell

Construct a presentation tree with one root and ordered children. See [[docs/presentation/components/tree|Tree in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli tree-node` describes the line and child nodes. `r3cli tree` wraps the root for presentation.

## API contract

```text
r3cli tree-node <line: any> [...children: record] -> record
r3cli tree <root: record> -> record
```

## Rules

The line argument accepts an existing Line, an inline component or a string. The renderer derives branch characters and adapts to narrow output. The Nushell constructor accepts the nested record form; the C# `Tree.From` projection has no corresponding Nushell factory.

## Structured data

The presentation record describes the visible lines and hierarchy. Retain the source records for filtering or export as a structured result when per-node fields matter.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let leaf = (r3cli tree-node (r3cli subtext 'profile.toml'))
let root = (r3cli tree-node 'workspace' $leaf)
let view = (r3cli tree $root | r3cli show)
r3cli close $view
```

The output shows `workspace` as the root and `profile.toml` as its child.
