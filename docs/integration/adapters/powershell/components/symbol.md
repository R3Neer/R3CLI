---
type: concept
---

# Symbol in PowerShell

Supply a pattern to a component that owns the pattern's layout. See [[docs/presentation/components/symbol|Symbol]] for the C# contract and versioned JSON definition.

## Responsibilities

Supply a repeatable pattern or a frame to the component that controls its display.

## API contract

```text
New-R3CliSeparator -Symbol <string>
New-R3CliBanner <title> -Symbol <string>
New-R3CliTabLeader <width> -Symbol <string>
New-R3CliSpinner -Frames <string[]>
```

## Rules

Supply a string pattern directly to the receiving constructor. There is no separate symbol-producing command. The receiving component determines repetition and width.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliSeparator -Symbol '─' | Show-R3Cli | Out-Null
```

A continuous horizontal rule uses the given line character.
