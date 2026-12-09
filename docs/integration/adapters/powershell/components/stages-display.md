---
type: concept
---

# StagesDisplay in PowerShell

Show several related operations as a single display. See [[docs/presentation/components/stages-display|StagesDisplay]] for the C# contract and versioned JSON definition.

## Responsibilities

Lay out independently addressable child tasks in the order supplied by the caller.

## API contract

```text
New-R3CliStagesDisplay <Title> [-Stages <object[]>]
Get-R3CliStageHandle <StagesDisplay> <Index>
```

## Rules

Pass activity and progress displays in display order. Use its zero-based index to obtain a stage handle. After showing the display, replace a stage with exactly one activity or progress display. Use `Close-R3Cli` to freeze its current state.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$stages = @((New-R3CliActivityDisplay Scan -State succeeded),
            (New-R3CliProgressDisplay Copy 2 5))
$display = New-R3CliStagesDisplay Import -Stages $stages
$group = Show-R3Cli $display
$copy = Get-R3CliStageHandle $display 1
Update-R3Cli $copy (New-R3CliProgressDisplay Copy 5 5 -State succeeded) | Out-Null
Close-R3Cli $group
```

`Scan` stays complete while `Copy` moves from 40% to completion.
