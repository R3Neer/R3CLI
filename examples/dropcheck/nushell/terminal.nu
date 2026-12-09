use presentation.nu *
use domain.nu verify-file

def status-label [kind: string]: nothing -> string {
    match $kind {
        declared => 'Declared'
        verified => 'Verified'
        missing => 'Missing'
        mismatch => 'Mismatch'
        unreadable => 'Unreadable'
    }
}

def file-problem [code: string]: nothing -> record {
    match $code {
        'File.Missing' => {
            {cause: 'A file declared in the manifest is missing.', action: 'Restore the file at the declared path.'}
        }
        'File.SizeMismatch' => {
            {cause: 'The file size differs from the manifest.', action: 'Restore the expected file and verify again.'}
        }
        'File.HashMismatch' => {
            {cause: 'The SHA-256 digest differs from the manifest.', action: 'Restore the expected file and verify again.'}
        }
        'File.Unreadable' => {
            {cause: 'The path is unreadable or is a link.', action: 'Use a readable regular file inside the delivery.'}
        }
        _ => { {cause: 'Dropcheck could not read the delivery.', action: 'Check the command and manifest.'} }
    }
}

def file-diagnostic [row: record]: nothing -> record {
    let problem = (file-problem $row.code)
    let level = (if $row.kind == missing { 'warning' } else { 'error' })
    r3cli diagnostic $level $row.code $problem.cause --details $row.path --recovery $problem.action
}

def tree-entry [label: string, rows: list<record>, depth: int]: nothing -> record {
    let named = ($rows | group-by {|row| $row.parts | get $depth | str lowercase } | values)
    let children = ($named | each {|group|
        let first = ($group | first)
        let name = ($first.parts | get $depth)
        if ($first.parts | length) == ($depth + 1) {
            let item = (r3cli line $name (r3cli subtext $"  (status-label $first.kind)"))
            r3cli tree-node $item --max-children 0 --data {
                name: $name, path: $first.path, size: ($first.size | into filesize), status: $first.kind
            }
        } else {
            tree-entry $name $group ($depth + 1)
        }
    })
    let marker = (r3cli colored-text '▸' --token accent.foreground)
    r3cli tree-node (r3cli line $marker ' ' $label) ...$children --data {name: $label, kind: directory}
}

def make-report [manifest: record, rows: list<record>, operation: string]: nothing -> record {
    let has_issues = ($rows | any {|row| $row.code != null })
    let by_file = ($rows | each {|row|
        {
            path: $row.path
            size: ($row.size | into filesize)
            status: (status-label $row.kind)
        }
    })
    let columns = [
        (r3cli column File --field path)
        (r3cli column Size --field size)
        (r3cli column Status --field status)
    ]
    let table = (r3cli table $columns $by_file)
    let title = ($manifest.title | str replace --all --regex '\s+' ' ' | str trim)
    let tree = (r3cli tree (tree-entry $title $rows 0))
    let leader = (r3cli tab-leader 18 '.')
    let heading = (r3cli view
        (r3cli banner $title --symbol '=')
        (r3cli title 'Delivery manifest')
        (r3cli separator)
        (r3cli line (r3cli text 'Dropcheck') (r3cli subtext ' · Offline delivery check'))
        (r3cli field 'Version ' $manifest.version $leader)
        (r3cli field 'Created ' $manifest.createdAt $leader)
        (r3cli field 'Delivery ' $"($manifest.deliveryDate) ($manifest.cutoff)" $leader)
        (r3cli field 'Declared size ' ($manifest.totalSize | into filesize) $leader)
    )
    let reports = (r3cli section Files --count ($rows | length)
        $table
        (r3cli section 'Delivery tree' $tree)
    )
    let summary = if $operation == inspect {
        [
            (r3cli info 'The manifest declares these files.')
            (r3cli colored-info 'Run verify to check the payload.')
        ]
    } else if $has_issues {
        [
            (r3cli warning 'Some files did not pass verification.')
            (r3cli colored-warning 'Review the affected files before delivery.')
            ...($rows | where {|row| $row.code != null } | each {|row| file-diagnostic $row })
        ]
    } else {
        [
            (r3cli success 'All files verified.')
            (r3cli colored-success 'The delivery is ready.')
        ]
    }

    r3cli view $heading (r3cli blank-line) $reports (r3cli section Results ...$summary)
}

