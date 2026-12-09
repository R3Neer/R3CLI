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
r3cli help-select-sections <help: record> [...ids: string] -> record
r3cli help-configure <help: record> <configure: closure> -> record
r3cli help-add-content <help: record> <id: string> [...content: any] -> record
r3cli help-add-section <help: record> <section: record> [--after <string>] -> record
r3cli option-name <name: string> -> record
r3cli argument-name <name: string> -> record
r3cli syntax-sequence [...items: any] -> record
r3cli optional <item: any> -> record
r3cli repeated <item: any> -> record
r3cli alternatives [...items: any] -> record
```

## Rules

Supply a stable section ID and a visible heading. A usage name is bare, for example `profile`, and its component adds `--` or angle brackets. Optional and Repeated wrap a piece, while Alternatives and Syntax Sequence combine pieces. Use `help-configure` to customize an authored page with a closure that receives and returns the page. `help-add-content` appends to a section by ID, materializing a standard section if needed. `help-add-section` appends a new section or places it after the named section. `help-select-sections` takes IDs, keeps their order in the page and suppresses the introduction for a partial selection. Selecting again uses the full page as the source. Call it without IDs to restore the full page. Use `help-configure` on a selection to modify the full page and preserve that selection. The Command System design covers generating help from command definitions and routing help options.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let usage = (r3cli line 'tool ' (r3cli syntax-sequence (r3cli option-name 'profile') (r3cli optional (r3cli argument-name 'path'))))
let section = (r3cli help-section usage 'Usage' $usage)
let page = (r3cli help $section --description 'Inspect profiles.')
let page = (r3cli help-configure $page {|help|
    r3cli help-add-content $help examples 'tool --profile demo'
})
let view = (r3cli help-select-sections $page usage examples | r3cli show)
r3cli close $view
```

The page shows the selected Usage and Examples sections.
