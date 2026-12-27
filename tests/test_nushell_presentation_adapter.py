"""Black-box test for the Nushell presentation plugin's implicit session.

Set R3CLI_NU_PLUGIN and R3CLI_BRIDGE_DLL, or pass --plugin and --bridge.
Use --nu and --dotnet to select their executables. The test only uses an
explicit plugin registry and config home in a temporary directory.
"""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from time import monotonic, sleep
import unittest


ROOT = Path(__file__).resolve().parents[1]
TIMEOUT = 35
PRESENTATION_MODULE = ROOT / "nushell" / "r3cli" / "presentation.nu"

NUSHELL_SESSION = r"""
plugin use r3cli

$env.config.plugin_gc = {default: {enabled: true, stop_after: 50ms}, plugins: {}}

def require [ok: bool, message: string] {
    if not $ok {
        error make {msg: $message}
    }
}

def warning [text: string] {
    {kind: warning, body: {kind: text, text: $text}}
}

def plugin-process [] {
    plugin list | where name == r3cli | get 0.pid
}

def bridge-children [parent: int] {
    ps | where ppid == $parent | get pid
}

require ($nu.plugin-path == ($env.R3CLI_TEST_REGISTRY | path expand)) 'The test used the wrong registry'
let view = (warning 'Nushell warning for pack with spaces' | r3cli show)
require ($view | describe | str starts-with 'record') 'Show must return a native record handle'

let plugin_pid = (plugin-process)
let children = (bridge-children $plugin_pid)
require (($children | length) == 1) 'Expected exactly one bridge for the first Show'
let bridge_pid = ($children | first)

sleep 350ms
require ((plugin-process) == $plugin_pid) 'Plugin collection invalidated an active session'
let updated = (warning 'Nushell replacement after idle wait' | r3cli update $view)
require ($updated == $view) 'Update must return the original handle'
require ((bridge-children $plugin_pid) == [$bridge_pid]) 'Update unexpectedly opened another bridge'

let rejected = (try {
    {
        mode: construct
        component: {
            kind: table
            columns: [{header: 'Do not write invalid table', field: missing}]
            rows: [{name: demo}]
        }
    } | r3cli show | ignore
    false
} catch {
    true
})
require $rejected 'An invalid table must be rejected'

sleep 350ms
require ((plugin-process) == $plugin_pid) 'The plugin did not survive an invalid operation'
let recovered = (warning 'Nushell session recovered' | r3cli update $view)
require ($recovered == $view) 'The original view was lost after an error'
require ((bridge-children $plugin_pid) == [$bridge_pid]) 'Recovery did not reuse the original bridge'

r3cli close $view | ignore
let closed_rejected = (try {
    warning 'Nushell rejected closed update' | r3cli update $view | ignore
    false
} catch {
    true
})
require $closed_rejected 'A closed view accepted an update'
r3cli remove $view | ignore
r3cli remove $view | ignore

let later = (warning 'Nushell new group after remove' | r3cli show)
require ($later != $view) 'A new Show must return a distinct handle'
require ((bridge-children $plugin_pid) == [$bridge_pid]) 'Close of a view closed its session'

{adapter: nushell, status: ok, plugin_pid: $plugin_pid, bridge_pid: $bridge_pid} | to json --raw
"""