export def show-report [manifest: record, rows: list<record>, operation: string] {
    make-report $manifest $rows $operation | r3cli show | ignore
}

export def export-report [manifest: record, rows: list<record>, operation: string]: nothing -> string {
    make-report $manifest $rows $operation | r3cli to-json
}

export def export-result [manifest: record, rows: list<record>, operation: string]: nothing -> string {
    let kind = if $operation == inspect {
        'inspection'
    } else if ($rows | any {|row| $row.code != null }) {
        'issues'
    } else {
        'verified'
    }
    let files = ($rows | each {|row|
        {
            path: $row.path
            size: ($row.size | into filesize)
            sha256: ($row.sha256 | decode hex)
            kind: $row.kind
            code: $row.code
        }
    })
    {
        operation: $operation
        kind: $kind
        title: $manifest.title
        release: (r3cli semantic-value semver $manifest.version)
        createdAt: (r3cli semantic-value timestamp $manifest.createdAt)
        deliveryDate: (r3cli semantic-value calendar-date $manifest.deliveryDate)
        cutoff: (r3cli semantic-value time-of-day $manifest.cutoff)
        totalSize: ($manifest.totalSize | into filesize)
        files: $files
    } | r3cli to-json-result
}

export def start-report [] {
    let output = if $env.DROPCHECK_HUMAN_OUTPUT? == stdout { 'stdout' } else { 'stderr' }
    let configuration = (r3cli output-configuration --from-environment)
    r3cli start-session --output $output --configuration $configuration | ignore
}

export def begin-verification [compact: bool] {
    let manifest = (r3cli view --mount (r3cli activity-display 'Read manifest' --spinner (r3cli spinner --interval-ms 100)))
    let check = (r3cli view --mount (r3cli activity-display 'Check files' --state pending))
    let summary = (r3cli view --mount (r3cli activity-display Summarize --state pending))
    let state = (r3cli state {path: null, elapsed: 0sec, rate: null, progress: null})
    let live = (r3cli bound-view $state {|current|
        if $current.path == null {
            []
        } else {
            let rate = if $current.rate != null {
                let unit = if $current.rate < 1024 { 'B' } else { 'KiB' }
                $" · ($current.rate | into filesize | format filesize $unit)/s"
            } else { '' }
            let line = (r3cli line (r3cli subtext $"($current.path) · ($current.elapsed | into string)($rate)"))
            if $compact {
                [$line (r3cli progress-bar $current.progress.completed $current.progress.total)]
            } else {
                [$line]
            }
        }
    })
    let detail = (r3cli view --mount $live)
    let root = (r3cli show (r3cli stages-display Verification $manifest $check $summary) $detail)
    {
        root: $root
        manifest: (r3cli mounted-view $manifest)
        check: (r3cli mounted-view $check)
        summary: (r3cli mounted-view $summary)
        detail: (r3cli mounted-view $detail)
        state: $state
    }
}

export def discard-verification [stages: record] {
    r3cli remove $stages.root | ignore
    r3cli release-state $stages.state
}

def read-rate [bytes: int, elapsed: duration]: nothing -> any {
    let elapsed_ns = ($elapsed | into int)
    if $elapsed_ns > 0 {
        try { $bytes / ($elapsed_ns / 1000000000) | into int } catch { null }
    }
}

def show-metrics [rows: list<record>, elapsed: duration, bytes: int] {
    let total = ($rows | length)
    let verified = ($rows | where kind == verified | length)
    let ratio = ($verified / $total | math round --precision 6)
    let rate = (read-rate $bytes $elapsed)
    let columns = [
        (r3cli column Elapsed --field elapsed)
        (r3cli column Verified --field verified)
        (r3cli column 'Read rate' --field rate)
    ]
    let table = (r3cli table $columns [{
        elapsed: $elapsed
        verified: (r3cli semantic-value percentage $ratio)
        rate: (if $rate != null { r3cli semantic-value transfer-rate ($rate | into string) })
    }])
    r3cli section 'Verification metrics' $table | r3cli show | ignore
}

