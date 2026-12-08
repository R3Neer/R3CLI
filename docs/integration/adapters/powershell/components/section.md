---
type: concept
---

# Section in PowerShell

Group content under a heading. See [[docs/presentation/components/section|Section]] for the C# contract and versioned JSON definition.

## Responsibilities

Declare a titled group and let the renderer supplies its heading depth, rules and indentation.

## API contract

```text
New-R3CliSection <Title> [-Children <object[]>] [-Count <int>]
```

## Rules

Children may include strings and nested sections. Nesting controls heading level; Count adds a numeric prefix.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$subsection = New-R3CliSection Files -Children @((New-R3CliField Checked 3))
New-R3CliSection Scan -Children @($subsection) -Count 1 |
    Show-R3Cli | Out-Null
```

The outer heading has a numeric prefix and the inner heading is indented.
