function Get-R3CliSemanticWireValue {
    param([AllowNull()][object] $Value)

    if ($null -eq $Value) { return }
    if ($Value.PSObject.TypeNames -contains 'R3Cli.Presentation.SemanticValue') { return $Value }
    if ($Value -is [DateTimeOffset]) { return (New-R3CliSemanticValue timestamp $Value) }
    if ($Value -is [DateTime]) {
        if ($Value.Kind -eq [DateTimeKind]::Unspecified) { throw 'A timestamp requires a UTC offset.' }
        return (New-R3CliSemanticValue timestamp ([DateTimeOffset] $Value))
    }
    if ($Value -is [DateOnly]) { return (New-R3CliSemanticValue calendar-date $Value) }
    if ($Value -is [TimeOnly]) { return (New-R3CliSemanticValue time-of-day $Value) }
    if ($Value -is [TimeSpan]) {
        return (New-R3CliSemanticValue duration ([long] ([decimal] $Value.Ticks * 100)))
    }
    if ($Value -is [byte[]]) { return (New-R3CliSemanticValue binary $Value) }
    if ($Value -is [System.Management.Automation.SemanticVersion]) { return (New-R3CliSemanticValue semver $Value) }
}

function ConvertTo-R3CliPortableValue {
    param(
        [AllowNull()][object] $Value,
        [Collections.Generic.HashSet[object]] $Ancestors = [Collections.Generic.HashSet[object]]::new(
            [Collections.Generic.ReferenceEqualityComparer]::Instance)
    )

    $semantic = Get-R3CliSemanticWireValue $Value
    if ($null -ne $semantic) { return [ordered]@{ '$type' = $semantic['$type']; value = $semantic['value'] } }
    if ($null -eq $Value -or $Value -is [string] -or $Value -is [bool]) { return $Value }
    if ($Value -is [char]) { return [string] $Value }
    if ($Value -is [double] -or $Value -is [single] -or $Value -is [decimal]) {
        if (-not [double]::IsFinite([double] $Value)) { throw 'Portable numbers must be finite.' }
        return $Value
    }
    if ($Value -is [sbyte] -or $Value -is [byte] -or $Value -is [int16] -or $Value -is [uint16] -or
        $Value -is [int] -or $Value -is [uint32] -or $Value -is [long] -or $Value -is [ulong] -or
        $Value -is [System.Numerics.BigInteger]) {
        if ($Value -lt [long]::MinValue -or $Value -gt [long]::MaxValue) {
            throw 'Portable integers must fit in a signed 64-bit value.'
        }
        return [long] $Value
    }

    $record = $Value -is [Collections.IDictionary] -or $Value -is [pscustomobject]
    if (-not $record -and $Value -isnot [Collections.IList]) { throw 'Value has no portable representation.' }
    if (-not $Ancestors.Add($Value)) { throw 'Portable values cannot contain cycles.' }
    try {
        if ($record) {
            $fields = Copy-R3CliFields $Value
            foreach ($key in @($fields.Keys)) {
                $fields[$key] = ConvertTo-R3CliPortableValue $fields[$key] $Ancestors
            }
            if ($fields.PSBase.Count -eq 2 -and $fields.Contains('$type') -and $fields.Contains('value')) {
                return [ordered]@{ '$type' = 'record'; value = $fields }
            }
            return $fields
        }

        $items = [Collections.Generic.List[object]]::new()
        foreach ($item in $Value) { $items.Add((ConvertTo-R3CliPortableValue $item $Ancestors)) }
        return ,$items.ToArray()
    } finally {
        [void] $Ancestors.Remove($Value)
    }
}

