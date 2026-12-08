---
type: concept
---

# Info in PowerShell

Provide an informational message. See [[docs/presentation/components/info|Info]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair an informational message with the fixed information symbol.

## API contract

```text
New-R3CliInfo <Body>
New-R3CliColoredText <Value> [-Colour <string> | -Token <string>]
```

## Rules

A plain string uses ordinary text. For the colored variant, construct the body with New-R3CliColoredText and omit its colour choice so the body inherits the symbol's colour. The same constructor accepts an explicit RGB literal or configured token.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliInfo 'Profile loaded from cache' | Show-R3Cli | Out-Null
New-R3CliInfo (New-R3CliColoredText 'Profile loaded from cache') |
    Show-R3Cli | Out-Null
```

Both messages show an informational bullet.
