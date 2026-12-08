function Read-R3CliJsonRecord {
    param([System.Text.Json.JsonElement] $Element, [bool] $ProjectSemantic = $true)

    if ($Element.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) { throw 'Expected an R3CLI record.' }
    $record = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
    foreach ($property in $Element.EnumerateObject()) {
        $record.Add($property.Name, (Read-R3CliJsonValue $property.Value $ProjectSemantic))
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
    param([System.Text.Json.JsonElement] $Element, [bool] $ProjectSemantic = $true)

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
            foreach ($value in $Element.EnumerateArray()) { $items.Add((Read-R3CliJsonValue $value $ProjectSemantic)) }
            return ,$items.ToArray()
        }
        Object {
            if ($ProjectSemantic) {
                $properties = @($Element.EnumerateObject())
                $tag = [System.Text.Json.JsonElement]::new()
                $value = [System.Text.Json.JsonElement]::new()
                if ($properties.Count -eq 2 -and $Element.TryGetProperty('$type', [ref]$tag) -and
                    $Element.TryGetProperty('value', [ref]$value)) {
                    $resolved = ConvertFrom-R3CliSemanticTag $tag.GetString() $value
                    return ,$resolved
                }
            }
            return (Read-R3CliJsonRecord $Element $ProjectSemantic)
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
            $data = Read-R3CliJsonValue ($document.RootElement.GetProperty('data'))
            return ,$data
        } finally {
            $document.Dispose()
        }
    }
}
