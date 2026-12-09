---
type: concept
---

# State bindings in Nushell

## Responsibilities

State holds a native Nushell value. A binding projects that value into a presentation component. The Nushell engine evaluates the projection closure, and the plugin sends its rendered result to the C# session.

## API contract

```text
r3cli state <value: any> -> record
r3cli get-state [state: record] -> any
r3cli set-state <state: record> <value: any> -> nothing
r3cli release-state [state: record] -> nothing
```

The binding factories are defined in the [[docs/integration/adapters/nushell/components/text|Text and ColoredText]], [[docs/integration/adapters/nushell/components/subtext|Subtext]], [[docs/integration/adapters/nushell/components/field|Field]] and [[docs/integration/adapters/nushell/components/view|View]] references.

## Rules

Pass the state handle and a closure accepting one argument, the current native state value. For Text, Subtext, ColoredText and Field, return the value to display. For View, return a component, a list of components or strings, or an empty list. Closures can build presentation and read state with `r3cli get-state`. Other R3CLI plugin commands are unavailable during a projection. Captured Nushell values remain available to the closure.

The plugin evaluates each occurrence when its component is shown or exported. An export captures the current presentation without registering an observer. Each `r3cli set-state` call evaluates the mounted occurrences and sends one batch per affected session. A session that rejects its batch keeps its last accepted presentation, and other sessions can still accept their batches. The new state remains available to the caller.

Closing a group freezes its bound content. Removing the group or replacing that content detaches the affected occurrences. Construct any independently mounted views or additional bindings outside the projection. State handles belong to the plugin instance. After their last view closes, use `r3cli release-state` to free their values. State handles that have not been released remain usable until the plugin shuts down.

## Example

```nu
use ./nushell/r3cli/presentation.nu *

let delivery = (r3cli state {checked: 1, bytes: 2kib})
let report = (r3cli show (r3cli bound-view $delivery {|current|
    [
        (r3cli line 'Checked: ' (r3cli subtext $current.checked))
        (r3cli field 'Read' $current.bytes)
    ]
}))
r3cli set-state $delivery {checked: 2, bytes: 4kib}
r3cli close $report
r3cli release-state $delivery
```
