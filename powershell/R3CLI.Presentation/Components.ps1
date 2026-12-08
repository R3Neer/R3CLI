function New-R3CliComponent {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Kind,
        [Parameter(Position = 1)][System.Collections.IDictionary] $Fields = @{}
    )
    $component = [ordered]@{ kind = $Kind }
    foreach ($key in $Fields.Keys) {
        if ($key -ieq 'kind') { throw 'Fields cannot replace the kind of a component.' }
        $component[$key] = $Fields[$key]
    }
    $component
}

function ConvertTo-R3CliDisplayText {
    param([AllowNull()][object] $Value)
    if ($null -eq $Value) { return 'null' }
    $Value.ToString()
}

function ConvertTo-R3CliAuthoringItem {
    param([AllowNull()][object] $Value)
    if ($Value -is [System.Collections.IDictionary] -and ($Value.Contains('kind') -or $Value.Contains('mode'))) {
        return $Value
    }
    if ($Value -is [string]) { return (New-R3CliText $Value) }
    throw 'Expected an R3CLI component or a string.'
}

function Resolve-R3CliDescriptionValue {
    param([AllowNull()][object] $Value, [object] $Launch)

    if ($Value -is [System.Collections.IDictionary]) {
        if ($Value['mode'] -ceq 'construct') {
            $json = Invoke-R3CliOneShot '--normalize-component' (ConvertTo-R3CliWireJson $Value) $Launch
            $document = [System.Text.Json.JsonDocument]::Parse($json)
            try {
                return (Read-R3CliJsonRecord ($document.RootElement.GetProperty('component')) $false)
            } finally {
                $document.Dispose()
            }
        }
        if ($Value['mode'] -ceq 'description') { return $Value['document']['component'] }

        $resolved = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
        foreach ($key in $Value.Keys) { $resolved.Add($key, (Resolve-R3CliDescriptionValue $Value[$key] $Launch)) }
        return $resolved
    }
    if ($Value -is [Collections.IEnumerable] -and $Value -isnot [string]) {
        $resolved = [Collections.Generic.List[object]]::new()
        foreach ($item in $Value) { $resolved.Add((Resolve-R3CliDescriptionValue $item $Launch)) }
        return ,$resolved.ToArray()
    }
    $Value
}

function ConvertTo-R3CliInput {
    param([object] $Value, [object] $Launch)
    $component = ConvertTo-R3CliAuthoringItem $Value
    if ($component['mode'] -ceq 'construct' -or $component['mode'] -ceq 'description') { return $component }

    [ordered]@{
        mode = 'description'
        document = [ordered]@{ version = 1; component = Resolve-R3CliDescriptionValue $component $Launch }
    }
}

function New-R3CliText {
    [CmdletBinding()]
    param([Parameter(Position = 0)][AllowNull()][object] $Value, [string] $Alignment)
    $fields = @{ text = ConvertTo-R3CliDisplayText $Value }
    if ($Alignment) { $fields.alignment = $Alignment.ToLowerInvariant() }
    New-R3CliComponent text $fields
}

function New-R3CliSubtext {
    [CmdletBinding()]
    param([Parameter(Position = 0)][AllowNull()][object] $Value, [string] $Alignment)
    $fields = @{ text = ConvertTo-R3CliDisplayText $Value }
    if ($Alignment) { $fields.alignment = $Alignment.ToLowerInvariant() }
    New-R3CliComponent subtext $fields
}

function New-R3CliColoredText {
    [CmdletBinding(DefaultParameterSetName = 'Inherit')]
    param(
        [Parameter(Position = 0)][AllowNull()][object] $Value,
        [Parameter(ParameterSetName = 'Literal', Mandatory)][Alias('Color')][string] $Colour,
        [Parameter(ParameterSetName = 'Token', Mandatory)][string] $Token,
        [string] $Alignment
    )
    $choice = switch ($PSCmdlet.ParameterSetName) {
        Literal { @{ mode = 'literal'; value = $Colour } }
        Token { @{ mode = 'token'; name = $Token } }
        Inherit { @{ mode = 'inherit' } }
    }
    $fields = @{ text = ConvertTo-R3CliDisplayText $Value; colour = $choice }
    if ($Alignment) { $fields.alignment = $Alignment.ToLowerInvariant() }
    New-R3CliComponent 'colored-text' $fields
}

