function Copy-R3CliFields {
    param([object] $Value)

    $fields = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
    if ($Value -is [Collections.IDictionary]) {
        foreach ($entry in $Value.GetEnumerator()) {
            if ($entry.Key -isnot [string]) { throw 'Named fields require string keys.' }
            $fields.Add($entry.Key, $entry.Value)
        }
    } else {
        foreach ($property in $Value.PSObject.Properties) {
            $fields.Add($property.Name, $property.Value)
        }
    }
    $fields
}

function New-R3CliColumn {
    [CmdletBinding(DefaultParameterSetName = 'Field')]
    param(
        [Parameter(Mandatory, Position = 0)][ValidateNotNullOrWhiteSpace()][string] $Header,
        [Parameter(Mandatory, ParameterSetName = 'Field')][ValidateNotNullOrEmpty()][string] $Field,
        [Parameter(Mandatory, ParameterSetName = 'Index')][ValidateRange(0, 2147483647)][int] $Index,
        [Parameter(Mandatory, ParameterSetName = 'Selector')][scriptblock] $Selector,
        [scriptblock] $Presentation,
        [ValidateSet('auto', 'left', 'right', 'center')][string] $Alignment = 'auto'
    )
    $column = [ordered]@{ header = $Header; alignment = $Alignment.ToLowerInvariant() }
    switch ($PSCmdlet.ParameterSetName) {
        Field { $column.field = $Field }
        Index { $column.index = $Index }
        Selector { $column.selector = $Selector }
    }
    if ($null -ne $Presentation) { $column.presentation = $Presentation }
    $column
}

function Get-R3CliCellCategory {
    param([AllowNull()][object] $Value, [string] $SemanticType)

    if ($null -eq $Value) { return }
    if (-not $SemanticType) {
        $semantic = Get-R3CliSemanticWireValue $Value
        if ($null -ne $semantic) { $SemanticType = $semantic['$type'] }
    }
    if ($SemanticType) {
        switch ($SemanticType) {
            { $_ -in 'bytesize', 'percentage', 'transfer-rate' } { return 'number' }
            { $_ -in 'timestamp', 'calendar-date', 'time-of-day' } { return 'date-time' }
            duration { return 'duration' }
            { $_ -in 'semver', 'binary' } { return 'other' }
        }
    }
    switch ([Type]::GetTypeCode($Value.GetType())) {
        { $_ -in 'String', 'Char' } { return 'text' }
        Boolean { return 'boolean' }
        { $_ -in 'SByte', 'Byte', 'Int16', 'UInt16', 'Int32', 'UInt32', 'Int64', 'UInt64', 'Single', 'Double', 'Decimal' } {
            return 'number'
        }
        default { if ($Value -is [System.Numerics.BigInteger]) { return 'number' }; return 'other' }
    }
}

