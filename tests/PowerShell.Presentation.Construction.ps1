param([string] $Module, [string] $Bridge, [string] $DotNet, [string] $Config)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module -Name $Module -DisableNameChecking -ErrorAction Stop

function Assert-Equal($Expected, $Actual) {
    if ($Expected -cne $Actual) { throw "Expected '$Expected', received '$Actual'." }
}

function Assert-Rejected([scriptblock] $Action, [string] $Message) {
    try { $null = & $Action } catch {
        if ($_.Exception.Message -like $Message) { return }
        throw
    }
    throw "Expected rejection matching '$Message'."
}

$session = Start-R3CliSession -BridgePath $Bridge -DotNetPath $DotNet -ConfigPath $Config
try {
    $counter = @{ Select = 0; Present = 0 }
    $source = [ordered]@{ name = 'demo.jar'; amount = 2L; hidden = $true }
    $column = New-R3CliColumn Amount -Selector { param($row) $counter.Select++; $row.amount }.GetNewClosure() `
        -Presentation { param($value) $counter.Present++; New-R3CliSubtext "$value" }.GetNewClosure()
    $table = New-R3CliTable -Columns @($column) -Rows @($source)
    $source.amount = 98
    $source.hidden = $false
    $snapshot = ConvertTo-R3CliJson $table | ConvertFrom-Json -AsHashtable
    Assert-Equal 'subtext' $snapshot.component.rows[0][0].kind
    Assert-Equal '2' $snapshot.component.rows[0][0].text
    $table | Show-R3Cli | Close-R3Cli
    (New-R3CliView $table) | Show-R3Cli | Close-R3Cli
    Assert-Equal 1 $counter.Select
    Assert-Equal 1 $counter.Present
    $rows = ConvertFrom-R3CliResult ($table | ConvertTo-R3CliTableResult)
    Assert-Equal 2 $rows[0].amount
    Assert-Equal $true $rows[0].hidden

    $inline = New-R3CliTable -Columns @('Value') -Rows (,@((New-R3CliSubtext 'inline')))
    $inlineJson = ConvertTo-R3CliJson $inline | ConvertFrom-Json -AsHashtable
    Assert-Equal 'subtext' $inlineJson.component.rows[0][0].kind
    Assert-Rejected { New-R3CliTable -Columns @('Value') -Rows @() } '*Rows*'
    Assert-Rejected { New-R3CliTable -Columns @((New-R3CliColumn Key -Field missing)) -Rows @(@{ value = 2 }) } '*Missing field*'

    $schema = @{ fields = @{ amount = @{ type = 'bytesize' } } }
    $schemaTable = New-R3CliTable @((New-R3CliColumn Amount -Field amount)) @(@{ amount = 2048 }) -RowSchema $schema
    $schemaTableJson = ConvertTo-R3CliJson $schemaTable | ConvertFrom-Json -AsHashtable
    Assert-Equal '2 KiB' $schemaTableJson.component.rows[0][0].text
    $schemaRows = ConvertFrom-R3CliResult ($schemaTable | ConvertTo-R3CliTableResult) -PreserveTypes
    Assert-Equal bytesize $schemaRows[0].amount['$type']
    $projected = New-R3CliTable -Columns @((New-R3CliColumn Amount -Field amount),
        (New-R3CliColumn Label -Selector { param($row) "size $($row.amount)" })) `
        -Rows @(@{ amount = 2048 }) -RowSchema $schema
    $projectedJson = ConvertTo-R3CliJson $projected | ConvertFrom-Json -AsHashtable
    Assert-Equal '2 KiB' $projectedJson.component.rows[0][0].text
    Assert-Equal 'size 2048' $projectedJson.component.rows[0][1].text

    $optionalSchema = @{
        fields = @{ name = @{ type = 'string' }; size = @{ type = 'bytesize' } }
        optional = @('size')
    }
    $size = New-R3CliColumn Size -Field size
    $optionalRows = @(@{ name = 'absent' }, @{ name = 'present'; size = 2048 })
    $optionalTable = New-R3CliTable -Columns @($size) -Rows $optionalRows -RowSchema $optionalSchema
    $optionalJson = ConvertTo-R3CliJson $optionalTable | ConvertFrom-Json -AsHashtable
    Assert-Equal 'null' $optionalJson.component.rows[0][0].text
    Assert-Equal '2 KiB' $optionalJson.component.rows[1][0].text
    $exported = ConvertFrom-R3CliResult ($optionalTable | ConvertTo-R3CliTableResult) -PreserveTypes
    Assert-Equal 'absent' $exported[0].name
    Assert-Equal $false $exported[0].Contains('size')
    Assert-Equal bytesize $exported[1].size['$type']
    Assert-Equal 2048 $exported[1].size.value
    $formattedSize = New-R3CliColumn Size -Field size -Presentation {
        param($value)
        if ($null -eq $value) { New-R3CliSubtext 'Not supplied' } else { New-R3CliSubtext "$value bytes" }
    }
    $optionalProjection = New-R3CliTable -Columns @($formattedSize, (New-R3CliColumn Name -Selector { param($row) $row.name })) `
        -Rows $optionalRows -RowSchema $optionalSchema
    $projectionJson = ConvertTo-R3CliJson $optionalProjection | ConvertFrom-Json -AsHashtable
    Assert-Equal 'Not supplied' $projectionJson.component.rows[0][0].text
    Assert-Equal 'absent' $projectionJson.component.rows[0][1].text
    Assert-Rejected { New-R3CliTable -Columns @((New-R3CliColumn Name -Field name)) -Rows @(@{ size = 2 }) -RowSchema $optionalSchema } '*Missing field*'

    $field = New-R3CliField Size (New-R3CliSemanticValue bytesize 2048)
    Assert-Equal '2 KiB' (ConvertTo-R3CliJson $field | ConvertFrom-Json -AsHashtable).component.text
    $data = @{
        size = New-R3CliSemanticValue bytesize 2048
        binary = [byte[]](0, 1, 255)
        empty = @()
        nil = $null
        literal = @{ '$type' = 'bytesize'; value = 3 }
        duration = [TimeSpan]::FromMilliseconds(12)
    }
    $json = ConvertTo-R3CliResult $data
    $typed = ConvertFrom-R3CliResult $json -PreserveTypes
    Assert-Equal $json (ConvertTo-R3CliResult $typed)
    Assert-Equal bytesize $typed.size['$type']
    $native = ConvertFrom-R3CliResult $json
    Assert-Equal 2048 $native.size
    Assert-Equal 0 $native.empty.Count
    Assert-Equal 3 $native.literal.value
    Assert-Equal 255 $native.binary[2]
    $cycle = @{}
    $cycle.self = $cycle
    Assert-Rejected { ConvertTo-R3CliResult $cycle } '*cycles*'

    $namedSchema = @{ type = 'bytesize' }
    $named = ConvertTo-R3CliResult $data.size -Schema $namedSchema -SchemaId 'urn:r3cli:test:size'
    Assert-Equal 'urn:r3cli:test:size' (ConvertFrom-Json -InputObject $named -AsHashtable).schema
    Assert-Equal 2048 (ConvertFrom-R3CliResult $named -SchemaResolver { $namedSchema }.GetNewClosure())

    $fields = @{ name = 'demo.jar'; size = $data.size }
    $leaf = New-R3CliTreeNode -Presentation 'demo.jar' -Data $fields -MaxChildren 0
    $fields.name = 'mutated'
    $tree = New-R3CliTree (New-R3CliTreeNode 'mods' -Data @{ name = 'mods' } -Children @($leaf))
    $treeData = ConvertFrom-R3CliResult ($tree | ConvertTo-R3CliTreeResult) -PreserveTypes
    Assert-Equal 'demo.jar' $treeData.children[0].data.name
    Assert-Equal bytesize $treeData.children[0].data.size['$type']
    $treeJson = ConvertTo-R3CliJson $tree | ConvertFrom-Json -AsHashtable
    Assert-Equal $false $treeJson.component.root.children[0].Contains('data')
    Assert-Rejected { New-R3CliTreeNode root -Children @($leaf) -MaxChildren 0 } '*child limit*'
    Assert-Rejected { New-R3CliTree (New-R3CliTreeNode root -Children @($leaf, $leaf)) } '*two positions*'
    $model = [pscustomobject]@{ name = 'base'; children = @([pscustomobject]@{ name = 'one'; children = @() }) }
    $tree = New-R3CliTree -Source $model -Data { param($node) @{ name = $node.name } } `
        -Children { param($node) $node.children } -Presentation { param($node) $node.name }
    Assert-Equal 'one' (ConvertFrom-R3CliResult ($tree | ConvertTo-R3CliTreeResult)).children[0].data.name
    Assert-Rejected { New-R3CliTree -Source x -Data { @{} } -Children { param($node) $node } -Presentation { 'x' } } '*scalar ancestor*'
    $model.children = @($model)
    Assert-Rejected { New-R3CliTree -Source $model -Data { @{} } -Children { param($node) $node.children } -Presentation { 'x' } } '*two positions*'

    $help = New-R3CliHelp -Description Intro -Sections @((New-R3CliHelpSection -Standard usage -Children @('Run')))
    $edited = $help | Edit-R3CliHelp -Configure {
        param($builder)
        Add-R3CliHelpContent $builder examples 'Try it'
        Add-R3CliHelpSection $builder (New-R3CliHelpSection custom Custom -Children @('Extra')) -After usage
        Add-R3CliHelpSection $builder (New-R3CliHelpSection more More) -After usage
    }
    $selected = $edited | Select-R3CliHelpSection -Id @('examples', 'usage', 'usage')
    Assert-Equal 'usage,examples' ($selected.sections.id -join ',')
    Assert-Equal 'usage,custom,more,examples' ($edited.sections.id -join ',')
    Assert-Equal 'usage' ($help.sections.id -join ',')
    Assert-Equal 'Intro' ($selected | Select-R3CliHelpSection).description
    Assert-Rejected { $help | Select-R3CliHelpSection -Id absent } '*Unknown help section*'
    $colored = New-R3CliColoredWarning 'Check this'
    Assert-Equal inherit (ConvertTo-R3CliJson $colored | ConvertFrom-Json -AsHashtable).component.body.colour.mode
} finally {
    Stop-R3CliSession $session
}

'{"adapter":"powershell","construction":"ok"}'
