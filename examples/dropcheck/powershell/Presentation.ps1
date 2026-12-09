$script:HelpSections = @('usage', 'subcommands', 'parameters', 'options', 'examples', 'io', 'notes')
$script:DiagnosticHelp = @{
    'File.Missing' = @('A declared file is missing.', 'Restore it at the path recorded in the manifest.')
    'File.SizeMismatch' = @('The file has an unexpected size.', 'Restore the correct version of the file.')
    'File.HashMismatch' = @('The file contents differ from the manifest.', 'Restore the original copy and verify again.')
    'File.Unreadable' = @('The file or one of its parent directories could not be read safely.', 'Check access and replace links with ordinary files.')
    'Dropcheck.InvalidArguments' = @('The arguments do not match a Dropcheck command.', 'Consult the usage and options for the command.')
    'Dropcheck.InvalidManifest' = @('The delivery manifest could not be read or contains invalid data.', 'Correct the manifest using the example below.')
    'Dropcheck.UnknownDiagnostic' = @('The diagnostic identifier is unknown.', 'Use the identifier printed in a Dropcheck diagnostic.')
}

function New-DropcheckDiagnostic {
    param([string] $Code, [string] $Details)

    $summary, $action = $script:DiagnosticHelp[$Code]
    $level = if ($Code -ceq 'File.Missing') { 'warning' } else { 'error' }
    New-R3CliDiagnostic $level $Code $summary -Details $Details -Recovery (New-R3CliText $action)
}

function New-DropcheckManifestExample {
    New-R3CliLiteralBlock '{"path":"report.txt","size":0,"sha256":"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"}'
}

function New-DropcheckHelp {
    param([string] $Operation, [string[]] $Selected)

    $formats = New-R3CliAlternatives human data presentation
    $formatOption = New-R3CliOptional (New-R3CliSyntaxSequence (New-R3CliOptionName format) $formats)
    $manifestArg = New-R3CliArgumentName manifest
    $usageCommand = if ($Operation) {
        $items = @((New-R3CliCommand "dropcheck $Operation"), $manifestArg, $formatOption)
        if ($Operation -ceq 'verify') {
            $items += New-R3CliOptional (New-R3CliOptionName compact)
            $items += New-R3CliOptional (New-R3CliSyntaxSequence (New-R3CliOptionName 'pace-ms') (New-R3CliArgumentName milliseconds))
        }
        New-R3CliLine (New-R3CliSyntaxSequence -Items $items)
    } else {
        New-R3CliLine (New-R3CliSyntaxSequence (New-R3CliCommand 'dropcheck') (New-R3CliAlternatives inspect verify help explain))
    }

    $sections = @(
        (New-R3CliHelpSection usage Usage $usageCommand (
            New-R3CliLine (New-R3CliSyntaxSequence (New-R3CliCommand 'dropcheck help') (
                New-R3CliOptional (New-R3CliAlternatives inspect verify)) (
                New-R3CliOptional (New-R3CliRepeated (New-R3CliArgumentName section))))))
        (New-R3CliHelpSection subcommands Subcommands (
            New-R3CliField inspect 'Read and display a delivery manifest.') (
            New-R3CliField verify 'Check declared file sizes and checksums.') (
            New-R3CliField explain 'Show help for a diagnostic code.'))
        (New-R3CliHelpSection parameters Parameters (New-R3CliField manifest 'Path to the delivery manifest.'))
        (New-R3CliHelpSection options Options (
            New-R3CliField '--format' 'Choose human, data or presentation output.') (
            New-R3CliField '--compact' 'Use the compact verification progress bar.') (
            New-R3CliField '--pace-ms' 'Wait up to 1000 ms per file in human verification.'))
        (New-R3CliHelpSection examples Examples (
            New-R3CliLiteralBlock 'dropcheck verify "Field report/manifest.json" --format data'))
        (New-R3CliHelpSection io 'Input and output' (
            New-R3CliField stdin 'Unused. Read the manifest from its path.') (
            New-R3CliField stdout 'One JSON document in data or presentation mode.') (
            New-R3CliField stderr 'Human reports, progress and diagnostics.'))
        (New-R3CliHelpSection notes Notes (New-R3CliSubtext 'Dropcheck checks declared files and leaves the delivery unchanged.'))
    )
    New-R3CliHelp -Sections $sections -Description 'Inspect and verify a local file delivery.' |
        Select-R3CliHelpSection -Id $Selected
}

