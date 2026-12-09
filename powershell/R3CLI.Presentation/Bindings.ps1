function New-R3CliState {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowNull()][object] $Value)

    $state = [pscustomobject]@{ PSTypeName = 'R3Cli.Presentation.State' }
    $storage = @{ Value = $Value }
    $getter = { ,$storage.Value }.GetNewClosure()
    $state.PSObject.Properties.Add([psscriptproperty]::new('Value', $getter))
    $script:StateValues.Add($state.PSObject, $storage)
    $state
}

function Get-R3CliStateStorage {
    param([object] $Source)

    $storage = $null
    if (-not $script:StateValues.TryGetValue($Source.PSObject, [ref] $storage)) {
        throw 'Expected a state created by New-R3CliState.'
    }
    $storage
}

function Assert-R3CliMutable {
    if ($script:RenderingBinding) { throw 'An R3CLI binding callback cannot modify presentation or state.' }
}

function Set-R3CliState {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][object] $Source,
        [Parameter(Mandatory, Position = 1)][AllowNull()][object] $Value
    )

    Assert-R3CliMutable
    $storage = Get-R3CliStateStorage $Source
    $storage.Value = $Value
    $failure = $null
    foreach ($session in @($script:Sessions.Values)) {
        $updates = [Collections.Generic.List[object]]::new()
        try {
            foreach ($slot in $session.Bindings.GetEnumerator()) {
                if (-not [object]::ReferenceEquals($slot.Value.Source.PSObject, $Source.PSObject)) { continue }
                $inputValue = ConvertTo-R3CliBindingInput $slot.Value $session.Launch
                $updates.Add(@{ binding = $slot.Key; input = $inputValue })
            }
            if ($updates.Count) {
                $null = Invoke-R3CliRequest $session 'bind-update' @{ updates = $updates.ToArray() }
            }
        } catch {
            if ($null -eq $failure) { $failure = $_ }
        }
    }
    if ($null -ne $failure) { $PSCmdlet.ThrowTerminatingError($failure) }
}

function New-R3CliBinding {
    param([object] $Source, [string] $Kind, [scriptblock] $Build, [hashtable] $Options = @{})

    if ($script:RenderingBinding) { throw 'An R3CLI binding callback cannot introduce another binding.' }
    $null = Get-R3CliStateStorage $Source
    $node = New-R3CliComponent $(if ($Kind -ceq 'view-content') { 'view' } else { $Kind })
    $binding = @{ Source = $Source; Kind = $Kind; Build = $Build; Options = $Options }
    $node.PSObject.Properties.Add([psnoteproperty]::new('R3CliBinding', $binding))
    $node
}

function New-R3CliBoundText {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][object] $Source, [scriptblock] $Format, [string] $Alignment)

    $options = @{}
    if ($Alignment) { $options.Alignment = $Alignment }
    New-R3CliBinding $Source text $Format $options
}

function New-R3CliBoundSubtext {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][object] $Source, [scriptblock] $Format, [string] $Alignment)

    $options = @{}
    if ($Alignment) { $options.Alignment = $Alignment }
    New-R3CliBinding $Source subtext $Format $options
}

function New-R3CliBoundColoredText {
    [CmdletBinding(DefaultParameterSetName = 'Inherit')]
    param(
        [Parameter(Mandatory, Position = 0)][object] $Source,
        [Parameter(ParameterSetName = 'Literal', Mandatory)][Alias('Color')][string] $Colour,
        [Parameter(ParameterSetName = 'Token', Mandatory)][string] $Token,
        [scriptblock] $Format,
        [string] $Alignment
    )

    $options = @{}
    if ($Colour) { $options.Colour = $Colour }
    if ($Token) { $options.Token = $Token }
    if ($Alignment) { $options.Alignment = $Alignment }
    New-R3CliBinding $Source 'colored-text' $Format $options
}

function New-R3CliBoundField {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Label,
        [Parameter(Mandatory, Position = 1)][object] $Source,
        [Collections.IDictionary] $Separator
    )

    $options = @{ Label = $Label }
    if ($null -ne $Separator) { $options.Separator = $Separator }
    New-R3CliBinding $Source field $null $options
}

function New-R3CliBoundView {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][object] $Source,
        [Parameter(Mandatory, Position = 1)][scriptblock] $Build
    )

    New-R3CliView (New-R3CliBinding $Source 'view-content' $Build)
}

function ConvertTo-R3CliBindingInput {
    param([hashtable] $Binding, [object] $Launch)

    if ($script:RenderingBinding) { throw 'An R3CLI binding callback cannot contain another binding.' }
    $script:RenderingBinding = $true
    $ErrorActionPreference = 'Stop'
    try {
        $value = (Get-R3CliStateStorage $Binding.Source).Value
        $build = $Binding.Build
        $options = $Binding.Options
        if ($Binding.Kind -ceq 'view-content') {
            $component = New-R3CliView -Children @(& $build $value)
        } else {
            if ($null -ne $build) {
                $values = @(& $build $value)
                if ($values.Count -ne 1) { throw 'An R3CLI text formatter must produce one value.' }
                $value = $values[0]
            }
            $component = switch -CaseSensitive ($Binding.Kind) {
                text { New-R3CliText -Value $value @options }
                subtext { New-R3CliSubtext -Value $value @options }
                'colored-text' { New-R3CliColoredText -Value $value @options }
                field { New-R3CliField -Value $value @options }
            }
        }
        ConvertTo-R3CliInput $component $Launch
    } finally { $script:RenderingBinding = $false }
}

function Sync-R3CliBindings {
    param([object] $State, [Collections.IDictionary] $Reply, [hashtable] $Pending)

    $changes = $Reply['changes']
    if ($null -eq $Pending) { $Pending = @{} }
    try {
        if ($changes -isnot [Collections.IDictionary] -or $changes['attached'] -isnot [array] -or
            $changes['detached'] -isnot [array] -or $changes['attached'].Count -ne $Pending.Count) {
            throw 'The R3CLI bridge returned invalid binding changes.'
        }
        $attached = @{}
        $keys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $detached = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($entry in $changes['attached']) {
            $key = $entry['key']
            $id = $entry['binding']
            if (-not $key -or -not $Pending.ContainsKey($key) -or -not $keys.Add($key) -or
                $id -isnot [string] -or -not $id -or $State.Bindings.ContainsKey($id) -or $attached.ContainsKey($id)) {
                throw 'The R3CLI bridge returned an invalid binding attachment.'
            }
            $attached.Add($id, $Pending[$key])
        }
        foreach ($id in $changes['detached']) {
            if ($id -isnot [string] -or -not $State.Bindings.ContainsKey($id) -or -not $detached.Add($id)) {
                throw 'The R3CLI bridge detached an unknown binding.'
            }
        }
        foreach ($id in $detached) { [void] $State.Bindings.Remove($id) }
        foreach ($id in $attached.Keys) { $State.Bindings.Add($id, $attached[$id]) }
    } catch {
        Close-R3CliTransport $State
        throw
    }
}
