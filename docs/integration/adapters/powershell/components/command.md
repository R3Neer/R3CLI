---
type: concept
---

# Command in PowerShell

Display a command fragment as inline content. See [[docs/presentation/components/command|Command]] for the C# contract and versioned JSON definition.

## Responsibilities

Mark command text for inline presentation and usage examples.

## API contract

```text
New-R3CliCommand <Text>
```

## Rules

Compose the result into Line or use it for diagnostic recovery. The command text is a display value.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliLine -Items @('Try ', (New-R3CliCommand 'modpack project list')) |
    Show-R3Cli | Out-Null
```

`modpack project list` appears on the same line as `Try`.