function New-R3CliTable {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][AllowEmptyCollection()][object[]] $Columns,
        [Parameter(Mandatory, Position = 1)][ValidateNotNullOrEmpty()][object[]] $Rows,
        [Collections.IDictionary] $RowSchema
    )

    $selectors = @(for ($index = 0; $index -lt $Columns.Count; $index++) {
        $column = $Columns[$index]
        if ($column -is [string]) { $column = New-R3CliColumn $column -Index $index }
        if ($column -isnot [Collections.IDictionary]) { throw 'Expected an R3CLI column or a header string.' }
        $column
    })
    $wireColumns = @(for ($index = 0; $index -lt $Columns.Count; $index++) {
        $column = @($selectors)[$index]
        $wire = [ordered]@{ header = $column['header']; alignment = $column['alignment'] }
        if ($null -eq $RowSchema -or $column.Contains('selector')) { $wire.index = $index }
        elseif ($column.Contains('field')) { $wire.field = $column['field'] }
        else { $wire.index = $column['index'] }
        $wire
    })

    $projectSchema = $null -ne $RowSchema -and @($selectors | Where-Object { $_.Contains('selector') }).Count -gt 0
    $categorySets = @(for ($index = 0; $index -lt $Columns.Count; $index++) {
        ,([Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal))
    })
    $wireRows = [Collections.Generic.List[object]]::new()
    $sourceRows = [Collections.Generic.List[object]]::new()
    $schemaRows = [Collections.Generic.List[object]]::new()
    $overrides = [Collections.Generic.List[object]]::new()
    for ($rowIndex = 0; $rowIndex -lt $Rows.Count; $rowIndex++) {
        $source = $Rows[$rowIndex]
        if ($null -eq $source) { throw "Row $($rowIndex + 1) cannot be null." }
        $row = if ($source -is [Collections.IDictionary]) { Copy-R3CliFields $source }
               elseif ($source -is [pscustomobject]) { Copy-R3CliFields $source }
               elseif ($source -is [Collections.IList]) { ,@($source) }
        $schemaRow = if ($null -ne $RowSchema) {
            if ($row -isnot [Collections.IDictionary]) { throw 'A row schema requires named rows.' }
            ConvertTo-R3CliPortableValue $row
        }
        if ($projectSchema) { $schemaRows.Add($schemaRow) }
        $selected = [Collections.Generic.List[object]]::new()
        $presented = [Collections.Generic.List[object]]::new()
        for ($index = 0; $index -lt $Columns.Count; $index++) {
            $column = @($selectors)[$index]
            try {
                $field = $null
                if ($column.Contains('selector')) {
                    $value = & $column['selector'] $source
                } elseif ($column.Contains('field')) {
                    $field = $column['field']
                    if ($row -isnot [Collections.IDictionary] -or -not $row.Contains($field)) {
                        throw "Missing field '$field'."
                    }
                    $value = $row[[string] $field]
                } else {
                    $position = $column['index']
                    if ($null -eq $row -or $position -lt 0 -or $position -ge $row.PSBase.Count) { throw "Missing index $position." }
                    if ($row -is [Collections.IDictionary]) { $field = @($row.Keys)[$position] }
                    $value = $row[$position]
                }
                $selected.Add($value)

                $schemaType = if ($field -and $null -ne $RowSchema -and $null -ne $RowSchema['fields'][$field]) {
                    $RowSchema['fields'][$field]['type']
                }
                $category = Get-R3CliCellCategory $value $schemaType
                if ($null -ne $category) { [void] @($categorySets)[$index].Add($category) }
                $cell = if ($column.Contains('presentation')) { & $column['presentation'] $value }
                        elseif ($value -is [Collections.IDictionary] -and (Test-R3CliInlineItem $value)) { $value }
                if ($column.Contains('presentation') -or $null -ne $cell) {
                    if (-not (Test-R3CliInlineItem $cell)) { throw 'Cell presentation must return one inline component or a string.' }
                    $overrides.Add(@{ Row = $rowIndex; Column = $index; Value = ConvertTo-R3CliAuthoringItem $cell })
                }
                if ($null -eq $RowSchema -or $projectSchema) {
                    $wireValue = if ($null -eq $cell) {
                        try {
                            if ($projectSchema -and $schemaType -in ('bytesize', 'duration', 'timestamp', 'calendar-date',
                                'time-of-day', 'semver', 'percentage', 'transfer-rate', 'binary') -and $null -ne $value -and
                                $null -eq (Get-R3CliSemanticWireValue $value)) {
                                ConvertTo-R3CliPortableValue (New-R3CliSemanticValue $schemaType $value)
                            } else { ConvertTo-R3CliPortableValue $value }
                        } catch { ConvertTo-R3CliDisplayText $value }
                    }
                    $presented.Add($wireValue)
                }
            } catch {
                throw "Cannot construct row $($rowIndex + 1), column $($index + 1) ('$($column['header'])'): $_"
            }
        }
        if ($null -eq $row) { $row = $selected.ToArray() }
        $sourceRows.Add($row)
        if ($null -ne $RowSchema -and -not $projectSchema) { $wireRows.Add($schemaRow) }
        else { $wireRows.Add($presented.ToArray()) }
    }

    $component = [ordered]@{ kind = 'table'; columns = @($wireColumns); rows = $wireRows.ToArray() }
    if ($null -ne $RowSchema -and -not $projectSchema) { $component.rowSchema = $RowSchema }
    if ($projectSchema) {
        for ($index = 0; $index -lt $Columns.Count; $index++) {
            $column = @($selectors)[$index]
            $wireColumns[$index] = [ordered]@{
                header = $column['header']; alignment = $column['alignment']; index = $index
            }
        }
        $component.columns = @($wireColumns)
    }
    $table = [ordered]@{ mode = 'construct'; component = $component }
    $table.PSObject.TypeNames.Insert(0, 'R3Cli.Presentation.Table')
    $table.PSObject.Properties.Add([psnoteproperty]::new('R3CliRows', $sourceRows.ToArray()))
    $table.PSObject.Properties.Add([psnoteproperty]::new('R3CliRowSchema', $RowSchema))
    $table.PSObject.Properties.Add([psnoteproperty]::new('R3CliSnapshot', $null))
    $table.PSObject.Properties.Add([psnoteproperty]::new('R3CliOverrides', $overrides.ToArray()))
    $categories = foreach ($set in $categorySets) {
        if ($set.Count -gt 1) { 'mixed' } elseif ($set.Count -eq 1) { $set | Select-Object -First 1 } else { 'other' }
    }
    $table.PSObject.Properties.Add([psnoteproperty]::new('R3CliCategories', @($categories)))
    if ($projectSchema) {
        $schemaInput = [ordered]@{ mode = 'construct'; component = [ordered]@{
            kind = 'table'; columns = @(); rows = $schemaRows.ToArray(); rowSchema = $RowSchema
        } }
        $table.PSObject.Properties.Add([psnoteproperty]::new('R3CliSchemaInput', $schemaInput))
    }
    $table
}

