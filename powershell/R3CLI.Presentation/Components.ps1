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

function Test-R3CliInlineItem {
    param([AllowNull()][object] $Value)

    $Value -is [string] -or ($Value -is [Collections.IDictionary] -and
        $Value['kind'] -cin @('text', 'subtext', 'colored-text', 'command', 'tab-leader', 'spinner', 'inline',
            'option-name', 'argument-name', 'syntax-sequence', 'optional', 'repeated', 'alternatives'))
}

function Read-R3CliComponentSnapshot {
    param([Collections.IDictionary] $InputValue, [object] $Launch)

    $json = Invoke-R3CliOneShot '--normalize-component' (ConvertTo-R3CliWireJson $InputValue) $Launch
    $document = [System.Text.Json.JsonDocument]::Parse($json)
    try {
        Read-R3CliJsonRecord ($document.RootElement.GetProperty('component')) $false
    } finally {
        $document.Dispose()
    }
}

function Resolve-R3CliDescriptionValue {
    param([AllowNull()][object] $Value, [object] $Launch,
        [Collections.Generic.List[object]] $Hints, [Collections.Generic.List[object]] $SemanticFields, [object[]] $Path,
        [hashtable] $Placement)

    if ($Value -is [Collections.IDictionary]) {
        if ($null -ne $Value.PSObject.Properties['R3CliBinding']) {
            $binding = $Value.R3CliBinding
            $inputValue = ConvertTo-R3CliBindingInput $binding $Launch
            foreach ($hint in $inputValue['tableColumnCategories']) {
                $Hints.Add(@{ path = $Path + @($hint.path); columns = $hint.columns })
            }
            if ($null -ne $Placement) {
                $key = [Guid]::NewGuid().ToString('N')
                $Placement.Bindings.Add(@{ key = $key; path = @($Placement.InputIndex) + $Path; kind = $binding.Kind })
                $Placement.PendingBindings.Add($key, $binding)
            }
            return $inputValue['document']['component']
        }
        if ($null -ne $Placement -and $null -ne $Value.PSObject.Properties['Handle'] -and $Value['kind'] -ceq 'view') {
            Add-R3CliMount $Placement $Value.Handle $Path
            if ($Value.Handle.SessionId -and $Value.Handle.PSObject.TypeNames -notcontains 'R3Cli.Presentation.TaskHandle') {
                return @{ kind = 'view'; children = @() }
            }
        }
        if ($Value.PSObject.TypeNames -contains 'R3Cli.Presentation.Table') {
            if ($null -eq $Value.R3CliSnapshot) {
                if ($null -ne $Value.PSObject.Properties['R3CliSchemaInput']) {
                    $null = Read-R3CliComponentSnapshot $Value.R3CliSchemaInput $Launch
                }
                $Value.R3CliSnapshot = Read-R3CliComponentSnapshot $Value $Launch
            }
            if ($Value.R3CliCategories.Count) {
                $Hints.Add(@{ path = $Path; columns = $Value.R3CliCategories })
            }

            $snapshot = $Value.R3CliSnapshot
            if ($Value.R3CliOverrides.Count -eq 0) { return $snapshot }

            # Cache the normalized base. Resolve authored cells at their wire positions for each placement or export.
            $table = [ordered]@{} + $snapshot
            $rows = $snapshot['rows'].Clone()
            $table['rows'] = $rows
            foreach ($cell in $Value.R3CliOverrides) {
                if ([object]::ReferenceEquals($rows[$cell.Row], $snapshot['rows'][$cell.Row])) {
                    $rows[$cell.Row] = $rows[$cell.Row].Clone()
                }
                $cellPath = @($Path) + @('rows', $cell.Row, $cell.Column)
                $rows[$cell.Row][$cell.Column] = Resolve-R3CliDescriptionValue $cell.Value $Launch $Hints $SemanticFields $cellPath $Placement
            }
            return $table
        }
        if ($Value['mode'] -ceq 'construct') { return (Read-R3CliComponentSnapshot $Value $Launch) }
        if ($Value['mode'] -ceq 'description') {
            foreach ($hint in $Value['tableColumnCategories']) {
                $Hints.Add(@{ path = @($Path) + @($hint.path); columns = $hint.columns })
            }
            return $Value['document']['component']
        }

        $resolved = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
        foreach ($key in $Value.Keys) {
            $resolved.Add($key, (Resolve-R3CliDescriptionValue $Value[$key] $Launch $Hints $SemanticFields (@($Path) + @($key)) $Placement))
        }
        if ($null -ne $Value.PSObject.Properties['R3CliSemanticValue']) {
            if ($null -eq $Value.R3CliDisplayText) { $SemanticFields.Add(@{ Authored = $Value; Resolved = $resolved }) }
            else { $resolved['text'] = $Value.R3CliDisplayText }
        }
        return $resolved
    }
    if ($Value -is [Collections.IEnumerable] -and $Value -isnot [string]) {
        $resolved = [Collections.Generic.List[object]]::new()
        $index = 0
        foreach ($item in $Value) {
            $resolved.Add((Resolve-R3CliDescriptionValue $item $Launch $Hints $SemanticFields (@($Path) + @($index)) $Placement))
            $index++
        }
        return ,$resolved.ToArray()
    }
    $Value
}