export def verify-live [manifest: record, compact: bool, pace: int, stages: record]: nothing -> list<record> {
    let total = ($manifest.files | length)
    let started = (date now)
    r3cli finish-task $stages.manifest succeeded
    r3cli activity-display 'Check files' | r3cli update $stages.check | ignore
    mut rows = []
    mut bytes_read = 0
    for entry in $manifest.files {
        let elapsed = ((date now) - $started)
        let rate = if $bytes_read > 0 { read-rate $bytes_read $elapsed }
        let counts = (r3cli task-progress ($rows | length) $total --unit files)
        if not $compact {
            r3cli progress-display 'Check files' --progress $counts | r3cli update $stages.check | ignore
        }
        r3cli set-state $stages.state {path: $entry.path, elapsed: $elapsed, rate: $rate, progress: $counts}
        if $pace > 0 { sleep ($pace * 1ms) }
        let row = (verify-file $manifest.root $entry)
        if $row.kind == verified or $row.code == File.HashMismatch {
            $bytes_read = $bytes_read + $entry.size
        }
        $rows = ($rows | append $row)
    }
    let result = (if ($rows | any {|row| $row.code != null }) { 'failed' } else { 'succeeded' })
    r3cli finish-task $stages.check $result --progress (r3cli task-progress $total $total --unit files)
    r3cli remove $stages.detail | ignore
    r3cli release-state $stages.state
    r3cli finish-task $stages.summary succeeded
    r3cli close $stages.root | ignore
    show-metrics $rows ((date now) - $started) $bytes_read
    $rows
}

export def show-problem [code: string, message: string, --details: string] {
    (r3cli view
        (r3cli failure 'Dropcheck could not continue.')
        (r3cli colored-failure 'Check the command or delivery manifest.')
        (r3cli diagnostic error $code $message --details $details --recovery (r3cli command 'dropcheck help')))
    | r3cli show | ignore
}

export def show-help [command: any, ids: list<string>] {
    let usage = if $command == null {
        (r3cli syntax-sequence (r3cli command dropcheck)
            (r3cli alternatives inspect verify help explain)
            (r3cli optional (r3cli repeated (r3cli argument-name argument))))
    } else {
        (r3cli syntax-sequence (r3cli command $"dropcheck ($command)") (r3cli argument-name manifest)
            (r3cli optional (r3cli syntax-sequence (r3cli option-name format) (r3cli alternatives human data presentation))))
    }
    let sections = [
        (r3cli help-section usage Usage (r3cli line $usage))
        (r3cli help-section subcommands Subcommands
            (r3cli field inspect 'Read the declared contents.')
            (r3cli field verify 'Compare the payload with its manifest.')
            (r3cli field explain 'Describe a diagnostic code.'))
        (r3cli help-section parameters Parameters (r3cli field manifest 'Path to the JSON delivery manifest.'))
        (r3cli help-section options Options
            (r3cli field '--format' 'Select human, data or presentation.')
            (r3cli field '--compact' 'Use a standalone progress bar during verify.')
            (r3cli field '--pace-ms' 'Wait before checking each file in human verify.'))
        (r3cli help-section examples Examples (r3cli literal-block 'dropcheck verify "Field report/manifest.json" --format data'))
        (r3cli help-section io 'Input and output'
            (r3cli field stdin 'Unused. Read the manifest from its path.')
            (r3cli field stdout 'One JSON document in data or presentation mode.')
            (r3cli field stderr 'Human reports, progress and diagnostics.'))
        (r3cli help-section notes Notes 'Dropcheck never writes to the delivery.')
    ]
    let page = (r3cli help ...$sections --description 'Inspect and verify a local delivery.')
    r3cli help-select-sections $page ...$ids | r3cli show | ignore
}

export def show-explanation [code: string]: nothing -> bool {
    if $code not-in [File.Missing File.SizeMismatch File.HashMismatch File.Unreadable Dropcheck.InvalidArguments Dropcheck.InvalidManifest Dropcheck.UnknownDiagnostic] {
        return false
    }
    let problem = (file-problem $code)
    (r3cli help
        (r3cli help-section cause Cause (r3cli line $problem.cause))
        (r3cli help-section actions Actions (r3cli line $problem.action))
        (r3cli help-section examples Examples (r3cli literal-block 'dropcheck verify manifest.json'))
        --description $code)
    | r3cli show | ignore
    true
}