function ConvertTo-R3CliResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][AllowNull()][AllowEmptyCollection()][AllowEmptyString()]
        [object] $InputObject,
        [Collections.IDictionary] $Schema,
        [string] $SchemaId,
        [string] $BridgePath,
        [string] $DotNetPath
    )
    process {
        if ($PSBoundParameters.ContainsKey('SchemaId') -and ($null -eq $Schema -or -not $SchemaId)) {
            throw 'A named result needs a schema identifier and an inline schema.'
        }
        $envelope = [ordered]@{ version = 1; data = ConvertTo-R3CliPortableValue $InputObject }
        if ($null -ne $Schema) { $envelope.schema = $Schema }
        $launch = if ($BridgePath -or $DotNetPath) { Get-R3CliLaunchSpec $BridgePath $DotNetPath }
        $arguments = if ($SchemaId) { @('--schema-id', $SchemaId) }
        Invoke-R3CliOneShot '--encode-result' (ConvertTo-R3CliWireJson $envelope) $launch -Arguments $arguments
    }
}

function ConvertTo-R3CliTableResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][object] $Table,
        [Collections.IDictionary] $Schema,
        [string] $SchemaId,
        [string] $BridgePath,
        [string] $DotNetPath
    )
    process {
        if ($Table.PSObject.TypeNames -notcontains 'R3Cli.Presentation.Table') { throw 'Expected an R3CLI table.' }
        $options = @{} + $PSBoundParameters
        $options.Remove('Table')
        if (-not $options.ContainsKey('Schema') -and $null -ne $Table.R3CliRowSchema) {
            $options.Schema = @{ type = 'sequence'; items = @{ type = 'record' } + $Table.R3CliRowSchema }
        }
        ConvertTo-R3CliResult -InputObject $Table.R3CliRows @options
    }
}

function ConvertTo-R3CliTreeResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][object] $Tree,
        [Collections.IDictionary] $Schema,
        [string] $SchemaId,
        [string] $BridgePath,
        [string] $DotNetPath
    )
    process {
        if ($Tree.PSObject.TypeNames -notcontains 'R3Cli.Presentation.Tree') { throw 'Expected an R3CLI tree.' }
        $options = @{} + $PSBoundParameters
        $options.Remove('Tree')
        ConvertTo-R3CliResult -InputObject $Tree.R3CliTreeData @options
    }
}

function Read-R3CliJsonRecord {
    param([System.Text.Json.JsonElement] $Element, [bool] $ProjectSemantic = $true, [bool] $PreserveTypes = $false)

    if ($Element.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) { throw 'Expected an R3CLI record.' }
    $record = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
    foreach ($property in $Element.EnumerateObject()) {
        $record.Add($property.Name, (Read-R3CliJsonValue $property.Value $ProjectSemantic $PreserveTypes))
    }
    $record
}

function ConvertFrom-R3CliSemanticTag {
    param([string] $Type, [System.Text.Json.JsonElement] $Value)

    $invariant = [Globalization.CultureInfo]::InvariantCulture
    switch -CaseSensitive ($Type) {
        bytesize { return $Value.GetInt64() }
        duration {
            [long] $nanoseconds = $Value.GetInt64()
            [long] $remainder = 0
            $ticks = [Math]::DivRem($nanoseconds, [long]100, [ref]$remainder)
            if ($remainder -eq 0) { return [TimeSpan]::FromTicks($ticks) }
            return $nanoseconds
        }
        timestamp { return [DateTimeOffset]::Parse($Value.GetString(), $invariant) }
        'calendar-date' { return [DateOnly]::ParseExact($Value.GetString(), 'yyyy-MM-dd', $invariant) }
        'time-of-day' { return [TimeOnly]::Parse($Value.GetString(), $invariant) }
        semver { return $Value.GetString() }
        percentage { return [decimal]::Parse($Value.GetString(), $invariant) }
        'transfer-rate' { return [decimal]::Parse($Value.GetString(), $invariant) }
        binary { return ,([Convert]::FromBase64String($Value.GetString())) }
        record { return (Read-R3CliJsonRecord $Value $true) }
        default { throw "Unknown R3CLI semantic type '$Type'." }
    }
}

