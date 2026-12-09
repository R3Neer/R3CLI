param([string] $Module, [string] $Bridge, [string] $DotNet, [string] $Config)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Import-Module -Name $Module

$session = Start-R3CliSession -BridgePath $Bridge -DotNetPath $DotNet -ConfigPath $Config
try {
    $source = New-R3CliState 2
    if ($source.PSObject.Properties['R3CliStateValue'] -or $source.PSObject.Properties['Value'].IsSettable) {
        throw 'State must publish changes through Set-R3CliState.'
    }
    $text = New-R3CliBoundText $source -Format { param($value) "Remaining: $value" }
    $subtext = New-R3CliBoundSubtext $source -Format {
        param($value)
        if ($value -eq 7) { throw 'Formatter failed' }
        "Subtext: $value"
    }
    $colored = New-R3CliBoundColoredText $source -Colour '#84ACFF' -Format { param($value) "Colored: $value" }
    $field = New-R3CliBoundField 'Tracked' $source
    $child = New-R3CliBoundView $source { param($value) "Bound view: $value" }

    $static = ConvertTo-R3CliJson $text | ConvertFrom-Json
    if ($static.component.text -cne 'Remaining: 2') { throw 'Static export must capture the bound value.' }
    $group = Show-R3Cli (New-R3CliLine $text ' / ' $subtext) $colored $field $child
    Set-R3CliState $source 3
    try {
        Set-R3CliState $source 7
        throw 'A formatter failure was swallowed.'
    } catch {
        if ($_.Exception.Message -cne 'Formatter failed') { throw }
    }
    if ($source.Value -ne 7) { throw 'A failed callback must preserve the assigned source value.' }
    Set-R3CliState $source 4

    $null = Update-R3Cli (Get-R3CliViewHandle $child) 'Replaced child'
    Set-R3CliState $source 5
    Close-R3Cli $group
    Set-R3CliState $source 7

    $cellState = New-R3CliState 'created'
    $calls = @{ Column = 0; Format = 0 }
    $cell = New-R3CliBoundText $cellState -Format ({
        param($value)
        $calls.Format++
        "Direct: $value"
    }.GetNewClosure())
    $custom = New-R3CliColumn 'Formatted' -Field sample -Presentation ({
        param($sample)
        $calls.Column++
        New-R3CliBoundSubtext $cellState -Format ({ param($value) "${sample}: $value" }.GetNewClosure())
    }.GetNewClosure())
    $table = New-R3CliTable -Columns @((New-R3CliColumn 'Direct' -Field direct), $custom) -Rows @(
        @{ direct = 'Static cell'; sample = 'First' }
        @{ direct = $cell; sample = 'Second' }
    )
    if ($calls.Column -ne 2) { throw 'Column presentation must run once per cell during construction.' }
    Set-R3CliState $cellState 'exported'
    $export = ConvertTo-R3CliJson $table | ConvertFrom-Json
    if ($export.component.rows[0][0].text -cne 'Static cell' -or
        $export.component.rows[1][0].text -cne 'Direct: exported' -or
        $export.component.rows[1][1].text -cne 'Second: exported') {
        throw 'Table export must capture both kinds of bound cells at their original positions.'
    }

    $beforeMount = $calls.Format
    Set-R3CliState $cellState 'mounted'
    if ($calls.Format -ne $beforeMount) { throw 'A static table export must not subscribe to the state.' }
    $tableGroup = Show-R3Cli 'Table binding test' (New-R3CliSection Status -Children @($table))
    Set-R3CliState $cellState 'updated'
    $latest = ConvertTo-R3CliJson $table | ConvertFrom-Json
    if ($latest.component.rows[1][0].text -cne 'Direct: updated' -or
        $latest.component.rows[1][1].text -cne 'Second: updated' -or
        $export.component.rows[1][0].text -cne 'Direct: exported' -or $calls.Column -ne 2) {
        throw 'Refreshing bindings must preserve earlier exports and captured column presentation.'
    }
    Close-R3Cli $tableGroup
    $beforeClose = $calls.Format
    Set-R3CliState $cellState 'closed'
    if ($calls.Format -ne $beforeClose) { throw 'Closing the table group must detach bound cells.' }

    $stages = New-R3CliStagesDisplay 'Test tasks' -Stages @(
        (New-R3CliActivityDisplay 'Check test files')
        (New-R3CliActivityDisplay 'Summarize')
    )
    $stageGroup = Show-R3Cli $stages
    try {
        Complete-R3CliTask $stageGroup succeeded
        throw 'A regular view accepted task completion.'
    } catch {
        if ($_.Exception.Message -cne 'Expected an R3CLI task handle.') { throw }
    }
    $check = Get-R3CliStageHandle $stages 0
    Complete-R3CliTask $check failed -Progress (New-R3CliTaskProgress 2 3 -Unit files) -Diagnostic (
        New-R3CliDiagnostic error 'Test.Missing' 'Missing test file'
    )
    try {
        Complete-R3CliTask $check succeeded
        throw 'An already finished task accepted a second outcome.'
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'View.Closed*') { throw }
    }
    Complete-R3CliTask (Get-R3CliStageHandle $stages 1) cancelled
    Close-R3Cli $stageGroup
} finally {
    Stop-R3CliSession $session
}

@{ adapter = 'powershell'; bindings = 'ok'; tasks = 'ok' } | ConvertTo-Json -Compress
