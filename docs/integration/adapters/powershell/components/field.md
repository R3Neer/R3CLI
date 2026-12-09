---
type: concept
---

# Field in PowerShell

Display a single labelled value. See [[docs/presentation/components/field|Field]] for the C# contract and versioned JSON definition.

## Responsibilities

Keep the label, value and optional padding together as one display item.

## API contract

```text
New-R3CliField <Label> [<Value>] [-Separator <TabLeader record>]
New-R3CliBoundField <Label> <Source> [-Separator <TabLeader record>]
```

## Rules

Ordinary values become display text. Semantic values from `New-R3CliSemanticValue` and supported native values such as `TimeSpan` use the shared default presentation. The optional separator comes from `New-R3CliTabLeader`. A bound field keeps its label and separator and formats each value published by `Set-R3CliState`.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$leader = New-R3CliTabLeader 12 -Symbol '.'
New-R3CliField Files 3 -Separator $leader | Show-R3Cli | Out-Null
```

The label and value appear on one line, with dots filling the gap.
