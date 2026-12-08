# Dropcheck in PowerShell

Use PowerShell 7.5 or later and the staged R3CLI presentation bundle. The command imports that bundle's R3CLI.Presentation module. When .NET is installed outside PATH, set R3CLI_DOTNET to the executable.

~~~powershell
$env:R3CLI_BUNDLE = 'D:\path\to\presentation bundle'
$env:R3CLI_DOTNET = 'D:\Program Files\dotnet\dotnet.exe'

pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 inspect './Delivery/manifest.json'
pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 verify './Delivery/manifest.json' --pace-ms 200
pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 help verify options examples
pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 explain File.HashMismatch
~~~

Human output goes to stderr. Data output uses R3CLI's tagged JSON envelope. The installed PowerShell adapter can project that document into native values.

~~~powershell
Import-Module (Join-Path $env:R3CLI_BUNDLE 'powershell/R3CLI.Presentation/R3CLI.Presentation.psd1')
$bridge = Join-Path $env:R3CLI_BUNDLE 'bin/R3Cli.Bridge.dll'
$json = pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 inspect './Delivery/manifest.json' --format data
$result = ConvertFrom-R3CliResult $json -BridgePath $bridge
$result.files | Where-Object { $_.size -ge 2KB }
~~~

Use `--format presentation` to export the report's authored component document. The PowerShell tree factory accepts node lines and child relationships. The structured result retains the raw file records for filtering.

[Shared Dropcheck contract](../README.md)
