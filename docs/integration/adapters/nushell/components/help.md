---
type: concept
---

# Help in Nushell

Compose a help page and describe its command syntax. See [[docs/presentation/components/help|Help in C#]] for the shared behavior and JSON representation.

## Responsibilities

The adapter exposes explicit Help, Help Section and usage syntax factories.

## API contract

```text
r3cli help [...sections: record] [--description <string>] -> record
r3cli help-section <id: string> <title: string> [...children: any] [--count <int>] -> record
r3cli option-name <name: string> -> record
r3cli argument-name <name: string> -> record
r3cli syntax-sequence [...items: any] -> record
r3cli optional <item: any> -> record
r3cli repeated <item: any> -> record
r3cli alternatives [...items: any] -> record
```

## Rules

Supply a stable section ID and a visible heading. A usage name is bare, for example `profile`, and its component adds `--` or angle brackets. Optional and Repeated wrap a piece, while Alternatives and Syntax Sequence combine pieces. The adapter renders the page supplied by the caller. Command discovery, argument parsing and built-in help selection are outside this presentation API.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let usage = (r3cli line 'tool ' (r3cli syntax-sequence (r3cli option-name 'profile') (r3cli optional (r3cli argument-name 'path'))))
let section = (r3cli help-section usage 'Usage' $usage)
let view = (r3cli help $section --description 'Inspect profiles.' | r3cli show)
r3cli close $view
```

The page shows its description and a Usage section containing `tool --profile [<path>]`.
