---
type: concept
---

# PowerShell presentation adapter

## Responsibilities

Import R3CLI.Presentation for native PowerShell component construction and the shared C# renderer. The module owns a v2 bridge connection and tracks the handles mounted through it. Session messages use an authenticated local socket. The bridge inherits both standard output channels.

## Rules

Provide the bridge executable or DLL through `Start-R3CliSession -BridgePath` or `R3CLI_BRIDGE`. DLL launches use `-DotNetPath`, `R3CLI_DOTNET` or `dotnet` on PATH. With an available bridge, `Show-R3Cli` can open a session on its first call.

Human output goes to stderr by default. Choose stdout with `-Output stdout` or a new file with `-OutputFile <Path>`. File output uses stable UTF-8 snapshots. An existing file raises `Output.Invalid` and keeps its contents. An eligible terminal supports colour and in-place animation. Redirected output uses stable snapshots.

Construct components with `New-R3Cli` commands. `Show-R3Cli` accepts components from the pipeline and returns a root handle. Get a child handle with `Get-R3CliViewHandle` or a stage handle with `Get-R3CliStageHandle`. Once mounted, both support `Update-R3Cli`, `Close-R3Cli` and `Remove-R3Cli`. Closing freezes a group and its descendants. Removing invalidates the group and its descendants. `Stop-R3CliSession` and module removal release their connections.

Use `ConvertTo-R3CliJson` for descriptions. Invalid input in the one-shot codecs raises `Bridge.InvalidInput` with the core's validation message. Use `ConvertTo-R3CliResult` to validate and write portable data from PowerShell values. `ConvertTo-R3CliTableResult` writes captured table rows and `ConvertTo-R3CliTreeResult` writes node fields and their hierarchy. Supply `-Schema` for an inline schema, or both `-Schema` and `-SchemaId` for a named schema.

`ConvertFrom-R3CliResult` projects data to native values when they can represent it exactly. Use `-PreserveTypes` to retain semantic values and `-SchemaResolver` to resolve a local named schema. Supported native dates, durations and bytes can be passed directly to the result encoder. Use `New-R3CliSemanticValue` when a value needs a declared meaning such as a byte count or ratio.

## Output configuration

Pass a selection created by `New-R3CliOutputConfiguration` to `Start-R3CliSession -Configuration`.

- With no arguments, the selection uses the built-in defaults independently of the environment.
- `-Path <Path>` selects a TOML file. A relative path resolves from the PowerShell location.
- `-FromEnvironment` reads `R3CLI_CONFIG`. An unset or blank variable selects the defaults.
- `-TerminalBackground '#RRGGBB'` provides the known terminal background for automatic theme selection. An explicit theme in the TOML takes precedence.

The bridge validates the selected TOML when the session opens. Invalid or unreadable TOML raises `Configuration.Invalid`. Open a session with an explicit default selection to report that error using the default presentation. For callers that omit `-Configuration`, `-ConfigPath` selects a file directly and the session otherwise reads `R3CLI_CONFIG`.

## Bound presentation and task completion

Create state with `New-R3CliState`, read its current value through the read-only `.Value` property, and publish changes with `Set-R3CliState`. The bound constructors mirror the corresponding components.

| Constructor | Callback and options |
|---|---|
| `New-R3CliBoundText <Source>` | Optional `-Format` and `-Alignment` |
| `New-R3CliBoundSubtext <Source>` | Optional `-Format` and `-Alignment` |
| `New-R3CliBoundColoredText <Source>` | Optional `-Format`, `-Alignment` and either `-Colour` or `-Token` |
| `New-R3CliBoundField <Label> <Source>` | Optional `-Separator`. The value keeps its semantic formatting. |
| `New-R3CliBoundView <Source> <Build>` | The script block receives the value and emits zero or more components or strings. |

