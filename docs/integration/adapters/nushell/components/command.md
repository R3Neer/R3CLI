---
type: concept
---

# Command in Nushell

Represent a shell invocation as styled text. See [[docs/presentation/components/command|Command in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli command` keeps the supplied string as a reusable command component.

## API contract

```text
r3cli command <text: string> -> record
```

## Rules

Pass one string containing the command and its arguments. The resulting component is a presentation value. It can be shown inline or supplied as a diagnostic recovery.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli line 'Try: ' (r3cli command 'r3cli --help') | r3cli show)
r3cli close $view
```

The terminal displays the invocation alongside the prefix.
