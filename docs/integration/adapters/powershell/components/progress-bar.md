---
type: concept
---

# ProgressBar in PowerShell

Show a determinate bar without a task heading. See [[docs/presentation/components/progress-bar|ProgressBar]] for the C# contract and versioned JSON definition.

## Responsibilities

Render the completed fraction of a known total as a standalone bar.

## API contract

```text
New-R3CliProgressBar <Completed> <Total>
```

## Rules

Both counts are nonnegative and Completed cannot exceed Total. Supply a new bar to Update-R3Cli to advance the visible group.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$handle = New-R3CliProgressBar 2 5 | Show-R3Cli
Update-R3Cli $handle (New-R3CliProgressBar 5 5) | Out-Null
$handle | Close-R3Cli
```

The replacement advances the bar from two fifths to full.