NUSHELL_NATIVE_TABLE = r"""
plugin use r3cli

def require [ok: bool, message: string] {
    if not $ok {
        error make {msg: $message}
    }
}

let rows = (open --raw $env.R3CLI_TEST_RESULT | r3cli from-json-result)
let selected_rows = ($rows | where size > 1024b)
require (($selected_rows | length) == 1) 'The native filesize filter did not pick the expected row'
let item = ($selected_rows | first)
require ($item.name == 'chosen pack entry.jar') 'The native row lost its original name'
require (($item.size | describe) == 'filesize' and $item.size == 2048b) 'ByteSize did not become a native filesize'
require (($item.duration | describe) == 'duration' and $item.duration == 101ns) 'Duration did not retain 101 ns'
require (($item.timestamp | describe) == 'datetime') 'Timestamp did not become a native datetime'
require (($item.timestamp | format date '%Y-%m-%dT%H:%M:%S%:z') == '2026-12-08T14:30:00+01:30') 'Timestamp lost its local time or offset'
require (($item.binary | describe) == 'binary' and $item.binary == 0x[00 01 ff]) 'Binary did not retain the exact bytes'
require (($item.ratio | describe) == 'string' and $item.ratio == '0.725000000000000000001') 'Percentage must retain the exact decimal string'
require (($item.rate | describe) == 'string' and $item.rate == '1234.000000000000000001') 'Transfer rate must retain the exact decimal string'
require (($item.release | describe) == 'string' and $item.release == '5.0.0-rc.2+build.7') 'SemVer must retain its exact string'
require (($item.day | describe) == 'string' and $item.day == '2026-12-08') 'Calendar date must retain exact date text'
require (($item.clock | describe) == 'string' and $item.clock == '09:30:15.1234567') 'Time of day must retain all fractional digits'

let columns = [(r3cli column 'File' --field name) (r3cli column 'Size' --field size)]
let display = ($selected_rows | r3cli table $columns)
let json = ($display | r3cli to-json)
require (($json | describe) == 'string') 'to-json did not return a JSON string'
let doc = ($json | from json)
require ($doc.version == 1 and $doc.component.kind == 'table') 'Invalid presentation document'
require (($doc.component.rows | length) == 1) 'Only the filtered row belongs in presentation'
require ($doc.component.rows.0.0.text == 'chosen pack entry.jar' and $doc.component.rows.0.1.text == '2 KiB') 'The presentation document lost its selected row or formatted ByteSize'

r3cli warning (r3cli text 'Selected native file') | r3cli show | ignore
$display | r3cli show | ignore
let plugin_pid = (plugin list | where name == r3cli | get 0.pid)
let bridge_pid = (ps | where ppid == $plugin_pid | get pid | first)
{adapter: nushell, projection: native-table, name: $item.name, plugin_pid: $plugin_pid, bridge_pid: $bridge_pid} | to json --raw
"""

NUSHELL_NATIVE_TREE = r"""
plugin use r3cli

def require [ok: bool, message: string] {
    if not $ok {
        error make {msg: $message}
    }
}

let root = (r3cli from-json-result (open --raw $env.R3CLI_TEST_TREE))
require ($root.data.children == 'application children field') 'The application children field must stay separate'
let selected = ($root.children | where {|entry| $entry.data.name == 'Kept leaf'} | first)
require (($selected.children | length) == 0) 'A leaf must retain its empty children list'
let branch = (r3cli tree-node (r3cli line (r3cli text $selected.data.name)))
let display = (r3cli tree (r3cli tree-node (r3cli line (r3cli text $root.data.name)) $branch))
let json = (r3cli to-json $display)
require (($json | describe) == 'string') 'Tree to-json did not return a JSON string'
let doc = ($json | from json)
require ($doc.version == 1 and $doc.component.kind == 'tree') 'Invalid tree presentation document'
require (($doc.component.root.children | length) == 1) 'Only the selected branch belongs in presentation'

let reference = {version: 1, schema: 'urn:r3cli-test:bytes:v1', data: 4096}
let known = {'urn:r3cli-test:bytes:v1': {type: bytesize}}
let size = ($reference | r3cli from-json-result --schemas $known)
require (($size | describe) == 'filesize' and $size == 4096b) 'A named schema must resolve to the native type'
let rejected = (try {
    $reference | r3cli from-json-result --schemas {'urn:r3cli-test:other:v1': {type: bytesize}} | ignore
    false
} catch {
    true
})
require $rejected 'An unknown local schema identifier must be rejected'

$display | r3cli show | ignore
let plugin_pid = (plugin list | where name == r3cli | get 0.pid)
let bridge_pid = (ps | where ppid == $plugin_pid | get pid | first)
{adapter: nushell, projection: native-tree, selected: $selected.data.name, plugin_pid: $plugin_pid, bridge_pid: $bridge_pid} | to json --raw
"""


