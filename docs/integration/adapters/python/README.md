---
type: concept
---

# Python presentation adapter

## Responsibilities

Use r3_cli.presentation for Python-side component composition and the shared C# renderer. Session owns the subprocess, authenticated local connection and mounted view handles returned by the bridge. The top-level `r3_cli` namespace contains standalone Python CLI helpers.

## Rules

Use the Python wheel and bridge from the same bundle. Pass the bridge executable or DLL as the Session bridge argument, or set `R3CLI_BRIDGE`. DLL launches use `R3CLI_DOTNET` when supplied and otherwise resolve dotnet on PATH.

A session uses the default output preferences, or accepts a TOML path or an `OutputConfiguration` as `config`. Use `OutputConfiguration.from_environment()` to explicitly select the path from `R3CLI_CONFIG`. Unset or blank values select defaults. Configuration is validated when the session opens, and a bad configuration raises `AdapterError` with code `Configuration.Invalid`. If the host knows the terminal's default RGB, it can supply `config.with_terminal_background("#1e1e2e")`.

The bridge writes human output to inherited stderr by default. Use `Session(output="stdout")` to select stdout, or `Session(output_file=path)` to write stable UTF-8 output to a new file. An existing file is left intact and raises `Output.Invalid`. Session messages travel over the authenticated local connection. The `output.multiline-spacing` setting applies to complete multiline presentations.

Show and update accept ordered components and strings. A component's show method uses the active Session, or accepts an explicit Session. Handles belong to the connection that created them. Close on a handle freezes that group and remove invalidates it. The with block closes the connection. AdapterError exposes code and optional path from an operation error.

Table accepts positional rows, named rows or consumer-side selectors and presentation callbacks. An inline component supplied directly as a cell retains its presentation. Automatic alignment follows the original cell types, including in composed tables and when a callback formats the cells. Tree.from_data captures a hierarchy from three Python callbacks.

`Component.to_json()` returns a versioned presentation document. Use `encode_result(data)` to write validated operation data, `encode_table(table)` to write captured rows including hidden fields, or `encode_tree(tree)` to write node data and ordered children. All three accept an optional inline `schema`; pass both `schema` and `schema_id` to validate using the schema and write its absolute identifier. For arbitrary Python source objects selected by a table's callbacks, `encode_table` exports the selected cell values. Named and positional rows keep their supplied fields or values.

Read portable data with `decode_result(document)` and pass a `schemas` mapping to resolve local schema identifiers. The default projection returns native Python values where possible, including Decimal, bytes and native date/time values where their precision fits. Use `preserve_types=True` to retain R3CLI semantic types, for example ByteSize. Use `ByteSize(2048).presentation()` when you need the shared formatting as an inline component.

Python uses the [[docs/integration/adapters/python/session-v2|v2 session protocol]]. The facade provides authenticated local transport, independently mounted views through `View.handle`, and typed stage handles through `StagesDisplay.stage_at(index)`. Mount the containing group before using either handle. A retained View keeps its mounted content and handle when its parent is updated. When its parent closes or drops it, the same lifetime rules as in C# apply. A `TaskHandle` supports `succeed()`, `fail()` and `cancel()`, with optional final counts. Assign `State.value` to refresh mounted bindings in one batch per session. Command routing has a separate contract.

## Example

```python
from r3_cli.presentation import ActivityDisplay, ByteSize, Column, OutputConfiguration, Session, Table

with Session(config=OutputConfiguration.from_environment()) as session:
    activity = ActivityDisplay("Checking files").show()
    activity.succeed()
    session.show(Table(
        [Column("File", field="name"), Column("Size", field="size")],
        [{"name": "demo.jar", "size": ByteSize(2048)}],
    ))
```

See [[docs/integration/adapters/python/session-v2|Python session protocol v2]], [[docs/integration/component-input|Component input]] and [[docs/integration/structured-results|Structured results]].

## Component references

- [[docs/integration/adapters/python/components/activity-display|ActivityDisplay]]
- [[docs/integration/adapters/python/components/activity|Activity]]
- [[docs/integration/adapters/python/components/banner|Banner]]
- [[docs/integration/adapters/python/components/blank-line|BlankLine]]
- [[docs/integration/adapters/python/components/command|Command]]
- [[docs/integration/adapters/python/components/diagnostic|Diagnostic]]
- [[docs/integration/adapters/python/components/failure|Failure]]
- [[docs/integration/adapters/python/components/field|Field]]
- [[docs/integration/adapters/python/components/help|Help]]
- [[docs/integration/adapters/python/components/info|Info]]
- [[docs/integration/adapters/python/components/line|Line]]
- [[docs/integration/adapters/python/components/literal-block|LiteralBlock]]
- [[docs/integration/adapters/python/components/progress-bar|ProgressBar]]
- [[docs/integration/adapters/python/components/progress-display|ProgressDisplay]]
- [[docs/integration/adapters/python/components/section|Section]]
- [[docs/integration/adapters/python/components/separator|Separator]]
- [[docs/integration/adapters/python/components/spinner|Spinner]]
- [[docs/integration/adapters/python/components/stages-display|StagesDisplay]]
- [[docs/integration/adapters/python/components/subtext|Subtext]]
- [[docs/integration/adapters/python/components/success|Success]]
- [[docs/integration/adapters/python/components/symbol|Symbol]]
- [[docs/integration/adapters/python/components/tab-leader|TabLeader]]
- [[docs/integration/adapters/python/components/table|Table]]
- [[docs/integration/adapters/python/components/text|Text]]
- [[docs/integration/adapters/python/components/title|Title]]
- [[docs/integration/adapters/python/components/tree|Tree]]
- [[docs/integration/adapters/python/components/view|View]]
- [[docs/integration/adapters/python/components/warning|Warning]]
