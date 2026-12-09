---
type: concept
---

# Table in Nushell

Render native Nushell rows using selected columns. See [[docs/presentation/components/table|Table in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli table` captures the selected values from native rows and any custom inline presentation.

## API contract

```text
r3cli table [columns: list<any>] [rows: list<any>] [--row-schema <any>] -> record
r3cli column <header: string> (--field <string> | --index <int> | --selector <closure>) [--presentation <closure>] [--alignment <string>] -> record
```

## Rules

Pass rows as the second positional argument or through the pipeline. Columns can be inferred from the first record row. A string column selects a same-named record field or its positional list index. Explicit Column records let you rename headers, choose a field, index or selector, and set alignment. A selector receives the row. A presentation closure receives the selected value and returns inline content or a string. Both run once per cell during table construction. Supply at least one row. If the row schema marks a selected field optional and it is absent, its cell displays the null value and the original row keeps the field absent. The renderer uses the selected values for automatic alignment and lays out the header separator.

## Structured data

Filter or sort the native rows before constructing the display. `--row-schema` accepts an inline record-field schema. Pipe the Table into `r3cli to-json-table-result` to export its original rows with that schema, irrespective of header names, selectors or cell formatting. `r3cli to-json` exports the display cells.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let rows = [[name size]; [small 1b] [large 4kib]]
let columns = [
    (r3cli column 'Name' --selector {|row| $row.name } --presentation {|name| r3cli inline '→ ' $name })
    (r3cli column 'Size' --field size --alignment right)
]
let table = ($rows | where size > 1kib | r3cli table $columns)
let view = ($table | r3cli show)
r3cli close $view
```

The displayed table has one row with a decorated name and a formatted filesize. `$table | r3cli to-json-table-result | r3cli from-json-result` yields the original filtered row.
