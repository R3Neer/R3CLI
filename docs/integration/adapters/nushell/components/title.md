---
type: concept
---

# Title in Nushell

Build a single-line title styled with the title token. See [[docs/presentation/components/title|Title in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli title` creates a title block that can be shown by itself or grouped with other components.

## API contract

```text
r3cli title <text: string> -> record
```

## Rules

The content is single-line. Use a Section when the heading should govern child content and a divider.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let view = (r3cli show (r3cli title 'Build summary') (r3cli text 'Three artefacts'))
r3cli close $view
```

The title appears above the summary text.
