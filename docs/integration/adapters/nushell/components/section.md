---
type: concept
---

# Section in Nushell

Group a heading and its child blocks. See [[docs/presentation/components/section|Section in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli section` accepts a title, variadic child pieces and an optional count.

## API contract

```text
r3cli section <title: string> [...children: any] [--count <int>] -> record
```

## Rules

Strings become Text. Nest a section by passing its record as a child. The renderer derives indentation, separator and spacing from the hierarchy and displays a supplied count before the title.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let inputs = (r3cli section 'Inputs' 'profile.toml')
let view = (r3cli section 'Build' $inputs --count 1 | r3cli show)
r3cli close $view
```

The output displays a numbered heading followed by the nested Inputs section.