function New-R3CliWarning {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][object] $Body)
    New-R3CliComponent warning @{ body = ConvertTo-R3CliAuthoringItem $Body }
}
function New-R3CliInfo {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][object] $Body)
    New-R3CliComponent info @{ body = ConvertTo-R3CliAuthoringItem $Body }
}
function New-R3CliSuccess {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][object] $Body)
    New-R3CliComponent success @{ body = ConvertTo-R3CliAuthoringItem $Body }
}
function New-R3CliFailure {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][object] $Body)
    New-R3CliComponent failure @{ body = ConvertTo-R3CliAuthoringItem $Body }
}
function New-R3CliActivity {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][object] $Body)
    New-R3CliComponent activity @{ body = ConvertTo-R3CliAuthoringItem $Body }
}

function New-R3CliLine {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments)][object[]] $Items = @(), [string] $Alignment)
    $fields = @{ items = @($Items | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
    if ($Alignment) { $fields.alignment = $Alignment.ToLowerInvariant() }
    New-R3CliComponent line $fields
}

function New-R3CliView {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments)][object[]] $Children = @())
    New-R3CliComponent view @{ children = @($Children | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
}

function New-R3CliTitle {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Text)
    New-R3CliComponent title @{ text = $Text }
}

function New-R3CliCommand {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Text)
    New-R3CliComponent command @{ text = $Text }
}

function New-R3CliBlankLine {
    [CmdletBinding()]
    param()
    New-R3CliComponent 'blank-line'
}

function New-R3CliSeparator {
    [CmdletBinding()]
    param([Parameter(Position = 0)][string] $Symbol)
    $fields = @{}
    if ($PSBoundParameters.ContainsKey('Symbol')) { $fields.symbol = $Symbol }
    New-R3CliComponent separator $fields
}

function New-R3CliTabLeader {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][int] $Width, [Parameter(Position = 1)][string] $Symbol)
    $fields = @{ width = $Width }
    if ($PSBoundParameters.ContainsKey('Symbol')) { $fields.symbol = $Symbol }
    New-R3CliComponent 'tab-leader' $fields
}

function New-R3CliField {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Label,
        [Parameter(Position = 1)][AllowNull()][object] $Value,
        [System.Collections.IDictionary] $Separator
    )
    $fields = @{ label = $Label; text = ConvertTo-R3CliDisplayText $Value }
    if ($null -ne $Separator) { $fields.separator = $Separator }
    New-R3CliComponent field $fields
}

function New-R3CliSection {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Title,
        [Parameter(Position = 1, ValueFromRemainingArguments)][object[]] $Children = @(),
        [int] $Count
    )
    $fields = @{ title = $Title; children = @($Children | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
    if ($PSBoundParameters.ContainsKey('Count')) { $fields.count = $Count }
    New-R3CliComponent section $fields
}

function New-R3CliBanner {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Title, [string] $Symbol)
    $fields = @{ title = $Title }
    if ($PSBoundParameters.ContainsKey('Symbol')) { $fields.symbol = $Symbol }
    New-R3CliComponent banner $fields
}

function New-R3CliLiteralBlock {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Content)
    New-R3CliComponent 'literal-block' @{ content = $Content }
}