def _native_table_fixture():
    entries = {
        "name": ("string", "chosen pack entry.jar"),
        "size": ("bytesize", 2048),
        "duration": ("duration", 101),
        "timestamp": ("timestamp", "2026-12-08T14:30:00+01:30"),
        "binary": ("binary", "AAH/"),
        "ratio": ("percentage", "0.725000000000000000001"),
        "rate": ("transfer-rate", "1234.000000000000000001"),
        "release": ("semver", "5.0.0-rc.2+build.7"),
        "day": ("calendar-date", "2026-12-08"),
        "clock": ("time-of-day", "09:30:15.1234567"),
    }
    selected = {name: value for name, (_, value) in entries.items()}
    lower = {**selected, "name": "unselected smaller entry.jar", "size": 512}
    return {
        "version": 1,
        "schema": {"type": "sequence", "items": {"type": "record", "fields": {
            name: {"type": kind} for name, (kind, _) in entries.items()
        }}},
        "data": [lower, selected],
    }


def _native_tree_fixture():
    return {
        "version": 1,
        "data": {
            "data": {"name": "Selected tree root", "children": "application children field"},
            "children": [
                {"data": {"name": "Excluded leaf"}, "children": []},
                {"data": {"name": "Kept leaf"}, "children": []},
            ],
        },
    }


NUSHELL_CAPTURE = r"""
plugin use r3cli

let columns = [
    (r3cli column Number --field number)
    (r3cli column Label --selector {|row| $row.name } --presentation {|name|
        r3cli inline $name (r3cli subtext ' (custom)')
    })
    (r3cli column Size --field size)
]
let source = [
    {name: demo, number: 2, size: 2048, hidden: true}
    {name: other, number: 100, size: 1024, hidden: false}
]
let table = (r3cli table $columns $source --row-schema {fields: {size: {type: bytesize}}})
let nested = (r3cli section Inventory $table)
let visual = ($nested | r3cli to-json | from json)
if $visual.component.children.0.rows.0.1.kind != inline {
    error make {msg: 'A custom inline cell lost its component identity.'}
}
let captured = ($table | r3cli to-json-table-result | r3cli from-json-result)
if $captured.0.size != 2KiB or not $captured.0.hidden {
    error make {msg: 'Table result lost the typed size or hidden field.'}
}

let direct = (r3cli table [Name] [[(r3cli subtext 'Direct cell')]])
let direct_visual = ($direct | r3cli to-json | from json)
if $direct_visual.component.rows.0.0.kind != subtext {
    error make {msg: 'An authored cell was treated as a plain record.'}
}
$table | r3cli show | ignore
(r3cli view $table) | r3cli show | ignore

let original = {
    name: root, size: 4KiB,
    children: [{name: leaf, size: 2KiB, children: []} {name: other, size: 2KiB, children: []}]
}
let tree = (r3cli tree-from $original
    --data {|entry| {name: $entry.name, size: $entry.size}}
    --children {|entry| $entry.children}
    --presentation {|entry| r3cli line 'Label: ' $entry.name})
let tree_projection = ($tree | r3cli to-json-tree-result | r3cli from-json-result)
if $tree_projection.children.0.data.name != leaf or $tree_projection.children.0.data.size != 2KiB {
    error make {msg: 'Tree result did not retain original values and order.'}
}
let tree_visual = ($tree | r3cli to-json | from json)
if ($tree_visual.component.root.children.0.line.items.1.text != leaf or
    ('data' in ($tree_visual.component.root | columns))) {
    error make {msg: 'Tree presentation did not keep its separate wire shape.'}
}
let field = (r3cli field Size 2048B | r3cli to-json | from json)
let ratio = (r3cli field Ratio (r3cli semantic-value percentage 0.125) | r3cli to-json | from json)
if $field.component.text != '2 KiB' or $ratio.component.text != '12.5 %' {
    error make {msg: 'Expected core semantic formatting.'}
}
let schema = {type: record, fields: {size: {type: bytesize}}}
let json = ({size: 2KiB, ratio: (r3cli semantic-value percentage 0.125)}
    | r3cli to-json-result --schema $schema --schema-id 'urn:audit:size')
let preserved = ($json | r3cli from-json-result --schemas {'urn:audit:size': $schema} --preserve-types)
if ($preserved.size | get '$type') != bytesize or $preserved.ratio.value != '0.125' {
    error make {msg: 'Preserving semantic types lost a logical tag.'}
}
let help = (r3cli help (r3cli help-section usage Usage initial) --description Page)
let configured = (r3cli help-configure $help {|page|
    let page = (r3cli help-add-content $page options '--sample')
    let page = (r3cli help-add-section $page (r3cli help-section first First) --after usage)
    r3cli help-add-section $page (r3cli help-section second Second) --after usage
})
let selected = (r3cli help-select-sections $configured second first options second | r3cli to-json | from json)
if (($selected.component.sections | get id) != [first second options] or
    ('description' in ($selected.component | columns))) {
    error make {msg: 'Help selection must keep page order and suppress the introductory description.'}
}
let progress = (r3cli progress-display Copy --progress (r3cli task-progress 2 3 --unit files)
    | r3cli to-json | from json)
if $progress.component.progress.total != 3 or $progress.component.progress.unit != files {
    error make {msg: 'The progress display did not reuse the progress value.'}
}
{adapter: nushell, capture: ok} | to json -r
"""


