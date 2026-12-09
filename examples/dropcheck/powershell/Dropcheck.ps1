Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'Delivery.ps1')
. (Join-Path $PSScriptRoot 'Presentation.ps1')

function Read-DropcheckArguments {
    param([string[]] $Tokens)

    if ($Tokens.Count -eq 0 -or ($Tokens.Count -eq 1 -and $Tokens[0] -cin '-h', '--help')) {
        $Tokens = @('help')
    }
    $operation = $Tokens[0]
    $tail = @($Tokens | Select-Object -Skip 1)

    switch -CaseSensitive ($operation) {
        help {
            $topic = ''
            if ($tail.Count -gt 0 -and $tail[0] -cin 'inspect', 'verify') {
                $topic = $tail[0]
                $tail = @($tail | Select-Object -Skip 1)
            }
            foreach ($section in $tail) {
                if ($section -cnotin $script:HelpSections) { throw "Unknown help section: $section" }
            }
            return @{ Operation = 'help'; Topic = $topic; Sections = $tail }
        }
        explain {
            if ($tail.Count -ne 1) { throw 'Expected one diagnostic code.' }
            return @{ Operation = 'explain'; Code = $tail[0] }
        }
        { $_ -cin 'inspect', 'verify' } {
            if ($tail.Count -eq 0 -or $tail[0].StartsWith('-')) { throw 'Expected a manifest path.' }
            $settings = @{ Operation = $operation; Manifest = $tail[0]; Format = 'human'; Compact = $false; PaceMs = 0 }
            $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            for ($index = 1; $index -lt $tail.Count; $index++) {
                $option = $tail[$index]
                if (-not $seen.Add($option)) { throw "Duplicate option: $option" }
                switch -CaseSensitive ($option) {
                    '--format' {
                        if (++$index -ge $tail.Count -or $tail[$index] -cnotin 'human', 'data', 'presentation') {
                            throw 'Expected --format human, data or presentation.'
                        }
                        $settings.Format = $tail[$index]
                    }
                    '--compact' {
                        if ($operation -cne 'verify') { throw '--compact is only available for verify.' }
                        $settings.Compact = $true
                    }
                    '--pace-ms' {
                        [int] $pace = 0
                        if ($operation -cne 'verify' -or ++$index -ge $tail.Count -or
                            $tail[$index] -notmatch '\A[0-9]+\z' -or -not [int]::TryParse($tail[$index], [ref] $pace) -or
                            $pace -gt 1000) {
                            throw 'Expected --pace-ms followed by an integer from 0 to 1000 for verify.'
                        }
                        $settings.PaceMs = $pace
                    }
                    default { throw "Unknown option: $option" }
                }
            }
            return $settings
        }
        default { throw "Unknown command: $operation" }
    }
}

function Start-DropcheckOutput {
    param([string] $Bridge, [string] $Output = 'stderr', [switch] $UseDefaults)

    $configuration = New-R3CliOutputConfiguration -FromEnvironment:(-not $UseDefaults)
    Start-R3CliSession -BridgePath $Bridge -Output $Output -Configuration $configuration
}

function Write-DropcheckError {
    param([string] $Code, [string] $Details, [string] $Bridge, $Session = $null, [switch] $UseDefaults)

    $owned = $null -eq $Session
    if ($owned) { $Session = Start-DropcheckOutput $Bridge -UseDefaults:$UseDefaults }
    try {
        $null = Show-R3Cli -Session $Session -InputObject @(
            (New-R3CliColoredFailure 'Dropcheck could not complete the command.')
            (New-DropcheckDiagnostic $Code $Details)
        )
    } finally {
        if ($owned) { Stop-R3CliSession -Session $Session }
    }
}

