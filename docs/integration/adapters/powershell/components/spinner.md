---
type: concept
---

# Spinner in PowerShell

Put a changing glyph inside a line or an activity. See [[docs/presentation/components/spinner|Spinner]] for the C# contract and versioned JSON definition.

## Responsibilities

Set the frames and selection mode for the renderer's activity glyph.

## API contract

```text
New-R3CliSpinner [-IntervalMs <int> | -Index <int>] [-Frames <string[]>]
```

## Rules

The default mode cycles on a 100 ms interval and uses built-in frames. Index selects a fixed frame. Pass strings for custom frames.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$spinner = New-R3CliSpinner -Frames @('|', '/') -IntervalMs 140
New-R3CliActivityDisplay Scanning -Spinner $spinner | Show-R3Cli | Out-Null
```

The glyph cycles when the destination permits animation. Stable output uses a fixed frame.
