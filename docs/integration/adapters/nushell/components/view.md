---
type: concept
---

# View in Nushell

Group presentation components in display order. See [[docs/presentation/components/view|View in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli view` creates a group record. `r3cli show` mounts it and returns the root handle for that placement.

## API contract

```text
r3cli view [...children: any] -> record
r3cli show [ ...content: any ] -> record
r3cli update <handle: record> [ ...content: any ] -> record
r3cli close [handle: record] -> nothing
r3cli remove [handle: record] -> nothing
```

## Rules

Strings become Text. Show and Update accept piped content as well as arguments. Close and Remove accept a piped or positional handle. Use the same handle to replace, freeze or remove the root group in the same session. Nested handles are internal to the host.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli view (r3cli title 'Report') 'Starting' | r3cli show)
r3cli view (r3cli title 'Report') 'Ready' | r3cli update $view | ignore
r3cli close $view
```

The same root group receives the replacement and then freezes.