NUSHELL_MOUNTS = r"""
plugin use r3cli

let child = (r3cli view --mount 'Original child')
let untouched = (r3cli view --mount 'Untouched sibling')
let parent = (r3cli show --output stdout (r3cli section 'Mounted section' $child $untouched))
let handle = (r3cli mounted-view $child)
let replaced = ('Child updated independently' | r3cli update $handle)
if $replaced != $handle {
    error make {msg: 'Updating a mount must keep its handle.'}
}
r3cli section 'Parent updated' $child $untouched | r3cli update $parent | ignore
if (r3cli mounted-view $child) != $handle {
    error make {msg: 'Reusing a mounted child must retain its handle.'}
}
r3cli remove $handle
let removed = (try { 'Invalid update' | r3cli update $handle; false } catch { true })
if not $removed {
    error make {msg: 'A removed mount accepted an update.'}
}
let sibling = (r3cli mounted-view $untouched)
'Updated sibling' | r3cli update $sibling | ignore
r3cli close $parent
let frozen = (try { 'Invalid update' | r3cli update $sibling; false } catch { true })
if not $frozen {
    error make {msg: 'Closing the parent must freeze its nested mounts.'}
}
let exported = ($child | r3cli to-json | from json)
if '_r3cliMount' in ($exported.component | columns) {
    error make {msg: 'Placement metadata leaked into presentation JSON.'}
}
print 'finished mounted views'
"""


NUSHELL_BINDINGS_AND_TASKS = r"""
plugin use r3cli

let state = (r3cli state {count: 1, bytes: 2kib})
let prefix = 'Bound count'
let text = (r3cli bound-text $state {|data| $"($prefix) ($data.count)" })
let hint = (r3cli bound-subtext $state {|data| $"Hint ($data.count)" })
let colored = (r3cli bound-colored-text $state {|data| $"Color ($data.count)" } --token accent.foreground)
let field = (r3cli bound-field 'Bytes' $state {|data| $data.bytes })
let content = (r3cli bound-view $state {|data|
    if $data.count == 7 { error make {msg: 'Projection cannot display seven.'} }
    [($"View count ($data.count)")]
})
let nested = (r3cli view --mount $content)
let parent = (r3cli show (r3cli line $text ' / ' $hint ' / ' $colored) $field $nested)
r3cli set-state $state {count: 2, bytes: 4kib}
let current = (r3cli get-state $state)
if $current.bytes != 4kib { error make {msg: 'Native filesize was lost from state.'} }
let snapshot = ($field | r3cli to-json | from json)
if $snapshot.component.text != '4 KiB' { error make {msg: 'Export did not capture the current state.'} }
let rejected = (try { r3cli set-state $state {count: 7, bytes: 8kib}; false } catch { true })
if (not $rejected) or ((r3cli get-state $state).count != 7) {
    error make {msg: 'An unsuccessful projection keeps the assigned state.'}
}
r3cli close (r3cli mounted-view $nested)
r3cli set-state $state {count: 7, bytes: 8kib}
r3cli update $parent $text $nested | ignore
r3cli close $parent
r3cli set-state $state {count: 9, bytes: 16kib}
r3cli release-state $state
let task = (r3cli progress-display Copy 1 4 --unit files | r3cli show)
r3cli finish-task $task failed --progress (r3cli task-progress 4 4 --unit files) --diagnostic (r3cli diagnostic error Copy.Missing 'File missing.')
let frozen = (try { r3cli finish-task $task succeeded; false } catch { true })
if not $frozen { error make {msg: 'A finished task must reject another outcome.'} }
let cancelled = (r3cli show --task (r3cli activity-display CancelTest))
r3cli finish-task $cancelled cancelled
print 'bindings and tasks completed'
"""


