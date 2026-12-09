---
type: concept
---

# Table

Pass an inline component directly as a cell to preserve its style. Automatic alignment uses the original cell type when a callback supplies its presentation or when the table is nested in another component. Use `encode_table(table)` to write data, including captured fields that are hidden from view. in Python

Render rows with labelled columns. See [[docs/presentation/components/table|Table]] for the C# contract and versioned JSON definition.

## Responsibilities

Specify ordered rows and how columns select cells from them.

## API contract

```text
Table(columns, rows)
Table.from_data(columns, rows)
Column(header, selector=None, *, index=None, field=None, presentation=None, alignment='auto')
Row(*values)
Row.from_fields(fields)
```

## Rules

Each table needs at least one row. Header strings select positional cells; Column selects by index, field, or Python callable. A presentation callable receives the selected value and returns inline content or a string. This changes visible cells. Structured operation data travels separately through decode_result. Portable semantic values get a default display.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ByteSize, Column, Table, Session

with Session():
    rows = [{'name': 'demo.jar', 'size': ByteSize(2048)}]
    Table([Column('Name', field='name'), Column('Size', field='size')], rows).show()
```

The table prints the file name and displays its exact byte count as `2 KiB`.
