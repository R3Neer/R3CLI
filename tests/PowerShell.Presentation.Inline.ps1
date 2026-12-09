param([string] $Module, [string] $Config)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Import-Module -Name $Module

$state = New-R3CliState 'before'
$group = New-R3CliInline -Items @(
    'name'
    (New-R3CliInline (New-R3CliTabLeader 8 '.') (New-R3CliBoundSubtext $state))
)
$table = New-R3CliTable -Columns 'File' -Rows @(@{ file = $group })
$initial = ConvertTo-R3CliJson $table | ConvertFrom-Json
if ($initial.component.rows[0][0].kind -cne 'inline') { throw 'Expected a group in the exported cell.' }

try {
    $null = New-R3CliInline (New-R3CliLine 'block')
    throw 'A block was accepted in an inline group.'
} catch {
    if ($_.Exception.Message -cne 'Expected an inline component or a string.') { throw }
}

$session = Start-R3CliSession -ConfigPath $Config
try {
    $null = Show-R3Cli (New-R3CliLine '-> ' (New-R3CliInline) $group) -Session $session
    $mounted = Show-R3Cli $table -Session $session
    Set-R3CliState $state 'after'
    Close-R3Cli $mounted
    Set-R3CliState $state 'closed'
} finally {
    Stop-R3CliSession $session
}

ConvertTo-R3CliJson $table