function New-R3CliDiagnostic {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Level,
        [Parameter(Mandatory, Position = 1)][string] $Code,
        [Parameter(Mandatory, Position = 2)][string] $Message,
        [string] $Details,
        [object] $Recovery
    )
    $fields = @{ level = $Level.ToLowerInvariant(); code = $Code; message = $Message }
    if ($PSBoundParameters.ContainsKey('Details')) { $fields.details = $Details }
    if ($null -ne $Recovery) { $fields.recovery = ConvertTo-R3CliAuthoringItem $Recovery }
    New-R3CliComponent diagnostic $fields
}

function New-R3CliColumn {
    [CmdletBinding(DefaultParameterSetName = 'Field')]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Header,
        [Parameter(Mandatory, ParameterSetName = 'Field')][string] $Field,
        [Parameter(Mandatory, ParameterSetName = 'Index')][int] $Index,
        [string] $Alignment
    )
    $column = [ordered]@{ header = $Header }
    if ($PSCmdlet.ParameterSetName -eq 'Field') { $column.field = $Field } else { $column.index = $Index }
    if ($Alignment) { $column.alignment = $Alignment.ToLowerInvariant() }
    $column
}

function New-R3CliSemanticValue {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)]
        [ValidateSet('bytesize', 'duration', 'timestamp', 'calendar-date', 'time-of-day', 'semver', 'percentage', 'transfer-rate', 'binary')]
        [string] $Type,
        [Parameter(Mandatory, Position = 1)][AllowEmptyString()][object] $Value
    )
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $wire = switch ($Type.ToLowerInvariant()) {
        { $_ -in 'bytesize', 'duration' } { $Value }
        'timestamp' { if ($Value -is [DateTimeOffset]) { $Value.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", $invariant) } else { [string] $Value } }
        'calendar-date' { if ($Value -is [DateOnly]) { $Value.ToString('yyyy-MM-dd', $invariant) } else { [string] $Value } }
        'time-of-day' { if ($Value -is [TimeOnly]) { $Value.ToString('HH:mm:ss.FFFFFFF', $invariant) } else { [string] $Value } }
        'binary' { if ($Value -is [byte[]]) { [Convert]::ToBase64String($Value) } else { [string] $Value } }
        default {
            if ($Value -is [IFormattable]) { $Value.ToString($null, $invariant) }
            else { [string] $Value }
        }
    }
    [ordered]@{ '$type' = $Type.ToLowerInvariant(); value = $wire }
}

function New-R3CliTable {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][AllowEmptyCollection()][object[]] $Columns,
        [Parameter(Mandatory, Position = 1)][AllowEmptyCollection()][object[]] $Rows,
        [System.Collections.IDictionary] $RowSchema
    )
    $orderedColumns = for ($index = 0; $index -lt $Columns.Count; $index++) {
        $column = $Columns[$index]
        if ($column -is [string]) { New-R3CliColumn $column -Index $index } else { $column }
    }
    $component = [ordered]@{ kind = 'table'; columns = @($orderedColumns); rows = @($Rows) }
    if ($null -ne $RowSchema) { $component.rowSchema = $RowSchema }
    [ordered]@{ mode = 'construct'; component = $component }
}

function New-R3CliTreeNode {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][object] $Line,
        [Parameter(Position = 1)][object[]] $Children = @()
    )
    if ($Line -isnot [System.Collections.IDictionary] -or $Line['kind'] -cne 'line') {
        $Line = New-R3CliLine $Line
    }
    [ordered]@{ line = $Line; children = @($Children) }
}

function New-R3CliTree {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][System.Collections.IDictionary] $Root)
    New-R3CliComponent tree @{ root = $Root }
}

function New-R3CliSpinner {
    [CmdletBinding(DefaultParameterSetName = 'Timed')]
    param(
        [Parameter(ParameterSetName = 'Timed')][int] $IntervalMs = 100,
        [Parameter(Mandatory, ParameterSetName = 'Selected')][int] $Index,
        [AllowEmptyCollection()][string[]] $Frames
    )
    $source = if ($PSCmdlet.ParameterSetName -eq 'Selected') { @{ kind = 'selected'; index = $Index } }
              else { @{ kind = 'timed'; intervalMs = $IntervalMs } }
    $fields = @{ source = $source }
    if ($PSBoundParameters.ContainsKey('Frames')) { $fields.frames = @($Frames) }
    New-R3CliComponent spinner $fields
}

