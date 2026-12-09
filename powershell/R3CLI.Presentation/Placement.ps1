function New-R3CliReservedHandle {
    param([string] $Kind = 'view')

    $handle = [pscustomobject]@{
        PSTypeName = 'R3Cli.Presentation.ViewHandle'
        Id = $null
        SessionId = $null
        PlacementKey = [Guid]::NewGuid().ToString('N')
    }
    if ($Kind -ceq 'task') { $handle.PSObject.TypeNames.Insert(0, 'R3Cli.Presentation.TaskHandle') }
    $handle
}

function Get-R3CliViewHandle {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0, ValueFromPipeline)][Collections.IDictionary] $View)

    process {
        if ($View['kind'] -cne 'view' -or $null -eq $View.PSObject.Properties['Handle']) {
            throw 'Expected a view created by New-R3CliView.'
        }
        $View.Handle
    }
}

function Get-R3CliStageHandle {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][Collections.IDictionary] $Stages,
        [Parameter(Mandatory, Position = 1)][int] $Index
    )

    if ($Stages['kind'] -cne 'stages-display' -or $Index -lt 0 -or $Index -ge $Stages['stages'].Count) {
        throw 'Expected an existing stage index in a stages display.'
    }
    Get-R3CliViewHandle $Stages['stages'][$Index]
}

function Add-R3CliMount {
    param([object] $Placement, [object] $Handle, [object[]] $Path)

    if ($Handle.SessionId -and $Handle.SessionId -cne $Placement.SessionId) {
        throw 'This R3CLI view belongs to another session.'
    }
    if (-not $Placement.Seen.Add($Handle.PlacementKey)) { throw 'An R3CLI view can only appear once in a placement.' }
    $Placement.Mounts.Add(@{ key = $Handle.PlacementKey; path = @($Placement.InputIndex) + $Path })
    if (-not $Handle.SessionId) { $Placement.Pending.Add($Handle.PlacementKey, $Handle) }
}

function Set-R3CliPlacement {
    param([object] $State, [string] $Operation, [Collections.Generic.List[object]] $Content, [hashtable] $Fields)

    $placement = @{
        SessionId = $State.Id
        InputIndex = 0
        Mounts = [Collections.Generic.List[object]]::new()
        Bindings = [Collections.Generic.List[object]]::new()
        PendingBindings = @{}
        Pending = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
        Seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    }
    $inputs = [Collections.Generic.List[object]]::new()
    foreach ($item in $Content) {
        $inputs.Add((ConvertTo-R3CliInput $item $State.Launch $placement))
        $placement.InputIndex++
    }
    $Fields.inputs = $inputs.ToArray()
    $Fields.mounts = $placement.Mounts.ToArray()
    $Fields.bindings = $placement.Bindings.ToArray()
    $reply = Invoke-R3CliRequest $State $Operation $Fields $placement.PendingBindings

    # Commit local handle identities only after validating the complete mount acknowledgement.
    try {
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        if ($reply['handle'] -isnot [string] -or -not $reply['handle'] -or
            ($Operation -ceq 'update' -and $reply['handle'] -cne $Fields.handle) -or
            $reply['changes']['mounted'] -isnot [array] -or
            $reply['changes']['mounted'].Count -ne $placement.Pending.Count) {
            throw 'The R3CLI bridge returned an invalid placement response.'
        }
        [void] $ids.Add($reply['handle'])
        foreach ($mount in $reply['changes']['mounted']) {
            $key = $mount['key']
            if (-not $key -or -not $placement.Pending.ContainsKey($key) -or -not $seen.Add($key) -or
                $mount['handle'] -isnot [string] -or -not $mount['handle'] -or -not $ids.Add($mount['handle'])) {
                throw 'The R3CLI bridge returned an invalid view mount.'
            }
            $kind = if ($placement.Pending[$key].PSObject.TypeNames -contains 'R3Cli.Presentation.TaskHandle') { 'task' } else { 'view' }
            if ($mount['kind'] -cne $kind) { throw 'The R3CLI bridge changed the kind of a mounted view.' }
        }
        foreach ($mount in $reply['changes']['mounted']) {
            $handle = $placement.Pending[$mount['key']]
            $handle.Id = $mount['handle']
            $handle.SessionId = $State.Id
        }
    } catch {
        Close-R3CliTransport $State
        throw
    }
    $reply
}
