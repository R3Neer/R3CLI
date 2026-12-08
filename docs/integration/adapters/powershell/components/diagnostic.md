---
type: concept
---

# Diagnostic in PowerShell

Display a diagnostic with a stable code and optional recovery. See [[docs/presentation/components/diagnostic|Diagnostic]] for the C# contract and versioned JSON definition.

## Responsibilities

Present a stable code and optional detail or recovery with the selected severity.

## API contract

```text
New-R3CliDiagnostic <Level> <Code> <Message> [-Details <string>] [-Recovery <object>]
```

## Rules

Use info, success, warning or error. Recovery accepts a string or an inline component such as Command. The adapter displays supplied diagnostics.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliDiagnostic error Project.RootNotFound 'Project root is missing.' `
    -Recovery (New-R3CliCommand 'modpack project list') | Show-R3Cli | Out-Null
```

The output includes the diagnostic code and the suggested command.