NUSHELL_PARITY = r"""
plugin use r3cli

def rejected [build: closure] {
    try { do $build | ignore; false } catch { true }
}
def require [ok: bool, message: string] {
    if not $ok { error make {msg: $message} }
}

let page = (r3cli help
    (r3cli help-section usage Usage initial)
    (r3cli help-section options Options '--sample')
    --description Intro)
let usage = (r3cli help-select-sections $page usage)
let restored = (r3cli help-select-sections $usage | r3cli to-json | from json | get component)
require ($restored.description == Intro and ($restored.sections | get id) == [usage options]) 'Help restoration lost the original page'
let edited = (r3cli help-configure $usage {|p| r3cli help-add-content $p options '--added'})
let selected = (r3cli help-select-sections $edited options | r3cli to-json | from json)
require ($selected.component.sections.0.children.1.text == '--added') 'Help configuration lost an unselected section'

require (rejected {|| r3cli line (r3cli blank-line)}) 'Line accepted a block'
require (rejected {|| r3cli separator "a\nb"}) 'Separator accepted a multiline pattern'
require (rejected {|| r3cli progress-bar 3 2}) 'Progress bar accepted impossible counts'
require (rejected {|| r3cli help (r3cli help-section usage Usage) (r3cli help-section usage Duplicate)}) 'Help accepted a duplicate ID'

let rows = [{name: demo}]
let schema = {fields: {name: {type: string}, size: {type: bytesize}}, optional: [size]}
let table = ($rows | r3cli table [(r3cli column Size --field size)] --row-schema $schema)
$table | r3cli to-json | ignore
let original = ($table | r3cli to-json-table-result | r3cli from-json-result)
require ($original == $rows) 'Optional table cell changed the original row'

let literal = {'$type': category, value: example}
let payload = ({literal: $literal, size: 2kib} | r3cli to-json-result)
let recovered = ($payload | r3cli from-json-result --preserve-types)
let again = ($recovered | r3cli to-json-result | r3cli from-json-result)
require ($again.literal == $literal and $again.size == 2kib) 'Nested literal or typed value failed round trip'
let state = (r3cli state 2)
let other = (r3cli state 3)
let live = (r3cli bound-text $state {|value| $value + (r3cli get-state $other) })
let liveTable = (r3cli table [Value] [[$live]])
require (rejected {|| $liveTable | r3cli to-json-table-result}) 'A structured result leaked a live binding'
require (($liveTable | r3cli to-json | from json).component.rows.0.0.text == '5') 'A projection could not read another state'

let file = ($env.R3CLI_TEST_REGISTRY | path dirname | path join 'captured report.txt')
r3cli start-session --output-file $file --configuration (r3cli output-configuration --terminal-background '#000000')
let handle = ('Captured output' | r3cli show)
require (rejected {|| r3cli release-state $state; r3cli get-state $state}) 'State was not released'
r3cli release-state $other
r3cli stop-session
require ((open --raw $file | str contains 'Captured output')) 'File output did not close and flush'
r3cli start-session --configuration (r3cli output-configuration)
require (rejected {|| 'Invalid update' | r3cli update $handle}) 'A stale handle was accepted after restart'
r3cli stop-session
print 'Nushell parity checks passed'
"""


