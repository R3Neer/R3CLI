---
type: question
---

# Querying presentation from shell pipelines

## Question

How should a shell consumer find a presentation component, query its native values, and retain its presentation after a compatible selection?

## Context

Resume this design after Nushell reaches presentation parity and the Command System has an application entry point and command registration model. The JSON formats for presentation and structured results already provide useful baselines. Show-Tree offers a separate precedent: native rows are easy to filter, and lineage metadata lets the REPL redraw compatible subsets.

Consumers should be able to query data using ordinary shell operations. Named table rows expose their original field names and values. Positional rows remain positional. Line content is an ordered sequence of inline pieces. A lookup needs to distinguish an index among matching components from an index among the values inside one component.

## Alternatives

- Query the existing descriptions directly using structural paths such as `children` and `items`. For raw tree results, traverse `children` and filter node `data`.
- Expose component selection by kind and optional stable key. Open a single selection as its natural collection, such as named rows for a table or inline pieces for a line.
- Preserve presentation context separately for compatible filters. Tree subsets require a stable way to relate selected rows to their original nodes and hierarchy.

## Recommendation

Evaluate the following candidate syntax using Nushell first. These examples describe a design candidate.

```nu
$report | r3cli get table   | get size.0
$report | r3cli get table.0 | get size.0
$report | r3cli find table  | first | get size.0
$report | r3cli get line    | where kind == subtext
```

A singular lookup without an index should return one matching component's contents and identify ambiguity when more than one matches. A search should return a collection even when there is just one match. Decide the lookup scope, traversal order and stable-key rules explicitly. For retained tree presentation, decide how to handle missing ancestors, empty results and transformations that remove the information needed to identify nodes.

Keep application-owned inspection routes separate from shell integration. The discussed direction is to expose component help and inspection by default in applications that use the R3CLI Command System, with explicit opt-outs. Distribution and activation of Nushell and PowerShell integrations are separate choices. The appearance TOML remains for presentation preferences. Text-based consumers retain the JSON interface.

## Resolution criterion

Confirm the scope and cardinality rules on an output with one table, several tables and nested lines. Verify that native filters can keep a table or tree presentation when the selected rows are still identifiable. Define when to return ordinary shell values, including selection of a scalar, an empty result or mixed sources. Verify one Nushell path and one PowerShell path and specify how an application or user enables them.

## Affected documents

- [[docs/presentation/component-json|Component JSON representation]]
- [[docs/integration/structured-results|Structured results]]
- [[docs/integration/adapter-boundaries|Adapter boundaries]]
- [[docs/integration/local-artifacts|Local artifacts]]
- [[docs/command-system/command-tree|Command tree]]
