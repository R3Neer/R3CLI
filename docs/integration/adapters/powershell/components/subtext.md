---
type: concept
---

# Subtext in PowerShell

Show supporting text with the subtext role. See [[docs/presentation/components/subtext|Subtext]] for the C# contract and versioned JSON definition.

## Responsibilities

Mark supporting words with the configured subtext role inside a line or message.

## API contract

```text
New-R3CliSubtext [-Value] <object> [-Alignment <string>]
New-R3CliBoundSubtext <Source> [-Format <scriptblock>] [-Alignment <string>]
```

## Rules

The constructor captures text and uses the subtext role. A string supplied directly to a composite uses ordinary Text, so construct Subtext explicitly. Use `New-R3CliBoundSubtext` to refresh it when `Set-R3CliState` publishes a value.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliLine -Items @('Profile ', (New-R3CliSubtext '(from cache)')) |
    Show-R3Cli | Out-Null
```

The label and parenthetical note appear on the same line.
