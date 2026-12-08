---
type: concept
---

# Separator in PowerShell

Draw a standalone horizontal divider. See [[docs/presentation/components/separator|Separator]] for the C# contract and versioned JSON definition.

## Responsibilities

Provide a standalone rule that fills the space allocated by the renderer.

## API contract

```text
New-R3CliSeparator [-Symbol <string>]
```

## Rules

Omit Symbol for the default continuous rule. Supply a string pattern for a custom rule.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliView -Children @('Before', (New-R3CliSeparator), 'After') |
    Show-R3Cli | Out-Null
```

A rule separates `Before` and `After`.
