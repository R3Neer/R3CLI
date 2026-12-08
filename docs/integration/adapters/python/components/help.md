---
type: concept
---

# Help in Python

Compose a help page and reusable syntax fragments. See [[docs/presentation/components/help|Help]] for the C# contract and versioned JSON definition.

## Responsibilities

Assemble usage syntax and authored sections into a help page.

## API contract

```text
Help(description, *sections)
HelpSection(id, title, *children, count=None)
page.select_sections(*ids)
page.configure(callback)
builder.add_content(section_id, *content)
builder.add_section(section, *, after=None)
OptionName(name), ArgumentName(name), SyntaxSequence(*items)
Optional(item), Repeated(item), Alternatives(*items)
```

## Rules

Build sections by ID or use UsageSection, SubcommandsSection, ParametersSection, OptionsSection, ExamplesSection, InputOutputSection and NotesSection. Selection preserves page order, suppresses the summary when IDs are supplied and rejects unknown IDs. Configure returns a new page. Write option names without leading hyphens. Command routing lives outside this presentation API.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ArgumentName, Command, Help, Optional, SyntaxSequence, UsageSection, Session

with Session():
    syntax = SyntaxSequence(Command('modpack project use'), Optional(ArgumentName('profile')))
    page = Help('Choose a project.', UsageSection(syntax))
    page.select_sections('usage').show()
```

The usage section shows `modpack project use [<profile>]`.