NUSHELL_CONCURRENT_SESSIONS = r"""
plugin use r3cli

def require [ok: bool, message: string] {
    if not $ok { error make {msg: $message} }
}

let first = (r3cli start-session --output stdout)
let state = (r3cli state 1)
let bound = (r3cli bound-text $state {|n| $"Shared state ($n)"})
let nested = (r3cli view --mount 'Mounted child')
let parent = (r3cli show $nested $bound)
let child = (r3cli mounted-view $nested)
let task = (r3cli progress-display 'First task' 0 2 | r3cli show)

let file = ($env.R3CLI_TEST_REGISTRY | path dirname | path join 'second session.txt')
let second = (r3cli start-session --output-file $file)
let parent2 = (r3cli show $nested $bound)
let child2 = (r3cli mounted-view $nested)
require ((r3cli mounted-view $nested --session $first) == $child) 'The first mount was lost'
require ($child != $child2) 'Mount identity did not include its session'
let updated = ('First child while second is open' | r3cli update $child)
require ($updated == $child) 'Update did not preserve the first handle'
'Second child' | r3cli update $child2 | ignore
'Explicit first output' | r3cli show --session $first | ignore
r3cli set-state $state 2

let failed_open = (try { r3cli start-session --output-file $file | ignore; false } catch { true })
require $failed_open 'A session unexpectedly reopened an existing file'
'Still in the second session' | r3cli show | ignore
$second | r3cli stop-session

let stale = (try { 'Invalid update' | r3cli update $parent2 | ignore; false } catch { true })
require $stale 'The second session handle stayed valid after close'
let still_bound = (try { r3cli release-state $state; false } catch { true })
require $still_bound 'Closing the second session detached the first session state'
r3cli set-state $state 3
'First child after second closed' | r3cli update $child | ignore
r3cli finish-task $task succeeded --progress (r3cli task-progress 2 2)
r3cli close $parent
r3cli release-state $state
'Restored implicit destination' | r3cli show | ignore
r3cli stop-session
print (open --raw $file | to json -r)
"""


