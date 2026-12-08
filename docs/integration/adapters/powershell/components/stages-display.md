---
type: concept
---

# StagesDisplay in PowerShell

Show several related operations as a single display. See [[docs/presentation/components/stages-display|StagesDisplay]] for the C# contract and versioned JSON definition.

## Responsibilities

Lay out child task snapshots in the order supplied by the caller.

## API contract

```text
New-R3CliStagesDisplay <Title> [-Stages <object[]>]
```

## Rules

Pass activity and progress displays in display order. Replace the containing group to change an individual stage.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$stages = @((New-R3CliActivityDisplay Scan -State succeeded),
            (New-R3CliProgressDisplay Copy 2 5))
New-R3CliStagesDisplay Import -Stages $stages | Show-R3Cli | Out-Null
```

`Scan` appears as complete and `Copy` appears at 40%.
