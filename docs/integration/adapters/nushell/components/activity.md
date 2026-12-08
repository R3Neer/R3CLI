---
type: concept
---

# Activity in Nushell

Build a work-in-progress message with a static activity marker. See [[docs/presentation/components/activity|Activity in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli activity` builds the ordinary message record. `r3cli colored-activity` sets the body to inherit the marker colour.

## API contract

```text
r3cli activity <body: any> -> record
r3cli colored-activity <value: any> -> record
```

## Rules

A string becomes plain Text in the ordinary command. Body records may be Text, Subtext or ColoredText. For a custom body colour, pass `r3cli colored-text` with `--colour` or `--token` to the ordinary command. The message occupies its own block and has no effect on exit status. Use [[docs/integration/adapters/nushell/components/activity-display|Activity Display]] for changing task state.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli show (r3cli activity 'Resolving dependencies') (r3cli colored-activity 'Resolving dependencies'))
r3cli close $view
```

Both messages use the same marker. With colour enabled, the second also uses the marker's colour for its body.
