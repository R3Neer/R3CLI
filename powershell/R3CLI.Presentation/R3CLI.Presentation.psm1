Set-StrictMode -Version Latest

$script:Sessions = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
$script:CurrentSessionId = $null
$script:RenderingBinding = $false
$script:StateValues = [Runtime.CompilerServices.ConditionalWeakTable[object, object]]::new()
$script:SessionOrder = [Collections.Generic.List[string]]::new()

. (Join-Path $PSScriptRoot 'LocalConnection.ps1')
. (Join-Path $PSScriptRoot 'Transport.ps1')
. (Join-Path $PSScriptRoot 'Configuration.ps1')
. (Join-Path $PSScriptRoot 'Placement.ps1')
. (Join-Path $PSScriptRoot 'Bindings.ps1')
. (Join-Path $PSScriptRoot 'Tasks.ps1')
. (Join-Path $PSScriptRoot 'Components.ps1')
. (Join-Path $PSScriptRoot 'Results.ps1')
. (Join-Path $PSScriptRoot 'Collections.ps1')

$ExecutionContext.SessionState.Module.OnRemove = {
    foreach ($state in @($script:Sessions.Values)) {
        Close-R3CliTransport $state
    }
}

Export-ModuleMember -Function @(
    'Start-R3CliSession', 'Stop-R3CliSession', 'Show-R3Cli', 'Update-R3Cli', 'Close-R3Cli', 'Remove-R3Cli', 'Get-R3CliViewHandle', 'Get-R3CliStageHandle',
    'New-R3CliOutputConfiguration', 'New-R3CliState', 'Set-R3CliState', 'New-R3CliBoundText', 'New-R3CliBoundSubtext', 'New-R3CliBoundColoredText',
    'New-R3CliBoundField', 'New-R3CliBoundView', 'New-R3CliTaskProgress', 'Complete-R3CliTask',
    'ConvertTo-R3CliJson', 'ConvertFrom-R3CliResult', 'ConvertTo-R3CliResult',
    'ConvertTo-R3CliTableResult', 'ConvertTo-R3CliTreeResult',
    'New-R3CliText', 'New-R3CliSubtext', 'New-R3CliColoredText', 'New-R3CliInline', 'New-R3CliLine', 'New-R3CliView',
    'New-R3CliTitle', 'New-R3CliCommand', 'New-R3CliBlankLine', 'New-R3CliField',
    'New-R3CliSeparator', 'New-R3CliTabLeader', 'New-R3CliSection', 'New-R3CliBanner', 'New-R3CliLiteralBlock',
    'New-R3CliWarning', 'New-R3CliInfo', 'New-R3CliSuccess', 'New-R3CliFailure', 'New-R3CliActivity', 'New-R3CliDiagnostic',
    'New-R3CliColumn', 'New-R3CliTable', 'New-R3CliSemanticValue', 'New-R3CliTreeNode', 'New-R3CliTree',
    'New-R3CliSpinner', 'New-R3CliProgressBar', 'New-R3CliActivityDisplay', 'New-R3CliProgressDisplay', 'New-R3CliStagesDisplay',
    'New-R3CliOptionName', 'New-R3CliArgumentName', 'New-R3CliSyntaxSequence', 'New-R3CliOptional', 'New-R3CliRepeated',
    'New-R3CliAlternatives', 'New-R3CliHelpSection', 'New-R3CliHelp',
    'Select-R3CliHelpSection', 'Edit-R3CliHelp', 'Add-R3CliHelpContent', 'Add-R3CliHelpSection',
    'New-R3CliColoredWarning', 'New-R3CliColoredInfo', 'New-R3CliColoredSuccess',
    'New-R3CliColoredFailure', 'New-R3CliColoredActivity'
)
