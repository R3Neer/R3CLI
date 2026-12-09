---
type: concept
---

# ActivityDisplay in PowerShell

Show one operation that has no known total. See [[docs/presentation/components/activity-display|ActivityDisplay]] for the C# contract and versioned JSON definition.

## Responsibilities

Display one task with an activity indicator and a declared outcome.

## API contract

```text
New-R3CliActivityDisplay <Title> [-State <string>] [-Detail <string>]
                         [-Spinner <Spinner record>] [-Diagnostic <Diagnostic record>]
```

## Rules

Running is the default state. Call `Complete-R3CliTask` on its handle to publish the outcome and stop animation. Pass final progress to complete the activity with a known total. The renderer chooses whether movement is available for the destination.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$handle = New-R3CliActivityDisplay 'Checking files' | Show-R3Cli
Complete-R3CliTask $handle succeeded
```

The task moves from a running indicator to a success tick.
