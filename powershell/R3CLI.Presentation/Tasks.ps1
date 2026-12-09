function New-R3CliTaskProgress {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][long] $Completed,
        [Parameter(Position = 1)][Nullable[long]] $Total,
        [string] $Unit
    )

    if ($Completed -lt 0 -or ($null -ne $Total -and $Total -lt $Completed)) { throw 'Task progress requires 0 <= completed <= total.' }
    $progress = [ordered]@{ completed = $Completed; total = $Total }
    if ($PSBoundParameters.ContainsKey('Unit')) { $progress.unit = $Unit }
    $progress.PSObject.TypeNames.Insert(0, 'R3Cli.Presentation.TaskProgress')
    $progress
}

function Assert-R3CliKnownTaskProgress {
    param([Collections.IDictionary] $Progress)

    if ($Progress.PSObject.TypeNames -notcontains 'R3Cli.Presentation.TaskProgress') {
        throw 'Expected progress created by New-R3CliTaskProgress.'
    }
    if ($null -eq $Progress['total']) { throw 'Determinate task progress requires a known total.' }
}

function Complete-R3CliTask {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][object] $Handle,
        [Parameter(Mandatory, Position = 1)][ValidateSet('succeeded', 'failed', 'cancelled')][string] $Outcome,
        [Collections.IDictionary] $Progress,
        [Collections.IDictionary] $Diagnostic
    )

    process {
        Assert-R3CliMutable
        if ($Handle.PSObject.TypeNames -notcontains 'R3Cli.Presentation.TaskHandle') {
            throw 'Expected an R3CLI task handle.'
        }
        $state = Get-R3CliHandleState $Handle
        $fields = @{ handle = $Handle.Id; outcome = $Outcome.ToLowerInvariant() }
        if ($null -ne $Progress) {
            Assert-R3CliKnownTaskProgress $Progress
            $fields.progress = $Progress
        }
        if ($null -ne $Diagnostic) {
            if ($Outcome -ine 'failed' -or $Diagnostic['kind'] -cne 'diagnostic') {
                throw 'Only failed tasks accept an R3CLI diagnostic.'
            }
            $inputValue = ConvertTo-R3CliInput $Diagnostic $state.Launch
            $fields.diagnostic = $inputValue['document']['component']
        }
        $null = Invoke-R3CliRequest $state 'finish-task' $fields
    }
}
