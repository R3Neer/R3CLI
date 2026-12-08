# Record-based constructors for the R3CLI presentation plugin.
# Load the plugin before this module so nested Table normalization can resolve it.

def is-record [value: any]: nothing -> bool {
    ($value | describe) | str starts-with 'record'
}

def display-text [value: any]: nothing -> string {
    match ($value | describe) {
        'string' => $value
        'nothing' => 'null'
        _ => (try { $value | into string } catch { $value | to nuon })
    }
}

def component [kind: string, fields: record = {}]: nothing -> record {
    let optional = ($fields | transpose name value | where value != null)
    if ($optional | is-empty) {
        {kind: $kind}
    } else {
        $optional | transpose --header-row --as-record | insert kind $kind
    }
}

def as-component [value: any]: nothing -> record {
    if ($value | describe) == 'string' {
        return (r3cli text $value)
    }
    if not (is-record $value) {
        error make {msg: 'Expected an R3CLI component or a string.'}
    }

    match ($value.mode? | default '') {
        'description' => $value.document.component
        'construct' => ($value | r3cli to-json | from json | get component)
        _ => {
            if ($value.version? != null) {
                $value.component
            } else {
                $value
            }
        }
    }
}

def parts [values: list<any>]: nothing -> list<record> {
    $values | each {|value| as-component $value }
}

# Construct plain text from a display value.
export def 'r3cli text' [value: any, --alignment: string]: nothing -> record {
    component text {text: (display-text $value), alignment: $alignment}
}

export def 'r3cli subtext' [value: any, --alignment: string]: nothing -> record {
    component subtext {text: (display-text $value), alignment: $alignment}
}

# Construct text using a literal colour, a named token, or the surrounding colour.
export def 'r3cli colored-text' [
    value: any
    --colour: string
    --token: string
    --alignment: string
]: nothing -> record {
    if ($colour != null) and ($token != null) {
        error make {msg: 'Choose either --colour or --token.'}
    }

    let choice = if $colour != null {
        {mode: literal, value: $colour}
    } else if $token != null {
        {mode: token, name: $token}
    } else {
        {mode: inherit}
    }

    component colored-text {text: (display-text $value), colour: $choice, alignment: $alignment}
}

export def 'r3cli info' [body: any]: nothing -> record {
    component info {body: (as-component $body)}
}

export def 'r3cli success' [body: any]: nothing -> record {
    component success {body: (as-component $body)}
}

export def 'r3cli failure' [body: any]: nothing -> record {
    component failure {body: (as-component $body)}
}

export def 'r3cli warning' [body: any]: nothing -> record {
    component warning {body: (as-component $body)}
}

export def 'r3cli activity' [body: any]: nothing -> record {
    component activity {body: (as-component $body)}
}

export def 'r3cli colored-info' [value: any]: nothing -> record {
    r3cli info (r3cli colored-text $value)
}

export def 'r3cli colored-success' [value: any]: nothing -> record {
    r3cli success (r3cli colored-text $value)
}

export def 'r3cli colored-failure' [value: any]: nothing -> record {
    r3cli failure (r3cli colored-text $value)
}

export def 'r3cli colored-warning' [value: any]: nothing -> record {
    r3cli warning (r3cli colored-text $value)
}

export def 'r3cli colored-activity' [value: any]: nothing -> record {
    r3cli activity (r3cli colored-text $value)
}

export def 'r3cli line' [...items: any, --alignment: string]: nothing -> record {
    component line {items: (parts $items), alignment: $alignment}
}

export def 'r3cli view' [...children: any]: nothing -> record {
    {kind: view, children: (parts $children)}
}

export def 'r3cli title' [text: string]: nothing -> record {
    {kind: title, text: $text}
}

export def 'r3cli command' [text: string]: nothing -> record {
    {kind: command, text: $text}
}

export def 'r3cli blank-line' []: nothing -> record {
    {kind: blank-line}
}

export def 'r3cli separator' [symbol?: string]: nothing -> record {
    component separator {symbol: $symbol}
}

export def 'r3cli tab-leader' [width: int, symbol?: string]: nothing -> record {
    component tab-leader {width: $width, symbol: $symbol}
}

export def 'r3cli field' [label: string, value: any, separator?: record]: nothing -> record {
    component field {label: $label, text: (display-text $value), separator: $separator}
}

export def 'r3cli section' [title: string, ...children: any, --count: int]: nothing -> record {
    component section {title: $title, children: (parts $children), count: $count}
}

export def 'r3cli banner' [title: string, --symbol: string]: nothing -> record {
    component banner {title: $title, symbol: $symbol}
}

export def 'r3cli literal-block' [content: string]: nothing -> record {
    {kind: literal-block, content: $content}
}

