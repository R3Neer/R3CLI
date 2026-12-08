---
type: concept
---

# LiteralBlock in Nushell

Show terminal output or copyable text as a literal block. See [[docs/presentation/components/literal-block|LiteralBlock in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli literal-block` takes a single string which may contain newline characters.

## API contract

```text
r3cli literal-block <content: string> -> record
```

## Rules

The renderer preserves the supplied literal lines. Local background and padding follow the presentation configuration and available terminal colour support.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let output = ['Name: demo' 'Files: 42'] | str join (char newline)
let view = (r3cli show (r3cli literal-block $output) 'End of example')
r3cli close $view
```

The two literal lines appear together, with a lower gap before the next component.
