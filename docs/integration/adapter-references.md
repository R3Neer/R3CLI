---
type: concept
---

# Adapter component references

Each supported language has a companion reference for each Presentation Component page. The companion shows that language's public API and links back to the C# contract. The C# reference remains the authority for component behavior and versioned presentation JSON.

## Responsibilities

| Owner | Responsibility |
|---|---|
| C# component reference | Define shared semantics, validation, layout, examples and presentation JSON |
| Adapter companion | Document the language-facing signatures, native values, invocation and adapter-specific behavior |
| Integration reference | Define shared bridge and result contracts |

## Rules

Use matching filenames under `docs/integration/adapters/python/components`, `docs/integration/adapters/powershell/components` and `docs/integration/adapters/nushell/components`. Keep supporting values and variants with the same component as in the main reference. A companion and its C# reference link to each other. Use the [[docs/templates/adapter-component|Adapter Component Template]] and complete a page when its language-facing contract is defined.

Python uses classes with conventional class names and methods such as `show`, `update` and `to_json`. PowerShell exposes module commands in verb-noun form with named parameters. A compatible CLR assembly can be an integration route for that module. Nushell uses namespaced commands and native records that compose in a pipeline. The backend remains responsible for component validation, capture and layout. Facades expose construction, composition and use of existing components.

## Example

A Warning companion would show how to build a warning and show it within the host's session. Illustrative forms use the same component and action.

```python
Warning("Two files skipped").show()
```

```powershell
New-R3CliWarning 'Two files skipped' | Show-R3Cli
```

```nu
r3cli warning 'Two files skipped' | r3cli show
```

The implementation route can vary while the public invocation remains natural to the language.
