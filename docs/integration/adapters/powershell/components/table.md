---
type: concept
---

# Table in PowerShell

Render rows with labelled columns. See [[docs/presentation/components/table|Table]] for the C# contract and versioned JSON definition.

## Responsibilities

Specify ordered rows and how columns select cells from them.

## API contract

```text
New-R3CliTable <Columns> <Rows> [-RowSchema <dictionary>]
New-R3CliColumn <Header> (-Index <int> | -Field <string>) [-Alignment <string>]
New-R3CliSemanticValue <Type> <Value>
```

## Rules

Supply at least one positional or dictionary row. A string header uses the matching positional index. Column records accept an index or field name. Use RowSchema or a tagged semantic value for exact typed input. This constructor accepts selectors by number or name. Structured operation data travels separately through ConvertFrom-R3CliResult.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$columns = @((New-R3CliColumn Name -Field name), (New-R3CliColumn Size -Field size))
$rows = @(@{ name = 'demo.jar'; size = (New-R3CliSemanticValue bytesize 2048) })
New-R3CliTable $columns $rows | Show-R3Cli | Out-Null
```

The table prints the file name and displays its exact byte count as `2 KiB`.
