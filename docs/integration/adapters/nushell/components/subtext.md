---
type: concept
---

# Subtext in Nushell

Build secondary text. See [[docs/presentation/components/subtext|Subtext in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli subtext` captures the display value and the optional alignment override.

## API contract

```text
r3cli subtext <value: any> [--alignment <string>] -> record
r3cli bound-subtext <state: record> <project: closure> [--alignment <string>] -> record
```

## Rules

Conversion follows [[docs/integration/adapters/nushell/components/text|Text]]. Use Subtext as its own block or inside an inline flow or message. A container governs alignment for embedded pieces. Use `r3cli bound-subtext` to project a value through [[docs/integration/adapters/nushell/bindings|observable state]].

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli info (r3cli subtext 'Using cached metadata') | r3cli show)
r3cli close $view
```

The Info marker keeps its own style and the body uses Subtext.
