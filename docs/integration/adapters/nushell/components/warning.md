---
type: concept
---

# Warning in Nushell

Build a caution message with a fixed warning marker. See [[docs/presentation/components/warning|Warning in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli warning` builds the ordinary message record. `r3cli colored-warning` sets the body to inherit the marker colour.

## API contract

```text
r3cli warning <body: any> -> record
r3cli colored-warning <value: any> -> record
```

## Rules

A string becomes plain Text in the ordinary command. Body records may be Text, Subtext or ColoredText. For a custom body colour, pass `r3cli colored-text` with `--colour` or `--token` to the ordinary command. The message occupies its own block and has no effect on exit status.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli show (r3cli warning 'The profile is missing') (r3cli colored-warning 'The profile is missing'))
r3cli close $view
```

Both messages use the same marker. With colour enabled, the second also uses the marker's colour for its body.
