---
type: concept
---

# PowerShell presentation adapter

## Responsibilities

Import R3CLI.Presentation for native PowerShell component construction and the shared C# renderer. The module owns a bridge session and its root handles. The bridge inherits stderr and reserves stdout for messages.

## Rules

Provide the bridge executable or DLL through Start-R3CliSession or R3CLI_BRIDGE. DLL launches use DotNetPath, R3CLI_DOTNET or dotnet on PATH. Pass ConfigPath to select a TOML file. With an available bridge, Show-R3Cli can create the default session on its first call.

Construct components with New-R3Cli commands. Show-R3Cli accepts components from the pipeline and returns a root handle. Update-R3Cli retains that handle. Close-R3Cli freezes a group, Remove-R3Cli invalidates its handle, and Stop-R3CliSession releases the session. A module removal also releases sessions.

Use ConvertTo-R3CliJson for descriptions and ConvertFrom-R3CliResult for native result data. Date, duration and other semantic values use native objects when their exact value is representable. Provide SchemaResolver for a locally known result schema identifier. The connection exposes root handles. The caller can replace a composed root to change its nested content.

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
