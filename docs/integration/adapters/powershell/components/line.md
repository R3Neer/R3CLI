---
type: concept
---

# Line and Inline in PowerShell

Compose inline fragments in order. See [[docs/presentation/components/line|Line]] for the C# contract and versioned JSON definition.

## Responsibilities

Keep ordered fragments together for terminal alignment and wrapping.

## API contract

```text
New-R3CliInline [-Items <object[]>]
New-R3CliLine [-Items <object[]>] [-Alignment <string>]
```

## Rules

Items accept strings and inline components. Supply inter-item whitespace explicitly. Use `New-R3CliInline` to reuse a group as one item in a line or table cell. The enclosing component determines wrapping and alignment. `BlankLine` and other blocks belong outside both constructors.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$profileText = New-R3CliInline -Items @('Profile ', (New-R3CliSubtext 'local'))
New-R3CliLine $profileText -Alignment center |
    Show-R3Cli | Out-Null
```

The line containing `Profile local` is centred.
