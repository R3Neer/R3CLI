---
type: concept
---

# PowerShell presentation adapter

## Responsibilities

Import R3CLI.Presentation for native PowerShell component construction and the shared C# renderer. The module owns a v2 bridge connection and tracks the handles mounted through it. Session messages use an authenticated local socket. The bridge inherits both standard output channels.

## Rules

Provide the bridge executable or DLL through Start-R3CliSession or R3CLI_BRIDGE. DLL launches use DotNetPath, R3CLI_DOTNET or dotnet on PATH. Pass `-ConfigPath` to select a TOML file. With an available bridge, `Show-R3Cli` can create the default session on its first call. Human output goes to stderr by default. Use `Start-R3CliSession -Output stdout` for human output on stdout. An eligible terminal supports colour and in-place animation. Redirected output contains stable text snapshots.

Construct components with `New-R3Cli` commands. `Show-R3Cli` accepts components from the pipeline and returns a root handle. Get a child handle with `Get-R3CliViewHandle` or a stage handle with `Get-R3CliStageHandle`. Once mounted, both support `Update-R3Cli`, `Close-R3Cli` and `Remove-R3Cli`. Closing freezes a group and its descendants. Removing invalidates the group and its descendants. `Stop-R3CliSession` and module removal release their connections.

Use `ConvertTo-R3CliJson` for descriptions. Use `ConvertTo-R3CliResult` to validate and write portable data from PowerShell values. `ConvertTo-R3CliTableResult` writes captured table rows and `ConvertTo-R3CliTreeResult` writes node fields and their hierarchy. Supply `-Schema` for an inline schema, or both `-Schema` and `-SchemaId` for a named schema.

`ConvertFrom-R3CliResult` projects data to native values when they can represent it exactly. Use `-PreserveTypes` to retain semantic values and `-SchemaResolver` to resolve a local named schema. Supported native dates, durations and bytes can be passed directly to the result encoder. Use `New-R3CliSemanticValue` when a value needs a declared meaning such as a byte count or ratio.

## Example

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1
$session = Start-R3CliSession -BridgePath ./R3Cli.Bridge.dll -Output stdout
try {
    $status = New-R3CliView 'Checking files'
    $report = Show-R3Cli (New-R3CliSection 'Verification' -Children @($status)) -Session $session
    $child = Get-R3CliViewHandle $status
    Update-R3Cli $child (New-R3CliSuccess 'Files verified') | Out-Null
    Close-R3Cli $report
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