function New-DropcheckExplanation {
    param([string] $Code)

    $summary, $action = $script:DiagnosticHelp[$Code]
    New-R3CliHelp -Description $Code -Sections @(
        (New-R3CliHelpSection cause Cause (New-R3CliText $summary))
        (New-R3CliHelpSection action Action (New-R3CliText $action))
        (New-R3CliHelpSection examples Examples (
            New-R3CliLine (New-R3CliCommand 'dropcheck verify manifest.json')) (
            New-DropcheckManifestExample))
    )
}

function New-DropcheckTreeChildren {
    param([object[]] $Files, [int] $Level)

    $folders = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::OrdinalIgnoreCase)
    $items = foreach ($file in $Files) {
        $segments = $file.Path.Split('/')
        $name = $segments[$Level]
        if ($Level -eq $segments.Count - 1) {
            @{ Name = $name; File = $file }
        } else {
            if (-not $folders.Contains($name)) {
                $folders[$name] = [Collections.Generic.List[object]]::new()
                @{ Name = $name; File = $null }
            }
            $folders[$name].Add($file)
        }
    }

    foreach ($item in $items) {
        if ($item.File) {
            New-R3CliTreeNode $item.Name -MaxChildren 0 -Data @{
                name = $item.Name; path = $item.File.Path; size = New-R3CliSemanticValue bytesize $item.File.Size
                status = $item.File.Kind
            }
        } else {
            $children = @(New-DropcheckTreeChildren -Files $folders[$item.Name].ToArray() -Level ($Level + 1))
            New-R3CliTreeNode (New-R3CliLine (New-R3CliSubtext 'Directory ') $item.Name) -Children $children -Data @{
                name = $item.Name; kind = 'directory'
            }
        }
    }
}

function New-DropcheckReport {
    param($Manifest, [object[]] $Files, [string] $Operation)

    $labels = @{ declared = 'Declared'; verified = 'Verified'; missing = 'Missing'; mismatch = 'Mismatch'; unreadable = 'Unreadable' }
    $rows = foreach ($file in $Files) {
        [ordered]@{
            path = $file.Path
            size = New-R3CliSemanticValue bytesize $file.Size
            status = $labels[$file.Kind]
            sha256 = $file.Checksum
            code = $file.Code
        }
    }
    $columns = @(
        (New-R3CliColumn File -Field path)
        (New-R3CliColumn Size -Field size)
        (New-R3CliColumn Status -Field status)
    )
    $table = New-R3CliTable -Columns $columns -Rows @($rows)
    $tree = New-R3CliTree (New-R3CliTreeNode $Manifest.Title -Data @{ name = $Manifest.Title; kind = 'delivery' } -Children @(
        New-DropcheckTreeChildren -Files $Files -Level 0
    ))
    $leader = New-R3CliTabLeader 15 '.'
    $details = New-R3CliSection Delivery -Children @(
        (New-R3CliField Release (New-R3CliSemanticValue semver $Manifest.Release) -Separator $leader)
        (New-R3CliField 'Declared size' (New-R3CliSemanticValue bytesize $Manifest.TotalSize) -Separator $leader)
        (New-R3CliField Created $Manifest.CreatedAt -Separator $leader)
        (New-R3CliField 'Delivery date' $Manifest.DeliveryDate -Separator $leader)
        (New-R3CliField Cutoff $Manifest.Cutoff -Separator $leader)
        (New-R3CliSection Contents -Children @($table, $tree) -Count $Files.Count)
    )

    $outcome = if ($Operation -ceq 'inspect') {
        New-R3CliInfo 'Manifest loaded.'
    } elseif ($Files.Code -ne $null) {
        New-R3CliColoredWarning 'Delivery has issues.'
        foreach ($file in $Files) {
            if ($file.Code) { New-DropcheckDiagnostic $file.Code $file.Path }
        }
        New-DropcheckManifestExample
    } else {
        New-R3CliColoredSuccess 'Delivery verified.'
    }

    New-R3CliView -Children @(
        (New-R3CliBanner $Manifest.Title -Symbol '=')
        (New-R3CliTitle 'Delivery report')
        (New-R3CliLine (New-R3CliColoredText 'Dropcheck' -Token 'title.foreground') ' ' (New-R3CliSubtext 'local delivery'))
        (New-R3CliSeparator)
        (New-R3CliBlankLine)
        (New-R3CliView -Children @($details))
        $outcome
    )
}

