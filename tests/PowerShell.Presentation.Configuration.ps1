param([string] $Module, [string] $Config)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module -Name $Module

$folder = Split-Path -Parent $Config
Push-Location -LiteralPath $folder
try {
    $env:R3CLI_CONFIG = Split-Path -Leaf $Config
    $environment = New-R3CliOutputConfiguration -FromEnvironment -TerminalBackground '#123456'
    $pathComparer = if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }
    if (-not $pathComparer.Equals($environment.Path, $Config) -or $environment.TerminalBackground -cne '#123456') {
        throw 'Expected an absolute configuration path and the selected terminal RGB.'
    }
    $explicit = New-R3CliOutputConfiguration -Path $Config
    if (-not $pathComparer.Equals($explicit.Path, $environment.Path)) {
        throw 'Both input forms should resolve to the same file.'
    }

    $env:R3CLI_CONFIG = 'missing configuration.txt'
    try {
        $null = Start-R3CliSession -Configuration (New-R3CliOutputConfiguration -FromEnvironment)
        throw 'An absent configuration unexpectedly opened a session.'
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'Configuration.Invalid*' -or
            $_.Exception.Message -notlike '*missing configuration.txt*') { throw }
    }

    $defaults = New-R3CliOutputConfiguration
    $path = 'report with spaces.txt'
    $session = Start-R3CliSession -Configuration $defaults -OutputFile $path
    try {
        $null = Show-R3Cli ('caf' + [char]0xE9) -Session $session
        $counts = New-R3CliTaskProgress 2 3 -Unit files
        $task = Show-R3Cli (New-R3CliProgressDisplay 'Check files' -Progress $counts) -Session $session
        Complete-R3CliTask $task succeeded -Progress $counts
    } finally { Stop-R3CliSession $session }
    $report = [IO.File]::ReadAllText((Join-Path $folder $path), [Text.UTF8Encoding]::new($false, $true))
    if (-not $report.Contains(('caf' + [char]0xE9)) -or -not $report.Contains('Check files 2/3 files') -or
        $report.Contains([char]27)) { throw 'Expected stable UTF-8 output in the file.' }

    try {
        $null = Start-R3CliSession -Configuration $defaults -OutputFile $path
        throw 'A file session overwrote an existing file.'
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'Output.Invalid*') { throw }
    }
    if ($report -cne [IO.File]::ReadAllText((Join-Path $folder $path))) { throw 'File changed during a rejected open.' }

    try {
        $null = ConvertTo-R3CliResult 7 -Schema @{ type = 'unsupported-test-type' }
        throw 'Invalid result schema unexpectedly passed.'
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'Bridge.InvalidInput*' -or
            $_.Exception.Message -notlike '*unsupported-test-type*') { throw }
    }

    if (Get-Command New-R3CliComponent -Module R3CLI.Presentation -ErrorAction SilentlyContinue) {
        throw 'The protocol component constructor is public.'
    }

    @{ adapter = 'powershell'; configuration = 'ok'; destination = 'ok' } | ConvertTo-Json -Compress
} finally { Pop-Location }
