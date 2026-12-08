---
type: concept
---

# Title in PowerShell

Supply a standalone heading. See [[docs/presentation/components/title|Title]] for the C# contract and versioned JSON definition.

## Responsibilities

Mark text with the heading role outside a Section.

## API contract

```text
New-R3CliTitle <Text>
```

## Rules

The title uses the heading role. Use New-R3CliSection when a heading owns children.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliView -Children @((New-R3CliTitle 'Inventory'), '3 files') |
    Show-R3Cli | Out-Null
```

`Inventory` appears as the heading above `3 files`.
