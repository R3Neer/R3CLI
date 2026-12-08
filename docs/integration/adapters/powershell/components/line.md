---
type: concept
---

# Line in PowerShell

Compose inline fragments in order. See [[docs/presentation/components/line|Line]] for the C# contract and versioned JSON definition.

## Responsibilities

Keep ordered fragments together for terminal alignment and wrapping.

## API contract

```text
New-R3CliLine [-Items <object[]>] [-Alignment <string>]
```

## Rules

Items accept strings and inline components. Supply inter-item whitespace explicitly. BlankLine and block components belong outside Line.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliLine -Items @('Profile ', (New-R3CliSubtext 'local')) -Alignment center |
    Show-R3Cli | Out-Null
```

The line containing `Profile local` is centred.