A formatter receives the current value and produces one value. A builder emits the contents of a view whose handle stays addressable. Callbacks run in PowerShell when mounted, exported, or refreshed. Their results are presentation snapshots. Define independently mounted views or other bindings outside the callback. A callback can build components. Session mutations and state assignments inside callbacks raise an error.

One assignment sends one batch per affected session. A callback failure prevents that session's batch from being sent. The assigned state remains available to retry. Closing, removing or replacing the containing output detaches its old bindings. A presentation JSON export evaluates the current state without mounting it.

A task display shown on its own or a stage obtained with `Get-R3CliStageHandle` exposes a task handle. Use `Complete-R3CliTask <Handle> <Outcome>` with `succeeded`, `failed` or `cancelled`. Completion publishes the final marker, stops animation and closes the handle in one operation. Use `-Progress (New-R3CliTaskProgress <Completed> <Total> [-Unit <Label>])` to replace the final counts. Omitting progress preserves the current counts. A failed task also accepts `-Diagnostic`.

## Example

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1
$preferences = New-R3CliOutputConfiguration -FromEnvironment
$session = Start-R3CliSession -BridgePath ./R3Cli.Bridge.dll -Output stdout -Configuration $preferences
try {
    $remaining = New-R3CliState 3
    $status = New-R3CliBoundView $remaining {
        param($count)
        New-R3CliField Remaining $count
    }
    $task = Show-R3Cli (New-R3CliActivityDisplay 'Check files') -Session $session
    $report = Show-R3Cli $status -Session $session
    Set-R3CliState $remaining 1
    Set-R3CliState $remaining 0
    Close-R3Cli $report
    Complete-R3CliTask $task succeeded -Progress (New-R3CliTaskProgress 3 3 -Unit files)
} finally {
    Stop-R3CliSession -Session $session
}
```

See [[docs/integration/adapters/python/session-v2|Session protocol v2]], [[docs/integration/component-input|Component input]] and [[docs/integration/structured-results|Structured results]].

## Component references

- [[docs/integration/adapters/powershell/components/activity-display|ActivityDisplay]]
- [[docs/integration/adapters/powershell/components/activity|Activity]]
- [[docs/integration/adapters/powershell/components/banner|Banner]]
- [[docs/integration/adapters/powershell/components/blank-line|BlankLine]]
- [[docs/integration/adapters/powershell/components/command|Command]]
- [[docs/integration/adapters/powershell/components/diagnostic|Diagnostic]]
- [[docs/integration/adapters/powershell/components/failure|Failure]]
- [[docs/integration/adapters/powershell/components/field|Field]]
- [[docs/integration/adapters/powershell/components/help|Help]]
- [[docs/integration/adapters/powershell/components/info|Info]]
- [[docs/integration/adapters/powershell/components/line|Line]]
- [[docs/integration/adapters/powershell/components/literal-block|LiteralBlock]]
- [[docs/integration/adapters/powershell/components/progress-bar|ProgressBar]]
- [[docs/integration/adapters/powershell/components/progress-display|ProgressDisplay]]
- [[docs/integration/adapters/powershell/components/section|Section]]
- [[docs/integration/adapters/powershell/components/separator|Separator]]
- [[docs/integration/adapters/powershell/components/spinner|Spinner]]
- [[docs/integration/adapters/powershell/components/stages-display|StagesDisplay]]
- [[docs/integration/adapters/powershell/components/subtext|Subtext]]
- [[docs/integration/adapters/powershell/components/success|Success]]
- [[docs/integration/adapters/powershell/components/symbol|Symbol]]
- [[docs/integration/adapters/powershell/components/tab-leader|TabLeader]]
- [[docs/integration/adapters/powershell/components/table|Table]]
- [[docs/integration/adapters/powershell/components/text|Text]]
- [[docs/integration/adapters/powershell/components/title|Title]]
- [[docs/integration/adapters/powershell/components/tree|Tree]]
- [[docs/integration/adapters/powershell/components/view|View]]
- [[docs/integration/adapters/powershell/components/warning|Warning]]
