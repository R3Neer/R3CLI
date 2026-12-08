---
type: concept
---

# Success in PowerShell

Report a successful outcome. See [[docs/presentation/components/success|Success]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair a successful outcome with the fixed success symbol.

## API contract

```text
New-R3CliSuccess <Body>
New-R3CliColoredText <Value> [-Colour <string> | -Token <string>]
```

## Rules

A plain string uses ordinary text. For the colored variant, construct the body with New-R3CliColoredText and omit its colour choice so the body inherits the symbol's colour. The same constructor accepts an explicit RGB literal or configured token.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliSuccess 'Project loaded' | Show-R3Cli | Out-Null
New-R3CliSuccess (New-R3CliColoredText 'Project loaded') |
    Show-R3Cli | Out-Null
```

Both messages show a success tick.
