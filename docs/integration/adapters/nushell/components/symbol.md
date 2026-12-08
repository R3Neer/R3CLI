---
type: concept
---

# Symbol in Nushell

Supply a pattern for a presentation component to use. See [[docs/presentation/components/symbol|Symbol in C#]] for the shared behavior and JSON representation.

## Responsibilities

In Nushell, owners take plain strings for symbol arguments.

## API contract

```text
<pattern: string>
r3cli separator [symbol: string]
r3cli banner <title: string> [--symbol <string>]
r3cli spinner [--frames <list<string>>]
```

## Rules

Supply the pattern in the owning constructor. Separators may repeat a pattern while spinner frames are individual symbols. Validation depends on the owner. Symbols have no standalone render command or factory.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli show (r3cli banner 'Report' --symbol '=') (r3cli separator '─'))
r3cli close $view
```

The banner repeats `=` in both rules, and the standalone separator repeats `─`.
