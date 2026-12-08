---
type: concept
---

# Banner in Nushell

Frame a title with top and bottom rules. See [[docs/presentation/components/banner|Banner in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli banner` constructs a standalone banner and accepts one custom pattern for both rules.

## API contract

```text
r3cli banner <title: string> [--symbol <string>] -> record
```

## Rules

The title occupies a single line. The default pattern is `=`. Help pages have their own heading and spacing rules.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli banner 'Build report' --symbol '*' | r3cli show)
r3cli close $view
```

Both banner rules repeat `*` across the available width.
