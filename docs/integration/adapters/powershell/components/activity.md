---
type: concept
---

# Activity in PowerShell

Announce ongoing work. See [[docs/presentation/components/activity|Activity]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair an ongoing action with its fixed activity symbol.

## API contract

```text
New-R3CliActivity <Body>
New-R3CliColoredActivity <Body>
New-R3CliColoredText <Value> [-Colour <string> | -Token <string>]
```

## Rules

A plain string uses ordinary text. `New-R3CliColoredActivity` gives a string the activity symbol's colour. Use `New-R3CliActivity` with `New-R3CliColoredText` to specify an RGB literal or configured token.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliActivity 'Checking files' | Show-R3Cli | Out-Null
New-R3CliActivity (New-R3CliColoredText 'Checking files') |
    Show-R3Cli | Out-Null
```

Both messages show an activity arrow.