function New-DropcheckStages {
    New-R3CliStagesDisplay 'Verify delivery' -Stages @(
        (New-R3CliActivityDisplay 'Read manifest' -Spinner (New-R3CliSpinner))
        (New-R3CliActivityDisplay 'Check files' -State pending)
        (New-R3CliActivityDisplay 'Summarize' -State pending)
    )
}

function New-DropcheckProgress {
    param([hashtable] $Frame)

    if ($Frame.Compact) {
        New-R3CliProgressBar $Frame.Completed $Frame.Total
    } else {
        $progress = New-R3CliTaskProgress $Frame.Completed $Frame.Total -Unit files
        New-R3CliProgressDisplay 'Verify delivery' -Progress $progress
    }

    $leader = New-R3CliTabLeader 15 '.'
    $rate = if ($Frame.Elapsed.Ticks -gt 0 -and $Frame.Bytes -gt 0) {
        New-R3CliSemanticValue 'transfer-rate' ([decimal] $Frame.Bytes * [TimeSpan]::TicksPerSecond / $Frame.Elapsed.Ticks)
    } else {
        'Waiting for file data'
    }
    New-R3CliField 'Completion' (New-R3CliSemanticValue percentage ([decimal] $Frame.Completed / $Frame.Total)) -Separator $leader
    New-R3CliField 'Elapsed' $Frame.Elapsed -Separator $leader
    New-R3CliField 'Read rate' $rate -Separator $leader
    New-R3CliField 'Current file' $Frame.File -Separator $leader
}

function New-DropcheckMetrics {
    param([long] $Verified, [long] $Total, [long] $Bytes, [TimeSpan] $Elapsed)

    $rate = if ($Elapsed.TotalSeconds -gt 0) { [decimal] $Bytes / [decimal] $Elapsed.TotalSeconds } else { [decimal] 0 }
    $columns = @(
        (New-R3CliColumn 'Verified' -Field ratio)
        (New-R3CliColumn 'Read time' -Field elapsed)
        (New-R3CliColumn 'Average rate' -Field rate)
    )
    $row = @{
        ratio = New-R3CliSemanticValue percentage ([decimal] $Verified / $Total)
        elapsed = $Elapsed
        rate = New-R3CliSemanticValue 'transfer-rate' $rate
    }
    New-R3CliTable -Columns $columns -Rows @($row)
}


function ConvertTo-DropcheckResult {
    param($Manifest, [object[]] $Files, [string] $Operation, [string] $Bridge)

    $kind = if ($Operation -ceq 'inspect') { 'inspection' } elseif ($Files.Code -ne $null) { 'issues' } else { 'verified' }
    $rows = foreach ($file in $Files) {
        [ordered]@{
            path = $file.Path
            size = New-R3CliSemanticValue bytesize $file.Size
            sha256 = $file.Checksum
            kind = $file.Kind
            code = $file.Code
        }
    }
    $data = [ordered]@{
        operation = $Operation
        kind = $kind
        title = $Manifest.Title
        release = New-R3CliSemanticValue semver $Manifest.Release
        createdAt = $Manifest.CreatedAt
        deliveryDate = $Manifest.DeliveryDate
        cutoff = $Manifest.Cutoff
        totalSize = New-R3CliSemanticValue bytesize $Manifest.TotalSize
        files = @($rows)
    }
    ConvertTo-R3CliResult -InputObject $data -BridgePath $Bridge
}