function New-R3CliProgressBar {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][long] $Completed, [Parameter(Mandatory, Position = 1)][long] $Total)
    New-R3CliComponent 'progress-bar' @{ completed = $Completed; total = $Total }
}

function New-R3CliActivityDisplay {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Title,
        [string] $State = 'running',
        [string] $Detail,
        [System.Collections.IDictionary] $Spinner,
        [System.Collections.IDictionary] $Diagnostic
    )
    $fields = New-R3CliTaskFields $PSBoundParameters $Title $State
    New-R3CliComponent 'activity-display' $fields
}

function New-R3CliProgressDisplay {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Title,
        [Parameter(Mandatory, Position = 1)][long] $Completed,
        [Parameter(Mandatory, Position = 2)][long] $Total,
        [string] $Unit,
        [string] $State = 'running',
        [string] $Detail,
        [System.Collections.IDictionary] $Spinner,
        [System.Collections.IDictionary] $Diagnostic
    )
    $fields = New-R3CliTaskFields $PSBoundParameters $Title $State
    $fields.progress = @{ completed = $Completed; total = $Total }
    if ($PSBoundParameters.ContainsKey('Unit')) { $fields.progress.unit = $Unit }
    New-R3CliComponent 'progress-display' $fields
}

function New-R3CliTaskFields {
    param([System.Collections.IDictionary] $Bound, [string] $Title, [string] $State)
    $fields = @{ title = $Title; state = $State.ToLowerInvariant() }
    foreach ($name in 'Detail', 'Spinner', 'Diagnostic') {
        if ($Bound.ContainsKey($name)) { $fields[$name.ToLowerInvariant()] = $Bound[$name] }
    }
    $fields
}

function New-R3CliStagesDisplay {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Title,
        [Parameter(Position = 1, ValueFromRemainingArguments)][object[]] $Stages = @()
    )
    New-R3CliComponent 'stages-display' @{
        title = $Title
        stages = @($Stages | ForEach-Object { New-R3CliView $_ })
    }
}

function New-R3CliOptionName {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][string] $Name)
    New-R3CliComponent 'option-name' @{ name = $Name }
}

function New-R3CliArgumentName {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][string] $Name)
    New-R3CliComponent 'argument-name' @{ name = $Name }
}

function New-R3CliSyntaxSequence {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0, ValueFromRemainingArguments)][object[]] $Items)
    New-R3CliComponent 'syntax-sequence' @{ items = @($Items | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
}

function New-R3CliOptional {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][object] $Item)
    New-R3CliComponent optional @{ item = ConvertTo-R3CliAuthoringItem $Item }
}

function New-R3CliRepeated {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][object] $Item)
    New-R3CliComponent repeated @{ item = ConvertTo-R3CliAuthoringItem $Item }
}

function New-R3CliAlternatives {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0, ValueFromRemainingArguments)][object[]] $Items)
    New-R3CliComponent alternatives @{ items = @($Items | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
}

function New-R3CliHelpSection {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Id,
        [Parameter(Mandatory, Position = 1)][string] $Title,
        [Parameter(Position = 2, ValueFromRemainingArguments)][object[]] $Children = @(),
        [int] $Count
    )
    $fields = @{ id = $Id; title = $Title; children = @($Children | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
    if ($PSBoundParameters.ContainsKey('Count')) { $fields.count = $Count }
    New-R3CliComponent 'help-section' $fields
}

function New-R3CliHelp {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments)][object[]] $Sections = @(), [string] $Description)
    $fields = @{ sections = @($Sections) }
    if ($PSBoundParameters.ContainsKey('Description')) { $fields.description = $Description }
    New-R3CliComponent help $fields
}