export def 'r3cli diagnostic' [
    level: string
    code: string
    message: string
    --details: string
    --recovery: any
]: nothing -> record {
    component diagnostic {
        level: $level
        code: $code
        message: $message
        details: $details
        recovery: (if $recovery != null { as-component $recovery })
    }
}

# A column selects a field from record rows or an index from list rows.
export def 'r3cli column' [
    header: string
    --field: string
    --index: int
    --alignment: string
]: nothing -> record {
    if ($field != null) == ($index != null) {
        error make {msg: 'Choose exactly one of --field and --index.'}
    }
    component column {header: $header, field: $field, index: $index, alignment: $alignment} | reject kind
}

# Construct a table from piped or positional rows. Omit columns to use record field names.
export def 'r3cli table' [
    columns?: list<any>
    rows?: list<any>
    --row-schema: any
]: [nothing -> record, list<any> -> record, table -> record] {
    let pipeline = $in
    let data = $rows | default $pipeline | default []
    let first = $data | get -o 0
    let records = is-record $first
    let chosen = if $columns != null {
        $columns
    } else if $records {
        $first | columns
    } else {
        error make {msg: 'Supply columns when rows are not records.'}
    }

    let selected = $chosen | enumerate | each {|entry|
        let column = $entry.item
        if ($column | describe) != 'string' {
            $column
        } else if $records {
            r3cli column $column --field $column
        } else {
            r3cli column $column --index $entry.index
        }
    }

    {
        mode: construct
        component: (component table {columns: $selected, rows: $data, rowSchema: $row_schema})
    }
}

export def 'r3cli tree-node' [line: any, ...children: record]: nothing -> record {
    let label = if (is-record $line) and ($line.kind? == 'line') {
        $line
    } else {
        r3cli line $line
    }
    {line: $label, children: $children}
}

export def 'r3cli tree' [root: record]: nothing -> record {
    {kind: tree, root: $root}
}

export def 'r3cli spinner' [
    --interval-ms: int
    --index: int
    --frames: list<string>
]: nothing -> record {
    if ($interval_ms != null) and ($index != null) {
        error make {msg: 'Choose either --interval-ms or --index.'}
    }
    let source = if $index != null {
        {kind: selected, index: $index}
    } else {
        {kind: timed, intervalMs: ($interval_ms | default 100)}
    }
    component spinner {source: $source, frames: $frames}
}

export def 'r3cli progress-bar' [completed: int, total: int]: nothing -> record {
    {kind: progress-bar, completed: $completed, total: $total}
}

export def 'r3cli activity-display' [
    title: string
    --state: string = running
    --detail: string
    --spinner: record
    --diagnostic: record
]: nothing -> record {
    component activity-display {
        title: $title, state: $state, detail: $detail, spinner: $spinner, diagnostic: $diagnostic
    }
}

export def 'r3cli progress-display' [
    title: string
    completed: int
    total: int
    --unit: string
    --state: string = running
    --detail: string
    --spinner: record
    --diagnostic: record
]: nothing -> record {
    let progress = component progress {completed: $completed, total: $total, unit: $unit} | reject kind
    component progress-display {
        title: $title, progress: $progress, state: $state, detail: $detail, spinner: $spinner, diagnostic: $diagnostic
    }
}

export def 'r3cli stages-display' [title: string, ...stages: record]: nothing -> record {
    let views = $stages | each {|stage| r3cli view $stage }
    {kind: stages-display, title: $title, stages: $views}
}

export def 'r3cli option-name' [name: string]: nothing -> record {
    {kind: option-name, name: $name}
}

export def 'r3cli argument-name' [name: string]: nothing -> record {
    {kind: argument-name, name: $name}
}

export def 'r3cli syntax-sequence' [...items: any]: nothing -> record {
    {kind: syntax-sequence, items: (parts $items)}
}

export def 'r3cli optional' [item: any]: nothing -> record {
    {kind: optional, item: (as-component $item)}
}

export def 'r3cli repeated' [item: any]: nothing -> record {
    {kind: repeated, item: (as-component $item)}
}

export def 'r3cli alternatives' [...items: any]: nothing -> record {
    {kind: alternatives, items: (parts $items)}
}

export def 'r3cli help-section' [id: string, title: string, ...children: any, --count: int]: nothing -> record {
    component help-section {id: $id, title: $title, count: $count, children: (parts $children)}
}

export def 'r3cli help' [...sections: record, --description: string]: nothing -> record {
    component help {sections: $sections, description: $description}
}

# Express semantic values that do not have a native Nushell value.
# Native filesize, duration, datetime and binary are automatically encoded by the plugin.
export def 'r3cli semantic-value' [type: string, value: any]: nothing -> record {
    let wire = if $type in [bytesize duration] { $value } else { display-text $value }
    {'$type': $type, value: $wire}
}
