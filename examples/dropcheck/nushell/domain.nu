# Manifest and filesystem logic for Dropcheck.
def invalid [message: string] {
    error make --unspanned {msg: $message}
}

def required-text [entry: record, name: string]: nothing -> string {
    let value = ($entry | get -o $name)
    if ($value | describe) != 'string' or ($value | str trim | is-empty) {
        invalid $"Expected nonempty text in ($name)."
    }
    $value
}

def validate-entry [entry: any]: nothing -> record {
    if not ($entry | describe | str starts-with record) {
        invalid 'Each entry in files must be a record.'
    }

    let path = (required-text $entry path)
    let parts = ($path | split row '/')
    if ($path =~ '[\\:\x00-\x1f]') or ($parts | any {|part| $part in ['' '.' '..'] }) {
        invalid $"Invalid delivery path: ($path)."
    }
    if $nu.os-info.name == windows and ($parts | any {|part|
        $part =~ '([ .]$|[<>\"|?*]|(?i)^(con|conin\$|conout\$|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³])(\.|$))'
    }) {
        invalid $"Invalid Windows delivery path: ($path)."
    }

    let size = $entry.size?
    if ($size | describe) != 'int' or $size < 0 {
        invalid $"Invalid byte count for ($path)."
    }

    let checksum = (required-text $entry sha256)
    if $checksum !~ '^[0-9a-fA-F]{64}$' {
        invalid $"Expected a SHA-256 digest for ($path)."
    }

    {path: $path, parts: $parts, size: $size, sha256: ($checksum | str lowercase)}
}

export def load-manifest [filename: string]: nothing -> record {
    let absolute = ($filename | path expand --no-symlink)
    let source = (open --raw $absolute | from json)
    if not ($source | describe | str starts-with record) {
        invalid 'The manifest must be a JSON object.'
    }

    let title = (required-text $source title)
    if $title =~ '[\x00-\x1f\x7f-\x9f\x{2028}\x{2029}]' {
        invalid 'Expected a single-line title without control characters.'
    }
    let release = (required-text $source version)
    let created_at = (required-text $source createdAt)
    let delivery_date = (required-text $source deliveryDate)
    let cutoff = (required-text $source cutoff)

    if $release !~ '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$' {
        invalid 'Expected a semantic version in version.'
    }
    let prerelease = ($release | split row '+' | first | split row '-' | skip 1 | str join '-')
    if ($prerelease | split row '.' | any {|part| $part =~ '^0[0-9]+$' }) {
        invalid 'Numeric prerelease identifiers cannot have leading zeroes.'
    }

    let date_pattern = '[0-9]{4}-[0-9]{2}-[0-9]{2}'
    let time_pattern = '(?:[01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9](?:\.[0-9]{1,7})?'
    let offset_pattern = '(?:Z|[+-](?:(?:0[0-9]|1[0-3]):[0-5][0-9]|14:00))'
    if $created_at !~ $"^($date_pattern)T($time_pattern)($offset_pattern)$" {
        invalid 'Expected an RFC 3339 timestamp with offset in createdAt.'
    }
    if $delivery_date !~ $"^($date_pattern)$" {
        invalid 'Expected an ISO date in deliveryDate.'
    }
    if $cutoff !~ $"^($time_pattern)$" {
        invalid 'Expected an ISO local time in cutoff.'
    }

    for date in [$delivery_date ($created_at | str substring 0..9)] {
        let parsed = (try { $"($date)T00:00:00Z" | into datetime } catch { null })
        if ($date | str starts-with '0000-') or $parsed == null {
            invalid $"Invalid calendar date: ($date)."
        }
    }

    let raw_files = $source.files?
    if not (($raw_files | describe) =~ '^(list|table)') or ($raw_files | is-empty) {
        invalid 'Expected a nonempty files array.'
    }

    let files = ($raw_files | each {|entry| validate-entry $entry })
    let keys = ($files | get path | str lowercase)
    if ($keys | uniq | length) != ($keys | length) {
        invalid 'File paths must be unique, ignoring case.'
    }
    for file in $files {
        let parents = ($file.parts | drop 1)
        mut ancestor = []
        for segment in $parents {
            $ancestor = ($ancestor | append ($segment | str lowercase))
            if ($ancestor | str join '/') in $keys {
                invalid $"A delivery file also serves as a directory for ($file.path)."
            }
        }
    }

    let total_size = ($files | get size | math sum)
    if ($total_size | describe) != 'int' or $total_size < 0 {
        invalid 'Total declared bytes exceed the signed 64-bit range.'
    }

    {
        title: $title
        version: $release
        createdAt: $created_at
        deliveryDate: $delivery_date
        cutoff: $cutoff
        root: ($absolute | path dirname)
        totalSize: $total_size
        files: $files
    }
}

def outcome [entry: record, kind: string, code: any]: nothing -> record {
    $entry | merge {kind: $kind, code: $code}
}

export def declared-file [entry: record]: nothing -> record {
    outcome $entry declared null
}

export def verify-file [root: string, entry: record]: nothing -> record {
    if ($root | path type) != 'dir' {
        return (outcome $entry unreadable File.Unreadable)
    }

    mut current = $root
    let final_index = (($entry.parts | length) - 1)

    for part in ($entry.parts | enumerate) {
        $current = ($current | path join $part.item)
        # Inspect the directory entry before opening a file or descending into a directory.
        let probe = (try {
            {details: (ls --directory --long --all $current | first --strict), missing: false}
        } catch {|err|
            {details: null, missing: ($err.details.code? == 'nu::shell::io::not_found')}
        })
        if $probe.details == null {
            return (if $probe.missing {
                outcome $entry missing File.Missing
            } else {
                outcome $entry unreadable File.Unreadable
            })
        }
        let details = $probe.details

        let expected_type = (if $part.index == $final_index { 'file' } else { 'dir' })
        if $details.type != $expected_type or $details.target? != null {
            return (outcome $entry unreadable File.Unreadable)
        }

        if $part.index == $final_index and ($details.size | into int) != $entry.size {
            return (outcome $entry mismatch File.SizeMismatch)
        }
    }

    # The raw byte stream is hashed directly, without interpreting the payload as text.
    let actual = (try { open --raw $current | hash sha256 } catch { null })
    if $actual == null {
        outcome $entry unreadable File.Unreadable
    } else if ($actual | str lowercase) != $entry.sha256 {
        outcome $entry mismatch File.HashMismatch
    } else {
        outcome $entry verified null
    }
}