class NushellPresentationAdapter(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        bridge = os.environ.get("R3CLI_BRIDGE_DLL")
        plugin = os.environ.get("R3CLI_NU_PLUGIN")
        if not bridge or not plugin:
            raise unittest.SkipTest("Set R3CLI_BRIDGE_DLL and R3CLI_NU_PLUGIN to run the Nushell plugin contract")
        cls.original_bridge = Path(bridge).resolve(strict=True)
        cls.original_plugin = Path(plugin).resolve(strict=True)
        cls.nu = os.environ.get("R3CLI_NU") or shutil.which("nu")
        if not cls.nu:
            raise unittest.SkipTest("Nushell is required for the native plugin contract")
        cls.dotnet = os.environ.get("R3CLI_DOTNET") or shutil.which("dotnet")
        if not cls.dotnet:
            raise unittest.SkipTest("dotnet is required for the C# presentation bridge")

    def setUp(self):
        temporary = TemporaryDirectory(prefix="r3cli isolated nushell ")
        self.addCleanup(self.cleanup_fixture, temporary)
        self.folder = Path(temporary.name).resolve()
        bridge_folder = self.folder / "bridge files with spaces"
        plugin_folder = self.folder / "plugin files with spaces"
        shutil.copytree(self.original_bridge.parent, bridge_folder)
        shutil.copytree(self.original_plugin.parent, plugin_folder)
        config_home = self.folder / "config home"
        config_home.mkdir()
        self.bridge = bridge_folder / self.original_bridge.name
        self.plugin = plugin_folder / self.original_plugin.name
        self.registry = config_home / "test plugins.msgpackz"
        self.environment = dict(os.environ)
        for setting in ("CLICOLOR_FORCE", "FORCE_COLOR", "COLORTERM", "R3CLI_CONFIG"):
            self.environment.pop(setting, None)
        dotnet_root = str(Path(self.dotnet).resolve(strict=True).parent)
        self.environment.update(
            R3CLI_BRIDGE=str(self.bridge),
            R3CLI_DOTNET=self.dotnet,
            DOTNET_ROOT=dotnet_root,
            DOTNET_ROOT_X64=dotnet_root,
            R3CLI_TEST_PLUGIN_PATH=str(self.plugin),
            R3CLI_TEST_REGISTRY=str(self.registry),
            NO_COLOR="1",
        )
        self.command = [
            self.nu, "--no-config-file", "--config-home", str(config_home),
            "--plugin-config", str(self.registry),
        ]

    @staticmethod
    def cleanup_fixture(temporary):
        # Nushell can exit just before Windows releases the plugin executable.
        deadline = monotonic() + 5
        while True:
            try:
                temporary.cleanup()
                return
            except PermissionError:
                if monotonic() >= deadline:
                    raise
                sleep(0.10)

    def run_nushell(self, *arguments):
        result = subprocess.run(
            [*self.command, *arguments], cwd=ROOT, stdin=subprocess.DEVNULL,
            capture_output=True, env=self.environment, timeout=TIMEOUT, check=False,
        )
        stdout = result.stdout.decode("utf-8")
        stderr = result.stderr.decode("utf-8")
        self.assertEqual(0, result.returncode, f"stdout: {stdout}\nstderr: {stderr}")
        return stdout, stderr

    def wait_for_exit(self, *identifiers):
        deadline = monotonic() + 5
        pending = set(identifiers)
        while pending and monotonic() < deadline:
            stdout, _ = self.run_nushell("-c", "ps | get pid | to json --raw")
            pending.intersection_update(json.loads(stdout))
            if pending:
                sleep(0.10)
        self.assertFalse(pending, f"Nushell did not reap its test processes: {pending}")

    def run_presentation_driver(self, source, *, with_module=False):
        self.run_nushell(
            "-c", "plugin add --plugin-config $env.R3CLI_TEST_REGISTRY $env.R3CLI_TEST_PLUGIN_PATH"
        )
        self.assertTrue(self.registry.is_file(), f"Registry was not created at {self.registry}")
        script = self.folder / "native presentation driver.nu"
        use = f"plugin use --plugin-config r#'{self.registry}'# r3cli"
        if with_module:
            self.assertTrue(PRESENTATION_MODULE.is_file(), f"Module not found: {PRESENTATION_MODULE}")
            use += f"\nuse r#'{PRESENTATION_MODULE}'# *"
        script.write_text(source.replace("plugin use r3cli", use, 1), encoding="utf-8")
        return self.run_nushell(str(script))

    def write_json_fixture(self, variable, name, document):
        path = self.folder / name
        path.write_text(json.dumps(document), encoding="utf-8")
        self.environment[variable] = str(path)

    def read_report_and_wait_for_exit(self, stdout):
        report = json.loads(stdout)
        plugin = report.pop("plugin_pid")
        bridge = report.pop("bridge_pid")
        self.assertIs(type(plugin), int)
        self.assertIs(type(bridge), int)
        self.assertNotEqual(plugin, bridge)
        self.wait_for_exit(plugin, bridge)
        return report

    def test_nushell_sessions_keep_their_handles_and_bindings(self):
        stdout, stderr = self.run_presentation_driver(NUSHELL_CONCURRENT_SESSIONS, with_module=True)
        *lines, captured = stdout.strip().splitlines()
        terminal = "\n".join(lines)
        contents = json.loads(captured)
        for expected in ("Shared state 2", "Shared state 3", "First child while second is open",
                         "First child after second closed", "Explicit first output", "First task 2/2",
                         "Restored implicit destination"):
            self.assertIn(expected, terminal)
        for expected in ("Shared state 2", "Second child", "Still in the second session"):
            self.assertIn(expected, contents)
        for forbidden in ("Shared state 3", "First child", "Explicit first output", "Restored implicit destination"):
            self.assertNotIn(forbidden, contents)
        self.assertNotIn("Second child", terminal)
        self.assertEqual("", stderr)

    def test_nushell_configuration_and_parity(self):
        stdout, stderr = self.run_presentation_driver(NUSHELL_PARITY, with_module=True)
        self.assertIn("Nushell parity checks passed", stdout)
        self.assertEqual("", stderr)

    def test_nushell_bindings_and_task_completion(self):
        stdout, stderr = self.run_presentation_driver(NUSHELL_BINDINGS_AND_TASKS, with_module=True)
        self.assertIn("bindings and tasks completed", stdout)
        for text in ("Bound count 1", "Bound count 2", "Hint 2", "Color 2", "View count 2", "Bound count 7",
                     "Copy 4/4 files", "File missing.", "CancelTest"):
            self.assertIn(text, stderr)
        for text in ("View count 7", "Bound count 9"):
            self.assertNotIn(text, stderr)

    def test_nushell_mounts_keep_identity_and_use_inherited_stdout(self):
        stdout, stderr = self.run_presentation_driver(NUSHELL_MOUNTS, with_module=True)
        for text in ("Mounted section", "Child updated independently", "Parent updated",
                     "Updated sibling", "finished mounted views"):
            self.assertIn(text, stdout)
        self.assertNotIn("Invalid update", stdout)
        self.assertEqual("", stderr)

    def test_nushell_plugin_keeps_and_disposes_the_implicit_session(self):
        stdout, stderr = self.run_presentation_driver(NUSHELL_SESSION)
        self.assertEqual({"adapter": "nushell", "status": "ok"}, self.read_report_and_wait_for_exit(stdout))

        for visible in (
            "Nushell warning for pack with spaces", "Nushell replacement after idle wait",
            "Nushell session recovered", "Nushell new group after remove",
        ):
            self.assertIn(visible, stderr)
        self.assertNotIn("\x1b", stderr)
        self.assertNotIn("Do not write invalid table", stderr)
        self.assertNotIn("Nushell rejected closed update", stderr)


    def test_nushell_module_filters_native_table_and_keeps_channels_separate(self):
        self.write_json_fixture("R3CLI_TEST_RESULT", "native rows with spaces.json", _native_table_fixture())
        stdout, stderr = self.run_presentation_driver(NUSHELL_NATIVE_TABLE, with_module=True)
        self.assertEqual(
            {"adapter": "nushell", "projection": "native-table", "name": "chosen pack entry.jar"},
            self.read_report_and_wait_for_exit(stdout),
        )
        self.assertIn("Selected native file", stderr)
        self.assertIn("chosen pack entry.jar", stderr)
        self.assertIn("2 KiB", stderr)
        self.assertNotIn("unselected smaller entry.jar", stderr)
        self.assertNotIn("application children field", stderr)
        self.assertNotIn("\x1b", stderr)

    def test_nushell_authoring_retains_presentation_and_original_values(self):
        stdout, stderr = self.run_presentation_driver(NUSHELL_CAPTURE, with_module=True)
        self.assertEqual({"adapter": "nushell", "capture": "ok"}, json.loads(stdout))
        self.assertEqual(2, sum(line.startswith("     2  ") for line in stderr.splitlines()), stderr)
        self.assertIn("demo (custom)", stderr)

    def test_nushell_module_projects_tree_and_resolves_local_schemas(self):
        self.write_json_fixture("R3CLI_TEST_TREE", "native tree with spaces.json", _native_tree_fixture())
        stdout, stderr = self.run_presentation_driver(NUSHELL_NATIVE_TREE, with_module=True)
        self.assertEqual(
            {"adapter": "nushell", "projection": "native-tree", "selected": "Kept leaf"},
            self.read_report_and_wait_for_exit(stdout),
        )
        self.assertIn("Selected tree root", stderr)
        self.assertIn("Kept leaf", stderr)
        self.assertNotIn("Excluded leaf", stderr)
        self.assertNotIn("application children field", stderr)
        self.assertNotIn("\x1b", stderr)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bridge", help="Path to R3Cli.Bridge.dll or set R3CLI_BRIDGE_DLL")
    parser.add_argument("--plugin", help="Path to nu_plugin_r3cli.exe or set R3CLI_NU_PLUGIN")
    parser.add_argument("--nu", help="Path to nu or set R3CLI_NU")
    parser.add_argument("--dotnet", help="Path to dotnet or set R3CLI_DOTNET")
    settings, unittest_args = parser.parse_known_args()
    for setting, environment in (
        (settings.bridge, "R3CLI_BRIDGE_DLL"), (settings.plugin, "R3CLI_NU_PLUGIN"),
        (settings.nu, "R3CLI_NU"), (settings.dotnet, "R3CLI_DOTNET"),
    ):
        if setting:
            os.environ[environment] = setting
    if not os.environ.get("R3CLI_BRIDGE_DLL") or not os.environ.get("R3CLI_NU_PLUGIN"):
        parser.error("--bridge and --plugin are required unless provided by environment")
    unittest.main(argv=[__file__, *unittest_args])
