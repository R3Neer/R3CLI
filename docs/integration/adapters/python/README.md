---
type: concept
---

# Python presentation adapter

## Responsibilities

Use r3_cli.presentation for Python-side component composition and the shared C# renderer. Session owns the subprocess and the root handles returned by the bridge. The existing r3_cli package entry point continues to provide its existing APIs.

## Rules

Pass the bridge executable or DLL as the Session bridge argument, or set R3CLI_BRIDGE. DLL launches use R3CLI_DOTNET when supplied and otherwise resolve dotnet on PATH. Pass config to use a TOML file. The child process inherits stderr and keeps stdout for the session protocol.

Show and update accept ordered components and strings. A component's show method uses the active Session, or accepts an explicit Session. Handles belong to the connection that created them. Close on a handle freezes that group and remove invalidates it. The with block closes the connection. AdapterError exposes code and optional path from an operation error.

Table accepts positional rows, named rows or consumer-side selectors and presentation callbacks. Exporting a Table or composing it inside another component uses the bridge to capture its default cells. Direct tables without custom presentation use structured construction input. Tree.from_data captures a hierarchy from three Python callbacks.

Component.to_json returns a versioned presentation document. Use decode_result for operation data. It delegates schema validation to the bridge and projects exact values to Python, including Decimal, bytes and native date/time values where their precision fits. Pass a schemas mapping to resolve a known schema identifier locally.

The version 1 connection exposes root handles. Nested Views and stages can be composed and displayed. Replace the containing root to change those parts. Python-side asynchronous state binding and command routing are outside this adapter.

## Example

```python
from r3_cli.presentation import ActivityDisplay, ByteSize, Column, Session, Table

with Session(bridge="path/to/R3Cli.Bridge.dll") as session:
    activity = ActivityDisplay("Checking files").show()
    activity.close()
    session.show(Table(
        [Column("File", field="name"), Column("Size", field="size")],
        [{"name": "demo.jar", "size": ByteSize(2048)}],
    ))
```

See [[docs/integration/adapter-session|Adapter session protocol]], [[docs/integration/component-input|Component input]] and [[docs/integration/structured-results|Structured results]].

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
