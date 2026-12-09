# Record-based constructors for the R3CLI presentation plugin.
# The plugin resolves authored captures when a component is shown or exported.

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

    $value
}

def parts [values: list<any>]: nothing -> list<record> {
    $values | each {|value| as-component $value }
}

# Capture session preferences in the caller's Nushell context.
export def 'r3cli output-configuration' [
    --path: string
    --from-environment
    --terminal-background: string
]: nothing -> record {
    if $path != null and $from_environment {
        error make {msg: 'Choose a configuration path or --from-environment.'}
    }
    if $path != null and ($path | str trim | is-empty) {
        error make {msg: 'A configuration path cannot be blank.'}
    }
    if $terminal_background != null and $terminal_background !~ '^#[0-9A-Fa-f]{6}$' {
        error make {msg: 'A terminal background must be an RGB colour in #RRGGBB form.'}
    }
    let selected = if $from_environment { $env.R3CLI_CONFIG? } else { $path }
    let absolute = if $selected != null and not ($selected | str trim | is-empty) {
        $selected | path expand
    }
    {_r3cliOutputConfiguration: true, path: $absolute, terminalBackground: $terminal_background}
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

def is-inline [value: any]: nothing -> bool {
    if not (is-record $value) { return false }
    ($value.kind? | default '') in [
        text subtext colored-text command tab-leader spinner inline
        option-name argument-name syntax-sequence optional repeated alternatives
    ]
}

export def 'r3cli inline' [...items: any]: nothing -> record {
    let children = (parts $items)
    if ($children | any {|item| not (is-inline $item) }) {
        error make {msg: 'Expected an inline component or a string.'}
    }
    {kind: inline, items: $children}
}

export def 'r3cli line' [...items: any, --alignment: string]: nothing -> record {
    let children = (parts $items)
    if ($children | any {|item| not (is-inline $item) }) {
        error make {msg: 'A line accepts inline components and strings.'}
    }
    if $alignment != null and $alignment not-in [left center right justify] {
        error make {msg: 'Choose left, center, right or justify for line alignment.'}
    }
    component line {items: $children, alignment: $alignment}
}

export def 'r3cli view' [...children: any, --mount]: nothing -> record {
    let view = {kind: view, children: (parts $children)}
    if $mount { $view | insert _r3cliMount (random uuid) } else { $view }
}

def binding [kind: string, state: record, projection: closure]: nothing -> record {
    {kind: $kind, _r3cliState: $state, _r3cliProjection: $projection}
}

export def 'r3cli bound-text' [state: record, project: closure, --alignment: string]: nothing -> record {
    binding text $state {|value| r3cli text (do $project $value) --alignment $alignment }
}

export def 'r3cli bound-subtext' [state: record, project: closure, --alignment: string]: nothing -> record {
    binding subtext $state {|value| r3cli subtext (do $project $value) --alignment $alignment }
}

export def 'r3cli bound-colored-text' [
    state: record, project: closure, --colour: string, --token: string, --alignment: string
]: nothing -> record {
    binding colored-text $state {|value|
        r3cli colored-text (do $project $value) --colour $colour --token $token --alignment $alignment
    }
}

export def 'r3cli bound-field' [
    label: string, state: record, project: closure, separator?: record
]: nothing -> record {
    binding field $state {|value| r3cli field $label (do $project $value) $separator }
}

export def 'r3cli bound-view' [state: record, build: closure]: nothing -> record {
    binding view $state {|value|
        let content = (do $build $value)
        let type = ($content | describe)
        if $content == null {
            r3cli view
        } else if ($type | str starts-with list) or ($type | str starts-with table) {
            r3cli view ...$content
        } else {
            r3cli view $content
        }
    }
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

def check-pattern [symbol: any] {
    if $symbol != null and ($symbol == '' or $symbol =~ '^\s|[\p{Cc}\p{Zl}\p{Zp}]') {
        error make {msg: 'A symbol must be a nonempty printable pattern on one line.'}
    }
}

export def 'r3cli separator' [symbol?: string]: nothing -> record {
    check-pattern $symbol
    component separator {symbol: $symbol}
}

export def 'r3cli tab-leader' [width: int, symbol?: string]: nothing -> record {
    check-pattern $symbol
    if $width < 0 { error make {msg: 'A tab leader width cannot be negative.'} }
    component tab-leader {width: $width, symbol: $symbol}
}

export def 'r3cli field' [label: string, value: any, separator?: record]: nothing -> record {
    component field {label: $label, separator: $separator} | insert _r3cliField $value
}

export def 'r3cli section' [title: string, ...children: any, --count: int]: nothing -> record {
    component section {title: $title, children: (parts $children), count: $count}
}

export def 'r3cli banner' [title: string, --symbol: string]: nothing -> record {
    check-pattern $symbol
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
    --selector: closure
    --presentation: closure
    --alignment: string
]: nothing -> record {
    if ([$field $index $selector] | where {|value| $value != null } | length) != 1 {
        error make {msg: 'Choose exactly one of --field, --index and --selector.'}
    }
    if ($header | str trim | is-empty) or ($index != null and $index < 0) {
        error make {msg: 'A column needs a header and a nonnegative index when indexed.'}
    }
    component column {
        header: $header, field: $field, index: $index, selector: $selector,
        presentation: $presentation, alignment: $alignment
    } | reject kind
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

    if ($data | is-empty) {
        error make {msg: 'A table needs at least one row.'}
    }

    let cells = ($data | enumerate | each {|entry|
        $selected | enumerate | each {|position|
            let column = $position.item
            let row = $entry.item
            try {
                let field = if $column.index? != null and (is-record $row) {
                    $row | columns | get $column.index
                } else {
                    $column.field?
                }
                let value = if $column.selector? != null {
                    do $column.selector $row
                } else if $field != null {
                    if $field in ($row_schema.optional? | default []) {
                        $row | get -o $field
                    } else {
                        $row | get $field
                    }
                } else {
                    $row | get $column.index
                }
                let display = if $column.presentation? != null {
                    let rendered = (as-component (do $column.presentation $value))
                    if not (is-inline $rendered) {
                        error make {msg: 'Cell presentation must return inline content.'}
                    }
                    $rendered
                } else if (is-inline $value) { $value } else { null }
                {value: $value, field: $field, presentation: $display}
            } catch {|error|
                error make {msg: $"Cannot capture row ($entry.index + 1), column ($position.index + 1) '($column.header)': ($error.msg)"}
            }
        }
    })
    let descriptors = ($selected | each {|column| $column | reject -o selector presentation})
    {
        mode: construct
        component: (component table {columns: $descriptors, rows: $data, rowSchema: $row_schema})
        _r3cliCells: $cells
    }
}

export def 'r3cli tree-node' [
    line: any
    ...children: record
    --data: record = {}
    --max-children: int
]: nothing -> record {
    if $max_children != null and ($max_children < 0 or ($children | length) > $max_children) {
        error make {msg: 'A tree node exceeds its child limit or has a negative limit.'}
    }
    let label = if (is-record $line) and ($line.kind? == 'line') {
        $line
    } else {
        r3cli line $line
    }
    {line: $label, children: $children, data: $data, _r3cliTreeNode: true}
}

def project-tree-node [source: any, data: closure, children: closure, presentation: closure, ancestors: list<any>]: nothing -> record {
    if $source in $ancestors {
        error make {msg: 'A tree cannot contain a recurring ancestor.'}
    }
    let fields = (do $data $source)
    if not (is-record $fields) {
        error make {msg: 'A tree data selector must return a record.'}
    }
    let line = (do $presentation $source)
    let nodes = (do $children $source)
    let descendants = ($nodes | each {|child| project-tree-node $child $data $children $presentation ($ancestors | append [$source]) })
    r3cli tree-node $line ...$descendants --data $fields
}

export def 'r3cli tree-from' [
    source: any
    --data: closure
    --children: closure
    --presentation: closure
]: nothing -> record {
    if $data == null or $children == null or $presentation == null {
        error make {msg: 'Supply data, children and presentation selectors.'}
    }
    r3cli tree (project-tree-node $source $data $children $presentation [])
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
    r3cli task-progress $completed $total | ignore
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

export def 'r3cli task-progress' [completed: int, total?: int, --unit: string]: nothing -> record {
    if $completed < 0 or ($total != null and $total < $completed) {
        error make {msg: 'Task progress requires nonnegative counts and a completed count within any known total.'}
    }
    component progress {completed: $completed, total: $total, unit: $unit} | reject kind
}

export def 'r3cli progress-display' [
    title: string
    completed?: int
    total?: int
    --progress: record
    --unit: string
    --state: string = running
    --detail: string
    --spinner: record
    --diagnostic: record
]: nothing -> record {
    if $progress != null and ($completed != null or $total != null or $unit != null) {
        error make {msg: 'Supply a progress value or its counts and unit.'}
    }
    let counts = if $progress != null {
        $progress
    } else if $completed != null and $total != null {
        r3cli task-progress $completed $total --unit $unit
    } else {
        error make {msg: 'Determinate progress needs completed and total counts.'}
    }
    if $counts.total? == null or $counts.completed? == null {
        error make {msg: 'Determinate progress needs completed and total counts.'}
    }
    if $counts.completed < 0 or $counts.total < $counts.completed {
        error make {msg: 'Progress requires nonnegative counts and a completed count within the total.'}
    }
    component progress-display {
        title: $title, progress: $counts, state: $state, detail: $detail, spinner: $spinner, diagnostic: $diagnostic
    }
}

export def 'r3cli stages-display' [title: string, ...stages: record]: nothing -> record {
    let views = $stages | each {|stage| if $stage.kind? == view { $stage } else { r3cli view $stage } }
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
    if ($id | str trim | is-empty) or $id =~ '[\r\n\x{0085}\p{Zl}\p{Zp}]' or ($count != null and $count < 0) {
        error make {msg: 'A help section needs a nonblank single-line identifier and a nonnegative count.'}
    }
    component help-section {id: $id, title: $title, count: $count, children: (parts $children)}
}

export def 'r3cli help' [...sections: record, --description: string]: nothing -> record {
    if ($sections | any {|section| $section.kind? != 'help-section' }) {
        error make {msg: 'A help page accepts only help sections.'}
    }
    if ($sections | get -o id | default [] | uniq | length) != ($sections | length) {
        error make {msg: 'Help sections must have unique identifiers.'}
    }
    component help {sections: $sections, description: $description}
}

const HELP_TITLES = {
    usage: Usage, subcommands: Subcommands, parameters: Parameters, options: Options
    examples: Examples, io: 'Input/output', notes: Notes
}

export def 'r3cli help-select-sections' [help: record, ...ids: string]: nothing -> record {
    let original = ($help._r3cliHelpOriginal? | default $help)
    if ($ids | is-empty) { return $original }
    let available = ($original.sections | each {|section| $section.id})
    let unknown = ($ids | where {|id| $id not-in $available })
    if not ($unknown | is-empty) {
        error make {msg: $"Unknown help section '($unknown | first)'. Available: ($available | str join ', ')."}
    }
    $original | reject -o description _r3cliHelpAnchors
    | update sections ($original.sections | where {|section| $section.id in $ids })
    | insert _r3cliHelpOriginal $original
}

export def 'r3cli help-configure' [help: record, configure: closure]: nothing -> record {
    let original = ($help._r3cliHelpOriginal? | default $help)
    let configured = (do $configure $original)
    if not (is-record $configured) or $configured.kind? != 'help' {
        error make {msg: 'A help configuration must return an R3CLI help page.'}
    }
    let page = ($configured | reject -o _r3cliHelpAnchors)
    if $help._r3cliHelpOriginal? == null { return $page }
    r3cli help-select-sections $page ...($help.sections | get id)
}

def help-section-rank [id: string]: nothing -> int {
    $HELP_TITLES | columns | enumerate | where item == $id | get -o 0.index | default (-1)
}

export def 'r3cli help-add-content' [help: record, id: string, ...content: any]: nothing -> record {
    let rank = (help-section-rank $id)
    let sections = $help.sections
    let at = ($sections | enumerate | where {|entry| $entry.item.id == $id } | get -o 0.index)
    if $at == null and $rank < 0 {
        error make {msg: $"Unknown help section '($id)'."}
    }
    if ($content | is-empty) { return $help }
    if $at != null {
        let section = ($sections | get $at)
        let updated = ($section | update children ($section.children ++ (parts $content)))
        return ($help | upsert sections ($sections | update $at $updated))
    }
    let position = ($sections | enumerate | where {|entry| (help-section-rank $entry.item.id) > $rank }
        | get -o 0.index | default ($sections | length))
    let section = (r3cli help-section $id ($HELP_TITLES | get $id) ...$content)
    $help | upsert sections (($sections | take $position) ++ [$section] ++ ($sections | skip $position))
}

export def 'r3cli help-add-section' [help: record, section: record, --after: string]: nothing -> record {
    if $section.kind? != 'help-section' {
        error make {msg: 'Expected an R3CLI help section.'}
    }
    let sections = $help.sections
    if ($sections | any {|candidate| $candidate.id == $section.id }) {
        error make {msg: $"Duplicate help section '($section.id)'."}
    }
    if $after == null {
        return ($help | upsert sections ($sections ++ [$section]))
    }
    let tails = ($help._r3cliHelpAnchors? | default [])
    mut anchor = $after
    loop {
        let tail = ($tails | where after == $anchor | get -o 0.tail)
        if $tail == null { break }
        $anchor = $tail
    }
    let at = ($sections | enumerate | where {|entry| $entry.item.id == $anchor } | get -o 0.index)
    if $at == null {
        error make {msg: $"Unknown help section '($after)'."}
    }
    let position = ($at + 1)
    $help
    | upsert sections (($sections | take $position) ++ [$section] ++ ($sections | skip $position))
    | upsert _r3cliHelpAnchors (($tails | where after != $after) ++ [{after: $after, tail: $section.id}])
}

# Express semantic values that do not have a native Nushell value.
# Native filesize, duration, datetime and binary are automatically encoded by the plugin.
export def 'r3cli semantic-value' [type: string, value: any]: nothing -> record {
    let representation = ($value | describe)
    let wire = match $type {
        bytesize | duration => ($value | into int)
        percentage | transfer-rate => {
            if $representation in [int float] { $value | to json --raw } else { display-text $value }
        }
        binary => {
            if $representation == 'binary' { $value | encode base64 } else { display-text $value }
        }
        timestamp => {
            if $representation == 'datetime' { $value | format date '%+' } else { display-text $value }
        }
        _ => (display-text $value)
    }
    {'$type': $type, value: $wire, _r3cliSemantic: true}
}
