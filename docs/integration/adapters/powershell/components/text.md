---
type: concept
---

# Text in PowerShell

Capture a value as ordinary text. See [[docs/presentation/components/text|Text]] for the C# contract and versioned JSON definition.

## Responsibilities

Capture the display string and select ordinary text, a literal colour, a named token, or an inherited colour.

## API contract

```text
New-R3CliText [-Value] <object> [-Alignment <string>]
New-R3CliColoredText [-Value] <object> [-Colour <string> | -Token <string>] [-Alignment <string>]
New-R3CliBoundText <Source> [-Format <scriptblock>] [-Alignment <string>]
New-R3CliBoundColoredText <Source> [-Colour <string> | -Token <string>]
                         [-Format <scriptblock>] [-Alignment <string>]
```

## Rules

Values are converted to display text. A coloured value may use an RGB literal, a configured token, or the containing message's colour when neither option is supplied. Use the bound constructors to refresh mounted text when `Set-R3CliState` publishes a value. The optional formatter receives the current value and produces one display value.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliLine -Items @('Status ', (New-R3CliColoredText ready -Token 'success.symbol.foreground')) |
    Show-R3Cli | Out-Null
```

The output reads `Status ready`. The configured success colour applies to `ready` when colour is enabled.
