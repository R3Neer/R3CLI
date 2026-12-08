---
type: concept
---

# Table in Nushell

Render native Nushell rows using selected columns. See [[docs/presentation/components/table|Table in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli table` builds an input record for the host to construct a Table from the original values.

## API contract

```text
r3cli table [columns: list<any>] [rows: list<any>] [--row-schema <any>] -> record
r3cli column <header: string> (--field <string> | --index <int>) [--alignment <string>] -> record
```

## Rules

Pass rows as the second positional argument or through the pipeline. Columns can be inferred from the first record row. A string column selects a same-named record field or its positional list index. Explicit Column records let you rename headers, select another field or index, and set alignment. Supply at least one row. The host resolves presentation and lays out the header separator.

## Structured data

Filter or sort the native rows before constructing the display. Filesizes and other supported semantic values stay typed when crossing the adapter boundary. `--row-schema` accepts an inline record-field schema. Named row schemas are unavailable in this adapter. A nested Table is normalized into a captured presentation description. That description contains display cells, so use the original rows or a structured command result for further data operations.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let rows = [[name size]; [small 1b] [large 4kib]]
let columns = [(r3cli column 'Name' --field name) (r3cli column 'Size' --field size --alignment right)]
let view = ($rows | where size > 1kib | r3cli table $columns | r3cli show)
r3cli close $view
```

The displayed table has one row, and its Size column uses the filesize presentation.
