use domain.nu *
use terminal.nu *

def invalid-arguments [message: string] {
    error make --unspanned {msg: $message}
}

def parse-operation [arguments: list<string>]: nothing -> record {
    if ($arguments | length) < 2 or ($arguments.1 | str starts-with '--') {
        invalid-arguments 'Supply a path to the manifest.'
    }

    let command = $arguments.0
    let manifest = $arguments.1
    let options = ($arguments | skip 2)
    let count = ($options | length)
    mut index = 0
    mut format = 'human'
    mut compact = false
    mut pace = 0
    mut seen = []
    while $index < $count {
        let option = ($options | get $index)
        if $option in $seen {
            invalid-arguments $"Duplicate option: ($option)."
        }
        $seen = ($seen | append $option)
        $index = $index + 1
        match $option {
            '--format' => {
                let value = ($options | get -o $index)
                if $value not-in [human data presentation] {
                    invalid-arguments 'Expected human, data or presentation after --format.'
                }
                $format = $value
                $index = $index + 1
            }
            '--compact' if $command == verify => {
                $compact = true
            }
            '--pace-ms' if $command == verify => {
                let value = ($options | get -o $index)
                if $value == null or $value !~ '^[0-9]+$' {
                    invalid-arguments 'Expected a pace between 0 and 1000 milliseconds.'
                }
                let milliseconds = (try { $value | into int } catch { -1 })
                if $milliseconds < 0 or $milliseconds > 1000 {
                    invalid-arguments 'Expected a pace between 0 and 1000 milliseconds.'
                }
                $pace = $milliseconds
                $index = $index + 1
            }
            _ => { invalid-arguments $"Unknown option: ($option)." }
        }
    }

    {command: $command, manifest: $manifest, format: $format, compact: $compact, pace: $pace}
}

def help-command [rest: list<string>] {
    let command = ($rest | first)
    let selected_command = (if $command in [inspect verify] { $command })
    let ids = (if $selected_command != null { $rest | skip 1 } else { $rest })
    if ($ids | any {|id| $id not-in [usage subcommands parameters options examples io notes] }) {
        show-problem Dropcheck.InvalidArguments 'Unknown help command or section.'
        exit 2
    }
    show-help $selected_command $ids
}

def run-operation [options: record] {
    if $options.format == human {
        try { start-report } catch {|err|
            show-problem Dropcheck.InvalidArguments 'Could not load presentation configuration.' --details $err.msg
            exit 2
        }
    }
    let stages = if $options.command == verify and $options.format == human { begin-verification $options.compact }
    let parsed = (try {
        {manifest: (load-manifest $options.manifest), error: null}
    } catch {|err|
        {manifest: null, error: $err.msg}
    })
    if $parsed.error != null {
        if $stages != null { discard-verification $stages }
        if $options.format == human { r3cli stop-session }
        show-problem Dropcheck.InvalidManifest $parsed.error
        exit 2
    }

    let manifest = $parsed.manifest
    let operation = $options.command
    let rows = if $operation == inspect {
        $manifest.files | each {|file| declared-file $file }
    } else if $options.format == human {
        verify-live $manifest $options.compact $options.pace $stages
    } else {
        $manifest.files | each {|file| verify-file $manifest.root $file }
    }
    let has_issues = ($rows | any {|row| $row.code != null })

    match $options.format {
        human => { show-report $manifest $rows $operation }
        presentation => { print (export-report $manifest $rows $operation) }
        data => { print (export-result $manifest $rows $operation) }
    }
    if $has_issues { exit 1 }
}

def --wrapped main [...arguments: string] {
    let command = ($arguments | first)
    match $command {
        null => { show-help null [] }
        '--help' | '-h' if ($arguments | length) == 1 => { show-help null [] }
        help => { help-command ($arguments | skip 1) }
        explain if ($arguments | length) == 2 => {
            if not (show-explanation $arguments.1) {
                show-problem Dropcheck.UnknownDiagnostic $"Unknown diagnostic: ($arguments.1)."
                exit 2
            }
        }
        inspect | verify => {
            let options = (try { parse-operation $arguments } catch {|err|
                show-problem Dropcheck.InvalidArguments $err.msg
                exit 2
            })
            run-operation $options
        }
        _ => {
            show-problem Dropcheck.InvalidArguments 'Expected inspect, verify, help or explain.'
            exit 2
        }
    }
}
