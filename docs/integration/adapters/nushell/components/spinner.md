---
type: concept
---

# Spinner in Nushell

Show a changing inline symbol or a caller-selected frame. See [[docs/presentation/components/spinner|Spinner in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli spinner` captures the frame pattern and frame source for the renderer.

## API contract

```text
r3cli spinner [--interval-ms <int> | --index <int>] [--frames <list<string>>] -> record
```

## Rules

Choose a timed interval, or use a zero-based index for explicit selection. The default timed interval is 100 milliseconds. A running view animates when its output session permits motion. For a custom selection policy, compute the index in Nushell and update the view.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let marker = (r3cli spinner --index 1 --frames ['|' '/'])
let view = (r3cli line $marker ' Checking files' | r3cli show)
r3cli close $view
```

The selected frame is `/`, and it stays stable.
