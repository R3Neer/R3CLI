---
type: concept
---

# TabLeader in PowerShell

Fill an inline gap up to a target column. See [[docs/presentation/components/tab-leader|TabLeader]] for the C# contract and versioned JSON definition.

## Responsibilities

Set the target for inline padding relative to the preceding text.

## API contract

```text
New-R3CliTabLeader <Width> [-Symbol <string>]
```

## Rules

Width is a nonnegative target in display cells. Earlier content reduces the remaining filler. Omit the pattern to fill with spaces.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$leader = New-R3CliTabLeader 16 -Symbol '.'
New-R3CliField Profile local -Separator $leader | Show-R3Cli | Out-Null
```

Dots fill the gap between `Profile` and `local`.
