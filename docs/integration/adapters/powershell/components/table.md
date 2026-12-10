---
type: concept
---

# Table in PowerShell

Render captured rows with labelled columns. See [[docs/presentation/components/table|Table]] for the C# contract and versioned description.

## Responsibilities

Select and format cells while retaining the original rows for structured export.

## API contract

```text
New-R3CliTable <Columns> <Rows> [-RowSchema <dictionary>]
New-R3CliColumn <Header> (-Index <int> | -Field <string> | -Selector <scriptblock>)
    [-Presentation <scriptblock>] [-Alignment <Auto|Left|Right|Center>]
ConvertTo-R3CliTableResult <Table> [-Schema <dictionary>] [-SchemaId <string>]
```

## Rules

Provide at least one row. Positional rows are arrays. Named rows may use dictionaries or PowerShell custom objects. String headers select by position. A field selector uses the declared name, including its case. A selector scriptblock receives the source row. A presentation scriptblock receives the selected value and returns one inline component or string. Both callbacks run during construction, once per cell. An inline component supplied directly as a cell retains its presentation. In either form, a bound inline component reads the current state when mounted or exported. While the table is mounted, `Set-R3CliState` refreshes the bound cell. Each presentation JSON export captures a standalone snapshot.

Construction captures the supplied row fields or positions. Custom objects used solely with selectors export the selected values when they have no named or positional row shape. Automatic alignment follows the type of the original selected value, including inside another component. The visual description contains the displayed cells. `ConvertTo-R3CliTableResult` emits the captured rows, including hidden fields, in the portable result format.

`RowSchema` describes named rows. Inline row schemas validate required fields and preserve declared types, and are used for table export if a separate export schema is omitted. When a selected field is declared optional and missing from a row, its display value is null and any presentation callback receives null. The exported source row keeps that field absent.

## Example

Run from the repository root with `R3CLI_BRIDGE` set to the bridge executable or DLL.

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$columns = @(
    (New-R3CliColumn Name -Field name)
    (New-R3CliColumn Size -Field size)
)
$rows = @(@{ name = 'demo.jar'; size = (New-R3CliSemanticValue bytesize 2048); enabled = $true })
$table = New-R3CliTable $columns $rows
$table | Show-R3Cli | Out-Null
$table | ConvertTo-R3CliTableResult
```

The table displays `2 KiB`. The portable result retains byte count `2048`, its bytesize tag and the hidden `enabled` field.