function New-R3CliTreeNode {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][Alias('Presentation')][object] $Line,
        [Parameter(Position = 1)][object[]] $Children = @(),
        [Collections.IDictionary] $Data = @{},
        [ValidateRange(0, 2147483647)][int] $MaxChildren,
        [AllowNull()][object] $Source
    )
    if ($PSBoundParameters.ContainsKey('MaxChildren') -and $Children.Count -gt $MaxChildren) {
        throw 'A tree node exceeds its child limit.'
    }
    if ($Line -isnot [Collections.IDictionary] -or $Line['kind'] -cne 'line') {
        $Line = New-R3CliLine $Line
    }
    $node = [ordered]@{ line = $Line; children = @($Children) }
    $node.PSObject.TypeNames.Insert(0, 'R3Cli.Presentation.TreeNode')
    $node.PSObject.Properties.Add([psnoteproperty]::new('Data', (Copy-R3CliFields $Data)))
    $node.PSObject.Properties.Add([psnoteproperty]::new('Presentation', $Line))
    $node.PSObject.Properties.Add([psnoteproperty]::new('Source', $Source))
    $node
}

function Copy-R3CliTreeSnapshot {
    param([object] $Node, [Collections.Generic.HashSet[object]] $Seen)

    if ($Node -isnot [Collections.IDictionary] -or -not $Node.Contains('line') -or -not $Node.Contains('children')) {
        throw 'Expected an R3CLI tree node.'
    }
    if (-not $Seen.Add($Node)) { throw 'A tree node cannot occupy two positions or form a cycle.' }
    $fields = if ($Node.PSObject.TypeNames -contains 'R3Cli.Presentation.TreeNode') { Copy-R3CliFields $Node.Data }
              else { Copy-R3CliFields @{} }
    $children = @(foreach ($child in $Node['children']) { Copy-R3CliTreeSnapshot $child $Seen })
    @{
        Presentation = [ordered]@{ line = $Node['line']; children = @($children | ForEach-Object { $_.Presentation }) }
        Data = [ordered]@{ data = $fields; children = @($children | ForEach-Object { $_.Data }) }
    }
}

function ConvertTo-R3CliTreeNode {
    param([AllowNull()][object] $Value, [scriptblock] $Data, [scriptblock] $Children,
        [scriptblock] $Presentation, [Collections.Generic.HashSet[object]] $Seen,
        [Collections.Generic.HashSet[object]] $ScalarAncestors)

    $scalar = $null -eq $Value -or $Value -is [string] -or $Value -is [ValueType]
    if ($scalar) {
        if (-not $ScalarAncestors.Add($Value)) { throw 'A tree cannot contain a recurring scalar ancestor.' }
    } elseif (-not $Seen.Add($Value)) { throw 'A source node cannot occupy two positions or form a cycle.' }
    try {
        $fields = & $Data $Value
        if ($fields -isnot [Collections.IDictionary]) { throw 'A tree data selector must return a dictionary.' }
        $line = & $Presentation $Value
        $nodes = @(foreach ($child in (& $Children $Value)) {
            ConvertTo-R3CliTreeNode $child $Data $Children $Presentation $Seen $ScalarAncestors
        })
        New-R3CliTreeNode $line -Children $nodes -Data $fields -Source $Value
    } finally {
        if ($scalar) { [void] $ScalarAncestors.Remove($Value) }
    }
}

function New-R3CliTree {
    [CmdletBinding(DefaultParameterSetName = 'Node')]
    param(
        [Parameter(Mandatory, Position = 0, ParameterSetName = 'Node')][Collections.IDictionary] $Root,
        [Parameter(Mandatory, ParameterSetName = 'Source')][AllowNull()][object] $Source,
        [Parameter(Mandatory, ParameterSetName = 'Source')][scriptblock] $Data,
        [Parameter(Mandatory, ParameterSetName = 'Source')][scriptblock] $Children,
        [Parameter(Mandatory, ParameterSetName = 'Source')][scriptblock] $Presentation
    )
    $identity = [Collections.Generic.ReferenceEqualityComparer]::Instance
    if ($PSCmdlet.ParameterSetName -eq 'Source') {
        $Root = ConvertTo-R3CliTreeNode $Source $Data $Children $Presentation (
            [Collections.Generic.HashSet[object]]::new($identity)) ([Collections.Generic.HashSet[object]]::new())
    }
    $capture = Copy-R3CliTreeSnapshot $Root ([Collections.Generic.HashSet[object]]::new($identity))
    $tree = New-R3CliComponent tree @{ root = $capture.Presentation }
    $tree.PSObject.TypeNames.Insert(0, 'R3Cli.Presentation.Tree')
    $tree.PSObject.Properties.Add([psnoteproperty]::new('R3CliTreeData', $capture.Data))
    $tree
}