function Invoke-Dropcheck {
    param([string[]] $Tokens, [string] $Bridge)

    $session = $null
    try {
        try {
            $settings = Read-DropcheckArguments $Tokens
        } catch {
            Write-DropcheckError Dropcheck.InvalidArguments $_.Exception.Message $Bridge
            return 2
        }

        if ($settings.Operation -ceq 'help') {
            $session = Start-DropcheckOutput $Bridge
            $null = Show-R3Cli (New-DropcheckHelp $settings.Topic $settings.Sections) -Session $session
            return 0
        }
        if ($settings.Operation -ceq 'explain') {
            if ($settings.Code -cnotin $script:DiagnosticHelp.Keys) {
                Write-DropcheckError Dropcheck.UnknownDiagnostic $settings.Code $Bridge
                return 2
            }
            $session = Start-DropcheckOutput $Bridge
            $null = Show-R3Cli (New-DropcheckExplanation $settings.Code) -Session $session
            return 0
        }

        $live = $settings.Format -ceq 'human' -and $settings.Operation -ceq 'verify'
        if ($live) {
            $output = if ($env:DROPCHECK_HUMAN_OUTPUT -ceq 'stdout') { 'stdout' } else { 'stderr' }
            $session = Start-DropcheckOutput $Bridge -Output $output
            $steps = New-DropcheckStages
            $stages = Show-R3Cli $steps -Session $session
            $readStage = Get-R3CliStageHandle $steps 0
            $checkStage = Get-R3CliStageHandle $steps 1
            $summaryStage = Get-R3CliStageHandle $steps 2
        }
        try {
            $manifest = Read-DropcheckManifest $settings.Manifest
        } catch {
            if ($live) {
                Complete-R3CliTask $readStage failed
                Close-R3Cli $stages
            }
            Write-DropcheckError Dropcheck.InvalidManifest $_.Exception.Message $Bridge $session
            return 2
        }
        if ($live) {
            Complete-R3CliTask $readStage succeeded
            $null = Update-R3Cli $checkStage (New-R3CliActivityDisplay 'Check files')
            $clock = [Diagnostics.Stopwatch]::new()
            [long] $bytes = 0
            $progress = New-R3CliState @{
                Completed = 0; Total = $manifest.Files.Count; File = $manifest.Files[0].Path
                Bytes = 0; Elapsed = $clock.Elapsed; Compact = $settings.Compact
            }
            $liveMetrics = Show-R3Cli (New-R3CliBoundView $progress { param($frame) New-DropcheckProgress $frame }) -Session $session
        }

        $files = for ($index = 0; $index -lt $manifest.Files.Count; $index++) {
            $file = $manifest.Files[$index]
            if ($settings.Operation -ceq 'inspect') {
                New-DropcheckFileResult $file declared
                continue
            }
            if ($live -and $index -gt 0) {
                Set-R3CliState $progress @{
                    Completed = $index; Total = $manifest.Files.Count; File = $file.Path
                    Bytes = $bytes; Elapsed = $clock.Elapsed; Compact = $settings.Compact
                }
            }
            if ($live -and $settings.PaceMs -gt 0) { Start-Sleep -Milliseconds $settings.PaceMs }

            if ($live) { $clock.Start() }
            $result = Test-DropcheckFile $manifest.Root $file
            if ($live) { $clock.Stop() }
            if ($live -and ($result.Kind -ceq 'verified' -or $result.Code -ceq 'File.HashMismatch')) {
                $bytes += $result.Size
            }
            $result
        }

        $issues = @($files | Where-Object { $null -ne $_.Code }).Count -gt 0
        if ($live) {
            $checkState = if ($issues) { 'failed' } else { 'succeeded' }
            Remove-R3Cli $liveMetrics
            $finalProgress = New-R3CliTaskProgress $manifest.Files.Count $manifest.Files.Count -Unit files
            Complete-R3CliTask $checkStage $checkState -Progress $finalProgress
            $null = Update-R3Cli $summaryStage (New-R3CliActivityDisplay 'Summarize' -Spinner (New-R3CliSpinner))
        }

        if ($settings.Format -ceq 'data') {
            $json = ConvertTo-DropcheckResult $manifest @($files) $settings.Operation $Bridge
            [Console]::Out.WriteLine($json)
        } else {
            $report = New-DropcheckReport $manifest @($files) $settings.Operation
            if ($settings.Format -ceq 'presentation') {
                $json = ConvertTo-R3CliJson $report -BridgePath $Bridge
                [Console]::Out.WriteLine($json)
            } else {
                if ($live) {
                    $verified = @($files | Where-Object Kind -CEQ verified).Count
                    $metrics = New-DropcheckMetrics $verified $manifest.Files.Count $bytes $clock.Elapsed
                    Complete-R3CliTask $summaryStage succeeded
                    Close-R3Cli $stages
                    $null = Show-R3Cli $metrics -Session $session
                } else {
                    $session = Start-DropcheckOutput $Bridge
                }
                $null = Show-R3Cli $report -Session $session
            }
        }
        if ($issues) { return 1 }
        return 0
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'Configuration.Invalid*') { throw }
        Write-DropcheckError Dropcheck.InvalidArguments $_.Exception.Message $Bridge -UseDefaults
        return 2
    } finally {
        if ($null -ne $session) { Stop-R3CliSession -Session $session }
    }
}

try {
    if (-not $env:R3CLI_BUNDLE) { throw 'Set R3CLI_BUNDLE to an installed R3CLI presentation bundle.' }
    $bundle = (Resolve-Path -LiteralPath $env:R3CLI_BUNDLE).ProviderPath
    $bridge = Join-Path $bundle 'bin/R3Cli.Bridge.dll'
    Import-Module (Join-Path $bundle 'powershell/R3CLI.Presentation/R3CLI.Presentation.psd1') -DisableNameChecking
    exit (Invoke-Dropcheck @($args) $bridge)
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 2
}