function Set-R3CliSemanticFieldText {
    param([Collections.Generic.List[object]] $Fields, [object] $Launch)

    # The bridge uses the same canonical formatting for semantic values in table cells.
    $rows = @(foreach ($field in $Fields) { ,@($field.Authored.R3CliSemanticValue) })
    $inputValue = [ordered]@{ mode = 'construct'; component = [ordered]@{
        kind = 'table'; columns = @(@{ header = 'Value'; index = 0 }); rows = $rows
    } }
    $table = Read-R3CliComponentSnapshot $inputValue $Launch
    for ($index = 0; $index -lt $Fields.Count; $index++) {
        $text = $table['rows'][$index][0]['text']
        $Fields[$index].Authored.R3CliDisplayText = $text
        $Fields[$index].Resolved['text'] = $text
    }
}

function ConvertTo-R3CliInput {
    param([object] $Value, [object] $Launch, [hashtable] $Placement)
    $component = ConvertTo-R3CliAuthoringItem $Value
    if ($component.PSObject.TypeNames -notcontains 'R3Cli.Presentation.Table' -and
        $component['mode'] -cin @('construct', 'description')) { return $component }

    $hints = [Collections.Generic.List[object]]::new()
    $semanticFields = [Collections.Generic.List[object]]::new()
    $description = Resolve-R3CliDescriptionValue $component $Launch $hints $semanticFields @() $Placement
    if ($semanticFields.Count) { Set-R3CliSemanticFieldText $semanticFields $Launch }
    $inputValue = [ordered]@{
        mode = 'description'
        document = [ordered]@{ version = 1; component = $description }
    }
    if ($hints.Count) { $inputValue.tableColumnCategories = $hints.ToArray() }
    $inputValue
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

function New-R3CliColoredWarning {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Body)
    New-R3CliWarning (New-R3CliColoredText $Body)
}

function New-R3CliColoredInfo {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Body)
    New-R3CliInfo (New-R3CliColoredText $Body)
}

function New-R3CliColoredSuccess {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Body)
    New-R3CliSuccess (New-R3CliColoredText $Body)
}

function New-R3CliColoredFailure {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Body)
    New-R3CliFailure (New-R3CliColoredText $Body)
}

function New-R3CliColoredActivity {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][AllowEmptyString()][string] $Body)
    New-R3CliActivity (New-R3CliColoredText $Body)
}