function Read-R3CliJsonValue {
    param([System.Text.Json.JsonElement] $Element, [bool] $ProjectSemantic = $true, [bool] $PreserveTypes = $false)

    switch ($Element.ValueKind) {
        Null { return $null }
        True { return $true }
        False { return $false }
        String { return $Element.GetString() }
        Number {
            if ($Element.GetRawText() -cmatch '[.eE]') { return $Element.GetDouble() }
            return $Element.GetInt64()
        }
        Array {
            $items = [Collections.Generic.List[object]]::new()
            foreach ($value in $Element.EnumerateArray()) { $items.Add((Read-R3CliJsonValue $value $ProjectSemantic $PreserveTypes)) }
            return ,$items.ToArray()
        }
        Object {
            if ($ProjectSemantic) {
                $properties = @($Element.EnumerateObject())
                $tag = [System.Text.Json.JsonElement]::new()
                $value = [System.Text.Json.JsonElement]::new()
                if ($properties.Count -eq 2 -and $Element.TryGetProperty('$type', [ref]$tag) -and
                    $Element.TryGetProperty('value', [ref]$value)) {
                    $kind = $tag.GetString()
                    if ($kind -ceq 'record') { return (Read-R3CliJsonRecord $value $true $PreserveTypes) }
                    if ($PreserveTypes) {
                        return (New-R3CliSemanticValue $kind (Read-R3CliJsonValue $value $false))
                    }
                    $resolved = ConvertFrom-R3CliSemanticTag $kind $value
                    return ,$resolved
                }
            }
            return (Read-R3CliJsonRecord $Element $ProjectSemantic $PreserveTypes)
        }
        default { throw 'Invalid compact JSON value from the R3CLI bridge.' }
    }
}

function Resolve-R3CliResultSchema {
    param([string] $Json, [scriptblock] $SchemaResolver)

    $options = [System.Text.Json.JsonDocumentOptions]::new()
    $options.MaxDepth = 256
    $document = [System.Text.Json.JsonDocument]::Parse($Json, $options)
    try {
        $root = $document.RootElement
        $reference = [System.Text.Json.JsonElement]::new()
        if ($root.ValueKind -ne [System.Text.Json.JsonValueKind]::Object -or
            -not $root.TryGetProperty('schema', [ref]$reference) -or
            $reference.ValueKind -ne [System.Text.Json.JsonValueKind]::String) {
            return $Json
        }

        $identifier = $reference.GetString()
        $schema = & $SchemaResolver $identifier
        if ($schema -is [string]) { $resolved = $schema }
        elseif ($schema -is [System.Collections.IDictionary]) { $resolved = ConvertTo-R3CliWireJson $schema }
        else { throw "The R3CLI schema '$identifier' did not resolve to an inline schema." }

        $schemaDocument = [System.Text.Json.JsonDocument]::Parse($resolved, $options)
        try {
            if ($schemaDocument.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) {
                throw "The R3CLI schema '$identifier' did not resolve to an inline schema."
            }
            $fields = foreach ($property in $root.EnumerateObject()) {
                $name = ConvertTo-R3CliWireJson $property.Name
                $value = if ($property.Name -ceq 'schema') { $resolved } else { $property.Value.GetRawText() }
                $name + ':' + $value
            }
            return '{' + ($fields -join ',') + '}'
        } finally {
            $schemaDocument.Dispose()
        }
    } finally {
        $document.Dispose()
    }
}

function ConvertFrom-R3CliResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][string] $InputObject,
        [scriptblock] $SchemaResolver,
        [switch] $PreserveTypes,
        [string] $BridgePath,
        [string] $DotNetPath
    )
    process {
        $request = if ($null -ne $SchemaResolver) { Resolve-R3CliResultSchema $InputObject $SchemaResolver }
                   else { $InputObject }
        $launch = if ($BridgePath -or $DotNetPath) { Get-R3CliLaunchSpec $BridgePath $DotNetPath }
        $normalized = Invoke-R3CliOneShot '--normalize-result' $request $launch
        $options = [System.Text.Json.JsonDocumentOptions]::new()
        $options.MaxDepth = 256
        $document = [System.Text.Json.JsonDocument]::Parse($normalized, $options)
        try {
            $data = Read-R3CliJsonValue ($document.RootElement.GetProperty('data')) $true $PreserveTypes
            return ,$data
        } finally {
            $document.Dispose()
        }
    }
}
