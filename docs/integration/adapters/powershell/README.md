---
type: concept
---

# PowerShell presentation adapter

## Responsibilities

Import R3CLI.Presentation for native PowerShell component construction and the shared C# renderer. The module owns a bridge session and its root handles. The bridge inherits stderr and reserves stdout for messages.

## Rules

Provide the bridge executable or DLL through Start-R3CliSession or R3CLI_BRIDGE. DLL launches use DotNetPath, R3CLI_DOTNET or dotnet on PATH. Pass ConfigPath to select a TOML file. With an available bridge, Show-R3Cli can create the default session on its first call.

Construct components with New-R3Cli commands. Show-R3Cli accepts components from the pipeline and returns a root handle. Update-R3Cli retains that handle. Close-R3Cli freezes a group, Remove-R3Cli invalidates its handle, and Stop-R3CliSession releases the session. A module removal also releases sessions.

Use `ConvertTo-R3CliJson` for descriptions. Use `ConvertTo-R3CliResult` to validate and write portable data from PowerShell values. `ConvertTo-R3CliTableResult` writes captured table rows and `ConvertTo-R3CliTreeResult` writes node fields and their hierarchy. Supply `-Schema` for an inline schema, or both `-Schema` and `-SchemaId` for a named schema.

`ConvertFrom-R3CliResult` projects data to native values when they can represent it exactly. Use `-PreserveTypes` to retain semantic values and `-SchemaResolver` to resolve a local named schema. Supported native dates, durations and bytes can be passed directly to the result encoder. Use `New-R3CliSemanticValue` when a value needs a declared meaning such as a byte count or ratio. The connection exposes root handles; replace a composed root to change its nested content.

## Example

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1
$session = Start-R3CliSession -BridgePath ./R3Cli.Bridge.dll
try {
    $activity = New-R3CliActivityDisplay 'Checking files' | Show-R3Cli
    $activity | Close-R3Cli
    New-R3CliWarning 'Two files skipped' | Show-R3Cli | Out-Null
} finally {
    Stop-R3CliSession -Session $session
}
```

See [[docs/integration/adapter-session|Adapter session protocol]], [[docs/integration/component-input|Component input]] and [[docs/integration/structured-results|Structured results]].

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
