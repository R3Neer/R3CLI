---
type: template
---

# Adapter Component Template

Adapter component references use `type: concept`. The companion matches the filename and component grouping of the C# reference. Required sections cover purpose, responsibilities, the language-facing API contract, value and invocation rules, and one complete usage example. Add a structured-data subsection when the language-specific projection needs explanation. Link the C# reference for shared behavior and its versioned JSON definition.

## Document skeleton

```markdown
---
type: concept
---

# {{Component}} in {{Language}}

{{Purpose and link to the matching CSharp component reference}}

## Responsibilities

{{What the adapter exposes to the caller}}

## API contract

{{Language-specific signatures or command shapes}}

## Rules

{{Native inputs, return values, composition and language-specific defaults}}

## Example

{{One public API example with expected behavior}}
```
