---
type: concept
---

# View in Nushell

Group presentation components in display order. See [[docs/presentation/components/view|View in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli view` creates a group record. `r3cli show` returns the root handle for the placement. Mark a nested view with `--mount` to give it its own handle.

## API contract

```text
r3cli view [...children: any] [--mount] -> record
r3cli bound-view <state: record> <build: closure> -> record
r3cli show [...content: any] [--output <string>] [--session <record>] -> record
r3cli mounted-view [view: record] [--session <record>] -> record
r3cli update <handle: record> [ ...content: any ] -> record
r3cli close [handle: record] -> nothing
r3cli remove [handle: record] -> nothing
```

## Rules

Strings become Text. Show and Update accept piped content as well as arguments. Close and Remove accept a piped or positional handle. Use the same handle to replace, freeze or remove a group in the same session. After showing a parent, pass its original mounted view record to `r3cli mounted-view`, positionally or through the pipeline. Show and Mounted View accept `--session` to select an open session. Update, Close and Remove follow the handle's original session even after the default changes. Including that same view in a parent update preserves the child's handle and live contents. Closing a parent freezes its mounted descendants. Removing a parent or omitting a child from a parent replacement removes the corresponding nested handles. Place `r3cli bound-view` inside a mounted view when its dynamic content needs its own removable group. See [[docs/integration/adapters/nushell/bindings|State bindings]].

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let status = (r3cli view --mount 'Starting')
let parent = (r3cli section 'Report' $status | r3cli show --output stdout)
let child = (r3cli mounted-view $status)
'Ready' | r3cli update $child | ignore
r3cli close $parent
```

The child receives the replacement inside the report. The parent then freezes the whole group.
