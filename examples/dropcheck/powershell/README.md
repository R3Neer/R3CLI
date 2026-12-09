# Dropcheck in PowerShell

Use PowerShell 7.5 or later. From the repository root, `python -B examples/dropcheck/acceptance/run.py --language powershell --demo` builds the local bundle and runs a sample delivery.

## Run with a staged bundle

The command imports the bundle's R3CLI.Presentation module. Set `R3CLI_DOTNET` when .NET is installed outside PATH.

~~~powershell
$env:R3CLI_BUNDLE = 'D:\path\to\presentation bundle'
$env:R3CLI_DOTNET = 'D:\Program Files\dotnet\dotnet.exe'

pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 inspect './Delivery/manifest.json'
pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 verify './Delivery/manifest.json' --pace-ms 200
pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 help verify options examples
pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 explain File.HashMismatch
~~~

Human output goes to stderr by default. Set `DROPCHECK_HUMAN_OUTPUT=stdout` for a human `verify` run that uses stdout. Verification stages update inside a single mounted group. The live metrics follow a bound state that records the current file, processed count and elapsed time. The final count and success or failure marker are published together, and the live metrics are removed before the report. From the repository root, add `--terminal` to the acceptance runner on Windows to exercise interactive stdout with stderr redirected. Set `R3CLI_CONFIG` to select a presentation TOML for human output. An invalid or unreadable configuration is reported using the default presentation and exits with status 2. Data and presentation exports work independently of the selected output preferences. Data output uses R3CLI's tagged JSON envelope. The installed PowerShell adapter can project that document into native values.

~~~powershell
Import-Module (Join-Path $env:R3CLI_BUNDLE 'powershell/R3CLI.Presentation/R3CLI.Presentation.psd1')
$bridge = Join-Path $env:R3CLI_BUNDLE 'bin/R3Cli.Bridge.dll'
$json = pwsh -NoProfile -File ./examples/dropcheck/powershell/Dropcheck.ps1 inspect './Delivery/manifest.json' --format data
$result = ConvertFrom-R3CliResult $json -BridgePath $bridge
$result.files | Where-Object { $_.size -ge 2KB }
~~~

Use `--format presentation` to export the authored component document. The report uses captured table rows, tree nodes with named fields, and semantic fields for sizes and dates. Data output uses `ConvertTo-R3CliResult` to validate the manifest fields and file records before writing them.

[Shared Dropcheck contract](../README.md)