function New-R3CliInline {
    [CmdletBinding()]
    param(
        [Parameter(Position = 0, ValueFromRemainingArguments)]
        [ValidateNotNull()][AllowEmptyCollection()][object[]] $Items = @()
    )

    $children = @(foreach ($item in $Items) {
        if (-not (Test-R3CliInlineItem $item)) { throw 'Expected an inline component or a string.' }
        ConvertTo-R3CliAuthoringItem $item
    })
    New-R3CliComponent inline @{ items = $children }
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
    $view = New-R3CliComponent view @{ children = @($Children | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
    $view | Add-Member -NotePropertyName Handle -NotePropertyValue (New-R3CliReservedHandle)
    $view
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
    $semantic = Get-R3CliSemanticWireValue $Value
    $fields = @{ label = $Label; text = if ($null -eq $semantic) { ConvertTo-R3CliDisplayText $Value } else { '' } }
    if ($null -ne $Separator) { $fields.separator = $Separator }
    $field = New-R3CliComponent field $fields
    if ($null -ne $semantic) {
        $field.PSObject.Properties.Add([psnoteproperty]::new('R3CliSemanticValue', $semantic))
        $field.PSObject.Properties.Add([psnoteproperty]::new('R3CliDisplayText', $null))
    }
    $field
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
    $semantic = [ordered]@{ '$type' = $Type.ToLowerInvariant(); value = $wire }
    $semantic.PSObject.TypeNames.Insert(0, 'R3Cli.Presentation.SemanticValue')
    $semantic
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
    [CmdletBinding(DefaultParameterSetName = 'Counts')]
    param(
        [Parameter(Mandatory, Position = 0)][string] $Title,
        [Parameter(Mandatory, Position = 1, ParameterSetName = 'Counts')][long] $Completed,
        [Parameter(Mandatory, Position = 2, ParameterSetName = 'Counts')][long] $Total,
        [Parameter(ParameterSetName = 'Counts')][string] $Unit,
        [Parameter(Mandatory, ParameterSetName = 'Progress')][Collections.IDictionary] $Progress,
        [string] $State = 'running',
        [string] $Detail,
        [System.Collections.IDictionary] $Spinner,
        [System.Collections.IDictionary] $Diagnostic
    )
    $fields = New-R3CliTaskFields $PSBoundParameters $Title $State
    if ($PSCmdlet.ParameterSetName -ceq 'Counts') {
        $options = @{}
        if ($PSBoundParameters.ContainsKey('Unit')) { $options.Unit = $Unit }
        $Progress = New-R3CliTaskProgress $Completed $Total @options
    } else {
        Assert-R3CliKnownTaskProgress $Progress
    }
    $fields.progress = [ordered]@{} + $Progress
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
        stages = @(foreach ($stage in $Stages) {
            $view = New-R3CliView $stage
            $view.Handle = New-R3CliReservedHandle task
            $view
        })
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

$script:R3CliHelpSections = [ordered]@{
    usage = 'Usage'; subcommands = 'Subcommands'; parameters = 'Parameters'; options = 'Options'
    examples = 'Examples'; io = 'Input/output'; notes = 'Notes'
}

function New-R3CliHelpSection {
    [CmdletBinding(DefaultParameterSetName = 'Custom')]
    param(
        [Parameter(Mandatory, Position = 0, ParameterSetName = 'Custom')][string] $Id,
        [Parameter(Mandatory, Position = 1, ParameterSetName = 'Custom')][string] $Title,
        [Parameter(Mandatory, ParameterSetName = 'Standard')]
        [ValidateSet('usage', 'subcommands', 'parameters', 'options', 'examples', 'io', 'notes')][string] $Standard,
        [Parameter(Position = 2, ValueFromRemainingArguments)][object[]] $Children = @(),
        [int] $Count
    )
    if ($PSCmdlet.ParameterSetName -eq 'Standard') {
        $Id = $Standard.ToLowerInvariant()
        $Title = $script:R3CliHelpSections[$Id]
    }
    $fields = @{ id = $Id; title = $Title; children = @($Children | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ }) }
    if ($PSBoundParameters.ContainsKey('Count')) { $fields.count = $Count }
    New-R3CliComponent 'help-section' $fields
}

function New-R3CliHelp {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments)][object[]] $Sections = @(), [string] $Description)
    $fields = @{ sections = @($Sections) }
    if ($PSBoundParameters.ContainsKey('Description')) { $fields.description = $Description }
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($section in $Sections) {
        if ($section -isnot [Collections.IDictionary] -or $section['kind'] -cne 'help-section' -or
            -not $names.Add($section['id'])) { throw 'Expected help sections with unique identifiers.' }
    }
    New-R3CliComponent help $fields
}

