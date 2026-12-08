---
type: concept
---

# BlankLine in PowerShell

Request one deliberate empty output row. See [[docs/presentation/components/blank-line|BlankLine]] for the C# contract and versioned JSON definition.

## Responsibilities

Insert an explicit empty row between assembled blocks.

## API contract

```text
New-R3CliBlankLine
```

## Rules

Place it between block children. It cannot be passed to Line.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliView -Children @('Before', (New-R3CliBlankLine), 'After') |
    Show-R3Cli | Out-Null
```

One empty row separates `Before` and `After`.
