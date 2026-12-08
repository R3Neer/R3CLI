---
type: concept
---

# Failure in Nushell

Build a failure message with a fixed failure marker. See [[docs/presentation/components/failure|Failure in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli failure` builds the ordinary message record. `r3cli colored-failure` sets the body to inherit the marker colour.

## API contract

```text
r3cli failure <body: any> -> record
r3cli colored-failure <value: any> -> record
```

## Rules

A string becomes plain Text in the ordinary command. Body records may be Text, Subtext or ColoredText. For a custom body colour, pass `r3cli colored-text` with `--colour` or `--token` to the ordinary command. The message occupies its own block and has no effect on exit status.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli show (r3cli failure 'The download failed') (r3cli colored-failure 'The download failed'))
r3cli close $view
```

Both messages use the same marker. With colour enabled, the second also uses the marker's colour for its body.