function Select-R3CliHelpSection {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][Collections.IDictionary] $Help,
        [Parameter(Position = 1, ValueFromRemainingArguments)][string[]] $Id = @()
    )
    process {
        if ($Help['kind'] -cne 'help') { throw 'Expected an R3CLI help page.' }
        $original = $Help.PSObject.Properties['R3CliOriginalHelp']
        if ($null -ne $original) { $Help = $original.Value }
        if (-not $Id.Count) { return $Help }
        $available = @($Help['sections'] | ForEach-Object { $_['id'] })
        foreach ($name in $Id) {
            if ($name -cnotin $available) { throw "Unknown help section '$name'. Available: $($available -join ', ')." }
        }
        $page = New-R3CliHelp -Sections @($Help['sections'] | Where-Object { $_['id'] -cin $Id })
        $page.PSObject.Properties.Add([psnoteproperty]::new('R3CliOriginalHelp', $Help))
        $page
    }
}

function Edit-R3CliHelp {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline)][Collections.IDictionary] $Help,
        [Parameter(Mandatory, Position = 1)][scriptblock] $Configure
    )
    process {
        if ($Help['kind'] -cne 'help') { throw 'Expected an R3CLI help page.' }
        $selection = @()
        $original = $Help.PSObject.Properties['R3CliOriginalHelp']
        if ($null -ne $original) {
            $selection = @($Help['sections'] | ForEach-Object { $_['id'] })
            $Help = $original.Value
        }
        $builder = [pscustomobject]@{
            PSTypeName = 'R3Cli.Presentation.HelpBuilder'
            Sections = [Collections.Generic.List[object]]::new()
            Tails = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
            Frozen = $false
        }
        foreach ($section in $Help['sections']) { $builder.Sections.Add((Copy-R3CliFields $section)) }
        try { $null = & $Configure $builder } finally { $builder.Frozen = $true }
        $page = if ($Help.Contains('description')) {
            New-R3CliHelp -Sections $builder.Sections.ToArray() -Description $Help['description']
        } else { New-R3CliHelp -Sections $builder.Sections.ToArray() }
        Select-R3CliHelpSection $page -Id $selection
    }
}

function Get-R3CliHelpSectionIndex {
    param([object] $Builder, [string] $Id)

    if ($Builder.PSObject.TypeNames -notcontains 'R3Cli.Presentation.HelpBuilder' -or $Builder.Frozen) {
        throw 'Expected an active R3CLI help builder.'
    }
    for ($index = 0; $index -lt $Builder.Sections.Count; $index++) {
        if ($Builder.Sections[$index]['id'] -ceq $Id) { return $index }
    }
    return -1
}

function Add-R3CliHelpContent {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][object] $Builder,
        [Parameter(Mandatory, Position = 1)][string] $Id,
        [Parameter(Position = 2, ValueFromRemainingArguments)][object[]] $Content = @()
    )
    $index = Get-R3CliHelpSectionIndex $Builder $Id
    $standard = @($script:R3CliHelpSections.Keys)
    if ($index -lt 0 -and $Id -cnotin $standard) { throw "Unknown help section '$Id'." }
    if (-not $Content.Count) { return }
    if ($index -ge 0) {
        $section = $Builder.Sections[$index]
        $section['children'] = @($section['children']) + @($Content | ForEach-Object { ConvertTo-R3CliAuthoringItem $_ })
        return
    }
    $rank = [Array]::IndexOf($standard, $Id)
    $index = 0
    while ($index -lt $Builder.Sections.Count -and [Array]::IndexOf($standard, $Builder.Sections[$index]['id']) -le $rank) {
        $index++
    }
    $Builder.Sections.Insert($index, (New-R3CliHelpSection -Standard $Id -Children $Content))
}

function Add-R3CliHelpSection {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][object] $Builder,
        [Parameter(Mandatory, Position = 1)][Collections.IDictionary] $Section,
        [string] $After
    )
    if ($Section['kind'] -cne 'help-section') { throw 'Expected an R3CLI help section.' }
    if ((Get-R3CliHelpSectionIndex $Builder $Section['id']) -ge 0) { throw "Duplicate help section '$($Section['id'])'." }
    if (-not $After) {
        $Builder.Sections.Add((Copy-R3CliFields $Section))
        return
    }
    $anchor = $After
    while ($Builder.Tails.ContainsKey($anchor)) { $anchor = $Builder.Tails[$anchor] }
    $index = Get-R3CliHelpSectionIndex $Builder $anchor
    if ($index -lt 0) { throw "Unknown help section '$After'." }
    $Builder.Sections.Insert($index + 1, (Copy-R3CliFields $Section))
    $Builder.Tails[$After] = $Section['id']
}
