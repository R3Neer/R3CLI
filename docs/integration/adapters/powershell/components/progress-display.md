---
type: concept
---

# ProgressDisplay in PowerShell

Show a named task with a known total. See [[docs/presentation/components/progress-display|ProgressDisplay]] for the C# contract and versioned JSON definition.

## Responsibilities

Present a named operation and its progress figures as one task snapshot.

## API contract

```text
New-R3CliProgressDisplay <Title> <Completed> <Total> [-Unit <string>]
                         [-State <string>] [-Detail <string>] [-Spinner <Spinner record>]
                         [-Diagnostic <Diagnostic record>]
```

## Rules

Counts are constructor arguments. Running is the default state. Use `Update-R3Cli` for intermediate counts. Use `Complete-R3CliTask` to publish the outcome and final counts together.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$handle = New-R3CliProgressDisplay Copying 2 5 -Unit files | Show-R3Cli
Complete-R3CliTask $handle succeeded -Progress (New-R3CliTaskProgress 5 5 -Unit files)
```

The replacement changes `2/5 files` at 40% to `5/5 files` at 100%.
