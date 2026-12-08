function Read-DropcheckManifest {
    param([string] $Path)

    $manifestPath = (Resolve-Path -LiteralPath $Path).ProviderPath
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8 |
        ConvertFrom-Json -AsHashtable -DateKind String -Depth 20 -NoEnumerate
    if ($manifest -isnot [System.Collections.IDictionary]) { throw 'The manifest must be a JSON object.' }

    foreach ($key in 'title', 'version', 'createdAt', 'deliveryDate', 'cutoff') {
        if ($manifest[$key] -isnot [string] -or [string]::IsNullOrWhiteSpace($manifest[$key])) {
            throw "Manifest field '$key' must contain text."
        }
    }

    if ($manifest.title -match '[\x00-\x1F\x7F-\x9F\u2028\u2029]') {
        throw 'Manifest title must be a single line without control characters.'
    }

    $semver = '\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z'
    $release = [regex]::Match($manifest.version, $semver)
    if (-not $release.Success -or $release.Groups[4].Value -match '(?:\A|\.)0[0-9]+(?:\.|\z)') {
        throw 'Manifest version must be a semantic version.'
    }

    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $dateStyle = [Globalization.DateTimeStyles]::None
    $created = [DateTimeOffset]::MinValue
    $date = [DateOnly]::MinValue
    $time = [TimeOnly]::MinValue
    if ($manifest.createdAt -cnotmatch '\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z' -or
        -not [DateTimeOffset]::TryParse($manifest.createdAt, $invariant, $dateStyle, [ref] $created)) {
        throw 'Manifest createdAt must be an RFC 3339 timestamp with an offset.'
    }
    if (-not [DateOnly]::TryParseExact($manifest.deliveryDate, 'yyyy-MM-dd', $invariant, $dateStyle, [ref] $date)) {
        throw 'Manifest deliveryDate must use the ISO date format.'
    }
    if ($manifest.cutoff -cnotmatch '\A[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?\z' -or
        -not [TimeOnly]::TryParse($manifest.cutoff, $invariant, $dateStyle, [ref] $time)) {
        throw 'Manifest cutoff must use the ISO local time format.'
    }
    if ($manifest.files -isnot [array] -or $manifest.files.Count -eq 0) {
        throw 'Manifest files must be a nonempty array.'
    }

    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    [long] $totalSize = 0
    $files = foreach ($file in $manifest.files) {
        if ($file -isnot [System.Collections.IDictionary]) { throw 'Each file entry must be an object.' }
        $relative = $file['path']
        if ($relative -isnot [string] -or $relative -match '[:\\\x00]|(?:\A|/)\.{1,2}(?:/|\z)|\A/|/\z|//' -or
            $relative.Length -eq 0) {
            throw 'Each path must be relative to the manifest and use nonempty slash-delimited segments.'
        }
        if (-not $paths.Add($relative)) { throw "Duplicate delivery path: $relative" }
        $size = $file['size']
        if (($size -isnot [int] -and $size -isnot [long]) -or $size -lt 0) {
            throw "Invalid declared size for $relative"
        }
        if ($size -gt [long]::MaxValue - $totalSize) { throw 'Total declared size exceeds a signed 64-bit byte count.' }
        $totalSize += $size
        if ($file['sha256'] -isnot [string] -or $file['sha256'] -cnotmatch '\A[0-9a-fA-F]{64}\z') {
            throw "Invalid SHA-256 digest for $relative"
        }
        [pscustomobject]@{
            Path = $relative
            Size = [long] $size
            Checksum = [Convert]::FromHexString($file['sha256'])
        }
    }

    foreach ($file in $files) {
        $prefix = $file.Path
        while (($slash = $prefix.LastIndexOf('/')) -ge 0) {
            $prefix = $prefix.Substring(0, $slash)
            if ($paths.Contains($prefix)) { throw "A declared file is an ancestor of $($file.Path)" }
        }
    }

    [pscustomobject]@{
        Root = [IO.Path]::GetDirectoryName($manifestPath)
        Title = $manifest.title
        Release = $manifest.version
        CreatedAt = $created
        DeliveryDate = $date
        Cutoff = $time
        TotalSize = $totalSize
        Files = @($files)
    }
}

function New-DropcheckFileResult {
    param($File, [string] $Kind, [string] $Code)

    [pscustomobject]@{
        Path = $File.Path
        Size = $File.Size
        Checksum = $File.Checksum
        Kind = $Kind
        Code = if ($Code) { $Code } else { $null }
    }
}

function Test-DropcheckFile {
    param([string] $Root, $File)

    # Inspect one path segment at a time so an intermediate link cannot redirect the file read.
    $path = $Root
    $segments = $File.Path.Split('/')
    try {
        for ($index = 0; $index -lt $segments.Count; $index++) {
            $segment = $segments[$index]
            if ($IsWindows -and ($segment.EndsWith(' ') -or $segment.EndsWith('.') -or
                    $segment -match '\A(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|\z)')) {
                return (New-DropcheckFileResult $File unreadable File.Unreadable)
            }
            $path = [IO.Path]::Combine($path, $segment)
            $attributes = [IO.File]::GetAttributes($path)
            if ($attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
                return (New-DropcheckFileResult $File unreadable File.Unreadable)
            }
            if ($attributes.HasFlag([IO.FileAttributes]::Directory) -eq ($index -eq $segments.Count - 1)) {
                return (New-DropcheckFileResult $File unreadable File.Unreadable)
            }
        }

        $stream = [IO.File]::OpenRead($path)
        try {
            if ($stream.Length -ne $File.Size) { return (New-DropcheckFileResult $File mismatch File.SizeMismatch) }
            $digest = [Security.Cryptography.SHA256]::HashData($stream)
            if ([Convert]::ToHexString($digest) -cne [Convert]::ToHexString($File.Checksum)) {
                return (New-DropcheckFileResult $File mismatch File.HashMismatch)
            }
            return (New-DropcheckFileResult $File verified)
        } finally {
            $stream.Dispose()
        }
    } catch {
        $cause = $_.Exception.GetBaseException()
        if ($cause -is [IO.FileNotFoundException] -or $cause -is [IO.DirectoryNotFoundException]) {
            return (New-DropcheckFileResult $File missing File.Missing)
        }
        if ($cause -is [IO.IOException] -or $cause -is [UnauthorizedAccessException] -or
            $cause -is [ArgumentException] -or $cause -is [NotSupportedException]) {
            return (New-DropcheckFileResult $File unreadable File.Unreadable)
        }
        throw
    }
}
