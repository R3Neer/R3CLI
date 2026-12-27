"""Black-box checks for the native presentation adapters and result projections.

Run with R3CLI_BRIDGE_DLL and R3CLI_DOTNET, or use --bridge and --dotnet.
Optional R3CLI_PWSH or --pwsh selects the PowerShell executable.
"""

import argparse
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest

from presentation_acceptance.protocol import PRESENTATION, _schema_validators


ROOT = Path(__file__).resolve().parents[1]
TIMEOUT = 40
POWER_SHELL_MODULE = ROOT / "powershell" / "R3CLI.Presentation" / "R3CLI.Presentation.psd1"

PYTHON_SESSION = r"""
import json
from pathlib import Path
import sys

from r3_cli.presentation import AdapterError, ByteSize, Column, Session, Table, Warning

bridge, config = map(Path, sys.argv[1:])
with Session(bridge=bridge, config=config) as session:
    warning = Warning("Python warning for pack with spaces")
    assert json.loads(warning.to_json())["component"]["kind"] == "warning"
    view = warning.show()

    table = Table(
        [Column("File", field="name"), Column("Size", field="size")],
        [{"name": "my pack/demo file.jar", "size": ByteSize(2048), "enabled": True}],
    )
    exported = json.loads(table.to_json(bridge=bridge))
    assert exported["version"] == 1 and exported["component"]["kind"] == "table"
    assert exported["component"]["rows"][0][1]["text"] == "2 KiB"
    assert table.show() != view

    with Session(bridge=bridge, config=config) as nested:
        try:
            nested.update(view, Warning("Python foreign update"))
        except ValueError:
            pass
        else:
            raise AssertionError("A handle from another session was accepted")
        Warning("Python nested session").show()

    result = view.update(Warning("Python replacement"))
    assert result == view, "Update must retain the handle"
    view.close()
    try:
        view.update(Warning("Python rejected closed update"))
    except AdapterError as failure:
        assert failure.code == "View.Closed", failure
    else:
        raise AssertionError("A closed View accepted an update")
    view.remove()
    view.remove()
    Warning("Python session still responsive").show()

print(json.dumps({"adapter": "python", "status": "ok"}))
"""

PYTHON_PROJECTION = r"""
from datetime import date, datetime, time, timedelta
from decimal import Decimal
import json
from pathlib import Path
import sys

from r3_cli.presentation import decode_result

bridge, fixture = map(Path, sys.argv[1:])
data = decode_result(fixture.read_text(encoding="utf-8"), bridge=bridge)
assert type(data["size"]) is int and data["size"] == 2048
assert type(data["int64"]) is int and data["int64"] == 9223372036854775807
assert type(data["duration"]) is timedelta and data["duration"] == timedelta(milliseconds=350)
assert type(data["fallback"]) is int and data["fallback"] == 101
assert type(data["date"]) is date and data["date"] == date(2026, 12, 8)
assert type(data["ratio"]) is Decimal and data["ratio"] == Decimal("0.725000000000000000001")
assert type(data["timestamp"]) is datetime
assert data["timestamp"].isoformat() == "2026-12-08T14:30:00+01:30"
assert type(data["time"]) is time and data["time"] == time(9, 30, 15, 120000)
assert type(data["preciseTime"]) is str and data["preciseTime"] == "09:30:15.1234567"
assert type(data["binary"]) is bytes and data["binary"] == b"\x00\x01\xff"

tagged = json.dumps({"version": 1, "data": {"$type": "bytesize", "value": 4096}})
assert decode_result(tagged, bridge=bridge) == 4096
print(json.dumps({"adapter": "python", "projection": "exact"}))
"""


POWERSHELL_SESSION = r"""
param(
    [string] $Module,
    [string] $Bridge,
    [string] $DotNet,
    [string] $Config
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
Import-Module -Name $Module -DisableNameChecking -ErrorAction Stop

$session = Start-R3CliSession -BridgePath $Bridge -DotNetPath $DotNet -ConfigPath $Config
try {
    $warning = New-R3CliWarning 'PowerShell warning for pack with spaces'
    $warningDescription = ConvertTo-R3CliJson $warning | ConvertFrom-Json
    if ($warningDescription.component.kind -cne 'warning') {
        throw 'Warning must export a warning description.'
    }
    $view = $warning | Show-R3Cli

    $columns = @(
        (New-R3CliColumn File -Field name)
        (New-R3CliColumn Size -Field size)
    )
    $table = New-R3CliTable -Columns $columns -Rows @(
        @{
            name = 'my pack/demo file.jar'
            size = 2048
            enabled = $true
        }
    ) -RowSchema @{ fields = @{ size = @{ type = 'bytesize' } } }
    $description = ConvertTo-R3CliJson $table | ConvertFrom-Json
    if ($description.version -ne 1 -or $description.component.kind -cne 'table' -or
        $description.component.rows[0][1].text -cne '2 KiB') {
        throw 'The table description must contain a versioned formatted ByteSize cell.'
    }
    $tableView = $table | Show-R3Cli
    if ($view -eq $tableView) {
        throw 'Independent Show calls must return distinct handles.'
    }

    $replacement = Update-R3Cli -Handle $view -InputObject @(
        (New-R3CliWarning 'PowerShell replacement')
    )
    if ($replacement -ne $view) {
        throw 'Update must return the same handle.'
    }
    Close-R3Cli $view
    $failed = $false
    try {
        Update-R3Cli -Handle $view -InputObject @(
            (New-R3CliWarning 'PowerShell rejected closed update')
        ) | Out-Null
    } catch {
        $failed = $true
    }
    if (-not $failed) {
        throw 'A closed view accepted an update.'
    }

    Remove-R3Cli $view
    Remove-R3Cli $view

    $child = New-R3CliView 'Initial nested content'
    $childHandle = Get-R3CliViewHandle $child
    $group = Show-R3Cli $child
    $childId = $childHandle.Id
    if (-not $childId -or $childId -ceq $group.Id) { throw 'Expected a separate nested handle.' }
    $null = Update-R3Cli $childHandle 'Current nested content'
    $null = Update-R3Cli $group 'Reordered parent' $child
    if ($childHandle.Id -cne $childId) { throw 'The nested handle changed after reordering.' }
    $null = Update-R3Cli $childHandle 'Updated after reorder'
    Close-R3Cli $group
    try {
        $null = Update-R3Cli $childHandle 'Rejected nested update'
        throw 'A closed group accepted an update to a child.'
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'View.Closed*') { throw }
    }

    $nextChild = New-R3CliView 'Child to remove'
    $nextHandle = Get-R3CliViewHandle $nextChild
    $nextGroup = Show-R3Cli $nextChild
    Remove-R3Cli $nextGroup
    try {
        $null = Update-R3Cli $nextHandle 'Rejected nested update'
        throw 'A removed group accepted an update to a child.'
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'View.Removed*') { throw }
    }

    New-R3CliWarning 'PowerShell session still responsive' | Show-R3Cli | Out-Null
} finally {
    Stop-R3CliSession -Session $session
}

@{ adapter = 'powershell'; status = 'ok' } | ConvertTo-Json -Compress
"""

POWERSHELL_PROJECTION = r"""
param(
    [string] $Module,
    [string] $Fixture
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
Import-Module -Name $Module -DisableNameChecking -ErrorAction Stop

$data = Get-Content -LiteralPath $Fixture -Raw -Encoding utf8 | ConvertFrom-R3CliResult
if ($data.size -isnot [long] -or $data.size -ne 2048) {
    throw 'ByteSize did not project to exact Int64 bytes.'
}
if ($data.int64 -isnot [long] -or $data.int64 -ne [long]::MaxValue) {
    throw 'Int64.MaxValue lost precision.'
}
if ($data.duration -isnot [timespan] -or $data.duration.Ticks -ne 3500000) {
    throw 'An exact duration did not project to TimeSpan.'
}
if ($data.fallback -isnot [long] -or $data.fallback -ne 101) {
    throw 'A 101-ns duration must fall back to exact nanoseconds.'
}
if ($data.date -isnot [DateOnly] -or $data.date -ne [DateOnly]::new(2026, 12, 8)) {
    throw 'CalendarDate did not project to DateOnly.'
}
if ($data.ratio -isnot [decimal] -or
    $data.ratio.ToString([Globalization.CultureInfo]::InvariantCulture) -cne '0.725000000000000000001') {
    throw 'A decimal ratio lost digits.'
}
if ($data.timestamp -isnot [DateTimeOffset] -or $data.timestamp.Offset.TotalMinutes -ne 90 -or
    $data.timestamp.Hour -ne 14) {
    throw 'A timestamp did not preserve its local time and offset.'
}
if ($data.time -isnot [TimeOnly] -or $data.time.Ticks -ne 342151200000L) {
    throw 'An exact time of day did not project to TimeOnly.'
}
if ($data.preciseTime -isnot [TimeOnly] -or $data.preciseTime.Ticks -ne 342151234567L) {
    throw 'TimeOnly must retain all seven supported fractional digits.'
}
if ($data.binary -isnot [byte[]] -or ($data.binary -join ',') -cne '0,1,255') {
    throw 'Binary must project to a byte array.'
}

$tagged = '{"version":1,"data":{"$type":"bytesize","value":4096}}' | ConvertFrom-R3CliResult
if ($tagged -isnot [long] -or $tagged -ne 4096) {
    throw 'The standalone tagged ByteSize must project to Int64.'
}
@{ adapter = 'powershell'; projection = 'exact' } | ConvertTo-Json -Compress
"""


def _projection_document():
    entries = {
        "size": ("bytesize", 2048),
        "int64": ("integer", 9223372036854775807),
        "duration": ("duration", 350_000_000),
        "fallback": ("duration", 101),
        "date": ("calendar-date", "2026-12-08"),
        "ratio": ("percentage", "0.725000000000000000001"),
        "timestamp": ("timestamp", "2026-12-08T14:30:00+01:30"),
        "time": ("time-of-day", "09:30:15.12"),
        "preciseTime": ("time-of-day", "09:30:15.1234567"),
        "binary": ("binary", "AAH/"),
    }
    return {
        "version": 1,
        "schema": {"type": "record", "fields": {
            name: {"type": kind} for name, (kind, _) in entries.items()
        }},
        "data": {name: value for name, (_, value) in entries.items()},
    }


PYTHON_PARITY = r"""
import json
import os
from pathlib import Path
import sys
import r3_cli.presentation as ui

bridge, config = map(Path, sys.argv[1:])
os.environ["R3CLI_CONFIG"] = str(config.with_name("missing settings.toml"))
assert ui.OutputConfiguration.from_environment().path.name == "missing settings.toml"
with ui.Session(bridge):
    pass
try:
    with ui.Session(bridge, config=ui.OutputConfiguration.from_environment()):
        raise AssertionError("Invalid configuration opened")
except ui.AdapterError as error:
    assert error.code == "Configuration.Invalid" and "missing settings.toml" in str(error), error

os.environ["R3CLI_CONFIG"] = "  "
assert ui.OutputConfiguration.from_environment() == ui.OutputConfiguration()
sink = config.with_name("capture with spaces.txt")
columns = ["Number"]
rows = [(2,), (100,)]
table = ui.Table(columns, rows)
formatted = ui.Table([ui.Column("Number", index=0, presentation=str)], rows)
cell = ui.Table(["Notes"], [(ui.Subtext("quiet"),)])
assert json.loads(cell.to_json(bridge=bridge))["component"]["rows"] == [[{
    "kind": "subtext", "text": "quiet"
}]]
assert "tableColumnCategories" not in ui.View(table).to_json(bridge=bridge)

with ui.Session(bridge, output_file=sink) as session:
    session.show(table)
    session.show(ui.View(table))
    session.show(formatted)
    session.show(ui.View("first line", "second line"))
capture = sink.read_text(encoding="utf-8")
assert capture.splitlines().count("     2") == 3, capture
assert "\n\nfirst line\nsecond line\n\n" in capture, capture
try:
    with ui.Session(bridge, output_file=sink):
        raise AssertionError("The bridge overwrote an existing capture")
except ui.AdapterError as error:
    assert error.code == "Output.Invalid", error
assert sink.read_text(encoding="utf-8") == capture

for render in (
    lambda: ui.Diagnostic("error", "File Bad", "invalid"),
    lambda: ui.Title("invalid\nheading"),
    lambda: ui.Table([ui.Column("Test", index=0, presentation=lambda _: 1 / 0)], [(1,)]),
):
    try:
        render()
        raise AssertionError("Invalid component accepted")
    except ValueError:
        pass

bytesize = ui.ByteSize(2048)
assert bytesize.presentation(bridge=bridge).value == "2 KiB"
result = ui.encode_result({"size": bytesize, "payload": b"file"}, bridge=bridge)
assert ui.decode_result(result, bridge=bridge) == {"size": 2048, "payload": b"file"}
typed = ui.decode_result(result, bridge=bridge, preserve_types=True)
assert typed == {"size": bytesize, "payload": ui.BinaryData(b"file")}
schema = {"type": "bytesize"}
named = ui.encode_result(bytesize, schema=schema, schema_id="urn:test:size", bridge=bridge)
assert json.loads(named) == {"version": 1, "schema": "urn:test:size", "data": 2048}
assert ui.decode_result(named, bridge=bridge, schemas={"urn:test:size": schema}, preserve_types=True) == bytesize

table = ui.Table([ui.Column("Visible", field="name")], [{"name": "sample", "hidden": bytesize}])
assert ui.decode_result(ui.encode_table(table, bridge=bridge), bridge=bridge, preserve_types=True) == [
    {"name": "sample", "hidden": bytesize}
]
tree = ui.Tree(ui.TreeNode({"name": "root"}, [
    ui.TreeNode({"size": bytesize}, [], "leaf"),
], "root"))
assert ui.decode_result(ui.encode_tree(tree, bridge=bridge), bridge=bridge) == {
    "data": {"name": "root"}, "children": [{"data": {"size": 2048}, "children": []}]
}
cycle = []
cycle.append(cycle)
try:
    ui.encode_result(cycle, bridge=bridge)
    raise AssertionError("Portable cycle accepted")
except ValueError as error:
    assert "cycle" in str(error)

print(json.dumps({"adapter": "python", "parity": "ok"}))
"""


PYTHON_INLINE = r"""
import json
import sys

from r3_cli import presentation as ui

bridge, config = sys.argv[1:]
state = ui.State("before")
group = ui.Inline(("name", ui.Inline(ui.TabLeader(8, ui.Symbol(".")), ui.Subtext.bind(state))))
table = ui.Table(["File"], [[group]])
initial = json.loads(table.to_json(bridge=bridge))
assert initial["component"]["rows"][0][0]["kind"] == "inline"

try:
    ui.Inline(ui.Line("block"))
except TypeError:
    pass
else:
    raise AssertionError("A block must be rejected")

with ui.Session(bridge, config=config) as output:
    output.show(ui.Line("-> ", ui.Inline(), group))
    mounted = output.show(table)
    state.value = "after"
    mounted.close()
    state.value = "closed"

current = json.loads(table.to_json(bridge=bridge))
assert current["component"]["rows"][0][0]["items"][1]["items"][1]["text"] == "closed"
print(json.dumps(current))
"""


PYTHON_MOUNTS = r"""
import json
from pathlib import Path
import sys
import r3_cli.presentation as ui

bridge, config = map(Path, sys.argv[1:])

def reject(code, operation):
    try:
        operation()
    except ui.AdapterError as error:
        assert error.code == code, error
    else:
        raise AssertionError(f"Expected {code}")

child = ui.View("initial child")
reserved = child.handle
reject("View.Unknown", lambda: reserved.update("too early"))
stages = ui.StagesDisplay("Stages", ui.ActivityDisplay("Read"))
stage = stages.stage_at(0)
with ui.Session(bridge, config=config) as session:
    root = session.show(ui.Section("First parent", child), stages)
    assert child.handle is reserved and stages.stage_at(0) is stage
    reserved.update("retained child")
    stage.update(ui.ProgressDisplay("Read", ui.TaskProgress(2, 3, "files")))
    root.update(stages, ui.Section("Reordered parent", child))
    reject("Mount.Invalid", lambda: root.update(ui.View(child)))
    reject("Mount.Invalid", lambda: root.update(child, child))
    reject("Task.Expected", lambda: stage.update(ui.Text("not a task")))
    root.update(ui.Section("Without child"), stages)
    reject("View.Removed", lambda: reserved.update("removed content"))
    reject("Mount.Invalid", lambda: root.update(child))
    root.close()
    reject("View.Closed", lambda: stage.update(ui.ActivityDisplay("closed stage")))
    reject("View.Closed", stage.remove)
    root.remove()
    stage.remove()
    reject("View.Removed", lambda: stage.update(ui.ActivityDisplay("removed stage")))

print(json.dumps({"adapter": "python", "mounts": "ok"}))
"""


PYTHON_LIVE = r"""
import json
from pathlib import Path
import sys
import r3_cli.presentation as ui

bridge, config = map(Path, sys.argv[1:])
sink = config.with_name("binding capture.txt")
state = ui.State(1)

def text(value):
    if value == 2:
        raise ValueError("unrenderable")
    return f"remaining {value}"

first = ui.View(ui.Field.bind("Value", state))
bound = ui.Text.bind(state, text)
table = ui.Table(["Column"], [(bound,)])
second = ui.View(ui.Warning(ui.ColoredText.bind(state, format=lambda n: f"warning {n}")), table)
third = ui.View.bind(state, lambda n: ui.Subtext(f"snapshot {n}"))
assert json.loads(bound.to_json())["component"]["text"] == "remaining 1"
with ui.Session(bridge, config=config, output_file=sink) as session:
    root = session.show(first, second, third)
    try:
        state.value = 2
    except ValueError as error:
        assert str(error) == "unrenderable"
    else:
        raise AssertionError("A throwing callback was ignored")
    assert state.value == 2
    state.value = 3
    root.update(third, first, second)
    first.handle.update("Replaced field")
    second.handle.close()
    state.value = 4
    third.handle.remove()
    state.value = 5

    stages = ui.StagesDisplay("Stages", ui.ActivityDisplay("Read"), ui.ActivityDisplay("Stop"))
    group = session.show(stages)
    check = session.show(ui.ActivityDisplay("Check"))
    assert isinstance(check, ui.TaskHandle) and isinstance(group, ui.PresentationHandle)
    check.fail(ui.Diagnostic("error", "File.Missing", "Missing sample"), progress=ui.TaskProgress(2, 3, "files"))
    try:
        check.update(ui.ActivityDisplay("Cannot restart"))
    except ui.AdapterError as error:
        assert error.code == "View.Closed", error
    else:
        raise AssertionError("An already finished task accepted an update")
    stages.stage_at(0).succeed()
    stages.stage_at(1).cancel()
    group.update(stages)
    group.close()
state.value = 6

capture = sink.read_text(encoding="utf-8")
for line in ("remaining 3", "warning 3", "snapshot 3", "snapshot 4", "2/3 files", "Missing sample"):
    assert line in capture, capture
for line in ("remaining 2", "warning 2", "snapshot 2", "remaining 4", "warning 4", "snapshot 5", "snapshot 6"):
    assert line not in capture, capture

with ui.Session(bridge, config=config, output="stdout") as session:
    session.show("Only stdout").close()
with ui.Session(bridge, config=config) as session:
    session.show("Only stderr").close()
"""


PYTHON_STDOUT_TERMINAL = r"""
from pathlib import Path
import sys
from time import sleep
import r3_cli.presentation as ui

with ui.Session(Path(sys.argv[1]), output="stdout") as session:
    task = session.show(ui.ActivityDisplay("Stdout task"))
    sleep(0.55)
    task.succeed()
"""


PYTHON_V2_WIRE = r"""
import json
from pathlib import Path
import sys
from r3_cli.presentation._connection import LocalConnection
from r3_cli.presentation._transport import Bridge

bridge, config = map(Path, sys.argv[1:])
messages = []
connection = LocalConnection.open(Bridge(bridge))


def exchange(id, op, **fields):
    request = {"version": 2, "id": id, "op": op, **fields}
    reply = json.loads(connection.exchange(json.dumps(request).encode()))
    messages.extend((request, reply))
    return reply


try:
    assert exchange(1, "open", output={"kind": "stderr"}, config={"path": str(config)})["ok"]
    description = {"mode": "description", "document": {"version": 1, "component":
                   {"kind": "view", "children": [{"kind": "text", "text": "wire child"}]}}}
    response = exchange(2, "show", rootKind="view", inputs=[description, description],
                        mounts=[{"key": "wire", "path": [0]}, {"key": "other", "path": [1]}],
                        bindings=[{"key": "text-a", "kind": "text", "path": [0, "children", 0]},
                                  {"key": "text-b", "kind": "text", "path": [1, "children", 0]}])
    assert response["ok"], response
    root = response["handle"]
    child, other = (entry["handle"] for entry in response["changes"]["mounted"])
    first, second = (entry["binding"] for entry in response["changes"]["attached"])

    def update(binding, kind, value):
        return {"binding": binding, "input": {"mode": "description", "document": {
            "version": 1, "component": {"kind": kind, "text": value}
        }}}

    rejected = exchange(3, "bind-update", updates=[
        update(first, "text", "must not appear"), update(second, "subtext", "wrong kind")
    ])
    assert rejected["error"]["code"] == "Binding.Invalid", rejected
    accepted = exchange(4, "bind-update", updates=[
        update(first, "text", "wire accepted a"), update(second, "text", "wire accepted b")
    ])
    assert accepted["ok"], accepted
    assert exchange(5, "close", handle=root)["changes"]["closed"] == [root, child, other]
    inactive = exchange(6, "bind-update", updates=[update(first, "text", "inactive")])
    assert inactive["error"]["code"] == "Binding.Inactive", inactive
    assert exchange(7, "remove", handle=root)["changes"]["removed"] == [root, child, other]
    assert exchange(8, "update", handle=child, inputs=[])["error"]["code"] == "View.Removed"
    replay = exchange(8, "close-session")
    assert replay["error"]["fatal"] and replay["error"]["code"] == "Protocol.InvalidId"
    try:
        connection.exchange(b'{"version":2,"id":9,"op":"close-session"}')
    except OSError:
        pass
    else:
        raise AssertionError("A fatal protocol error must close the connection.")
finally:
    connection.close()

print(json.dumps(messages))
"""


class PresentationAdapters(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        selector = os.environ.get("R3CLI_BRIDGE_DLL")
        if not selector:
            raise unittest.SkipTest("Set R3CLI_BRIDGE_DLL to run the presentation adapter contracts")
        cls.original_bridge = Path(selector).resolve(strict=True)
        cls.dotnet = os.environ.get("R3CLI_DOTNET", "dotnet")
        cls.pwsh = os.environ.get("R3CLI_PWSH") or shutil.which("pwsh")

    def setUp(self):
        temporary = TemporaryDirectory(prefix="r3cli adapter contract ")
        self.addCleanup(temporary.cleanup)
        self.folder = Path(temporary.name).resolve()
        bridge_folder = self.folder / "bridge with spaces"
        shutil.copytree(self.original_bridge.parent, bridge_folder)
        self.bridge = bridge_folder / self.original_bridge.name
        self.config = self.folder / "presentation settings.toml"
        self.config.write_text('[output]\ncolour = "never"\ncharacters = "ascii"\n', encoding="utf-8")
        self.fixture = self.folder / "portable result.json"
        self.fixture.write_text(json.dumps(_projection_document()), encoding="utf-8")
        self.environment = dict(os.environ)
        for setting in ("PYTHONOPTIMIZE", "COLORTERM", "CLICOLOR", "CLICOLOR_FORCE", "FORCE_COLOR"):
            self.environment.pop(setting, None)
        self.environment.update(
            PYTHONPATH=os.pathsep.join(
                filter(None, [str(ROOT / "src"), self.environment.get("PYTHONPATH")])
            ),
            R3CLI_BRIDGE=str(self.bridge),
            R3CLI_DOTNET=self.dotnet,
            NO_COLOR="1",
        )

    def run_driver(self, command):
        result = subprocess.run(
            command, cwd=ROOT, stdin=subprocess.DEVNULL, capture_output=True,
            env=self.environment, timeout=TIMEOUT, check=False,
        )
        stdout = result.stdout.decode("utf-8")
        stderr = result.stderr.decode("utf-8")
        self.assertEqual(0, result.returncode, f"stdout: {stdout}\nstderr: {stderr}")
        self.assertNotIn("\x1b", stderr)
        return json.loads(stdout), stderr

    def run_python(self, source, argument):
        script = self.folder / "python adapter driver.py"
        script.write_text(source, encoding="utf-8")
        return self.run_driver([sys.executable, "-B", str(script), str(self.bridge), str(argument)])

    def test_python_adapter_human_output_lifecycle_and_json_channels(self):
        output, stderr = self.run_python(PYTHON_SESSION, self.config)
        self.assertEqual({"adapter": "python", "status": "ok"}, output)
        for visible in (
            "Python warning for pack with spaces", "my pack/demo file.jar", "2 KiB",
            "Python nested session", "Python replacement", "Python session still responsive",
        ):
            self.assertIn(visible, stderr)
        self.assertNotIn("Python foreign update", stderr)
        self.assertNotIn("Python rejected closed update", stderr)
        self.assertNotIn("2048", stderr)

    def test_python_adapter_preserves_composition_and_writes_validated_results(self):
        output, stderr = self.run_python(PYTHON_PARITY, self.config)
        self.assertEqual({"adapter": "python", "parity": "ok"}, output)
        self.assertEqual("", stderr)

    def test_python_inline_groups_replay_and_refresh_inside_cells(self):
        output, stderr = self.run_python(PYTHON_INLINE, self.config)
        self.assertIn("-> name.before", stderr)
        self.assertIn("name....after", stderr)
        self.assertNotIn("name....closed", stderr)
        validator = _schema_validators().get(PRESENTATION)
        if validator is not None:
            validator.validate(output)

    def test_python_adapter_updates_and_retains_nested_views(self):
        output, stderr = self.run_python(PYTHON_MOUNTS, self.config)
        self.assertEqual({"adapter": "python", "mounts": "ok"}, output)
        self.assertIn("retained child", stderr.partition("Reordered parent")[2])
        self.assertIn("2/3 files", stderr.partition("Reordered parent")[0])
        for rejected in ("removed content", "not a task", "closed stage", "removed stage"):
            self.assertNotIn(rejected, stderr)

    def test_python_binds_components_and_completes_tasks_with_independent_channels(self):
        result = subprocess.run(
            [sys.executable, "-B", "-c", PYTHON_LIVE, str(self.bridge), str(self.config)],
            cwd=ROOT, stdin=subprocess.DEVNULL, capture_output=True, encoding="utf-8",
            env=self.environment, timeout=TIMEOUT, check=False,
        )
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("Only stdout", result.stdout.strip())
        self.assertEqual("Only stderr", result.stderr.strip())

    def test_python_interactive_stdout_repaints_after_redirecting_stderr(self):
        if os.name != "nt":
            self.skipTest("Requires Windows ConPTY")
        try:
            from winpty import Backend, PtyProcess
        except ImportError:
            self.skipTest("Install pywinpty to test the interactive stdout channel")

        stderr = self.folder / "redirected stderr.txt"
        environment = dict(self.environment, TERM="xterm-256color", TERM_PROGRAM="vscode", COLORTERM="truecolor")
        environment.pop("NO_COLOR", None)
        environment.pop("CI", None)
        driver = (
            "from pathlib import Path; import subprocess, sys; "
            "sink = Path(sys.argv[1]).open('wb'); "
            "raise SystemExit(subprocess.run(sys.argv[2:], stderr=sink).returncode)"
        )
        terminal = PtyProcess.spawn(
            [sys.executable, "-B", "-c", driver, str(stderr), sys.executable, "-B", "-c",
             PYTHON_STDOUT_TERMINAL, str(self.bridge)],
            cwd=str(ROOT), env=environment, dimensions=(18, 60), backend=Backend.ConPTY,
        )
        chunks = []
        try:
            terminal.fileobj.settimeout(TIMEOUT)
            while True:
                try:
                    chunks.append(terminal.read(8192))
                except EOFError:
                    break
            self.assertEqual(0, terminal.exitstatus, "".join(chunks))
        finally:
            terminal.close(force=True)

        output = "".join(chunks)
        frames = {character for character in output if "\u2801" <= character <= "\u28ff"}
        self.assertGreaterEqual(len(frames), 2, output)
        visible = re.sub(r"\x1b\[[0-?]*[ -/]*[@-~]", "", output)
        self.assertIn("\u2713 Stdout task", visible)
        self.assertRegex(output, r"\x1b\[[0-9;]*[AH]")
        self.assertEqual(b"", stderr.read_bytes())

    def test_python_v2_wire_matches_the_schema_and_reports_lifetime_changes(self):
        validator = _schema_validators().get("urn:r3cli:adapter-session:v2")
        if validator is None:
            self.skipTest("jsonschema is required for the v2 wire contract")
        messages, stderr = self.run_python(PYTHON_V2_WIRE, self.config)
        for message in messages:
            validator.validate(message)
        for text in ("wire child", "wire accepted a", "wire accepted b"):
            self.assertIn(text, stderr)
        self.assertNotIn("must not appear", stderr)
        self.assertNotIn("inactive", stderr)

    def test_python_adapter_projects_exact_native_and_fallback_values(self):
        output, stderr = self.run_python(PYTHON_PROJECTION, self.fixture)
        self.assertEqual({"adapter": "python", "projection": "exact"}, output)
        self.assertEqual("", stderr)


    def run_powershell(self, source, *arguments):
        if not self.pwsh:
            self.skipTest("pwsh is required for the PowerShell presentation adapter")
        self.assertTrue(POWER_SHELL_MODULE.is_file(), f"Module not found: {POWER_SHELL_MODULE}")
        script = self.folder / "PowerShell adapter driver.ps1"
        script.write_text(source, encoding="utf-8")
        return self.run_driver(
            [self.pwsh, "-NoLogo", "-NoProfile", "-NonInteractive", "-File", str(script),
             "-Module", str(POWER_SHELL_MODULE), *arguments]
        )

    def test_powershell_adapter_human_output_lifecycle_and_json_channels(self):
        output, stderr = self.run_powershell(
            POWERSHELL_SESSION, "-Bridge", str(self.bridge), "-DotNet", self.dotnet,
            "-Config", str(self.config),
        )
        self.assertEqual({"adapter": "powershell", "status": "ok"}, output)
        for visible in (
            "PowerShell warning for pack with spaces", "my pack/demo file.jar", "2 KiB",
            "PowerShell replacement", "PowerShell session still responsive",
        ):
            self.assertIn(visible, stderr)
        self.assertIn("Current nested content", stderr.partition("Reordered parent")[2])
        self.assertIn("Updated after reorder", stderr)
        self.assertNotIn("Rejected nested update", stderr)
        self.assertNotIn("PowerShell rejected closed update", stderr)
        self.assertNotIn("2048", stderr)

    def test_powershell_binds_components_and_finishes_nested_tasks(self):
        source = (ROOT / "tests" / "PowerShell.Presentation.BindingTasks.ps1").read_text(encoding="utf-8")
        output, stderr = self.run_powershell(
            source, "-Bridge", str(self.bridge), "-DotNet", self.dotnet, "-Config", str(self.config),
        )
        self.assertEqual({"adapter": "powershell", "bindings": "ok", "tasks": "ok"}, output)
        for text in ("Remaining: 3 / Subtext: 3", "Colored: 4", "Tracked: 4", "Bound view: 4",
                     "Replaced child", "Remaining: 5", "Check test files 2/3 files", "Missing test file",
                     "Direct: mounted", "Direct: updated", "First: updated", "Second: updated"):
            self.assertIn(text, stderr)
        for text in ("Remaining: 7", "Colored: 7", "Bound view: 5", "Direct: closed", "Second: closed"):
            self.assertNotIn(text, stderr)

    def test_powershell_inline_groups_replay_and_refresh_inside_cells(self):
        source = (ROOT / "tests" / "PowerShell.Presentation.Inline.ps1").read_text(encoding="utf-8")
        output, stderr = self.run_powershell(source, "-Config", str(self.config))
        self.assertIn("-> name.before", stderr)
        self.assertIn("name....after", stderr)
        self.assertNotIn("name....closed", stderr)
        self.assertEqual("closed", output["component"]["rows"][0][0]["items"][1]["items"][1]["text"])
        validator = _schema_validators().get(PRESENTATION)
        if validator is not None:
            validator.validate(output)

    def test_powershell_configuration_file_destination_and_bridge_errors(self):
        source = (ROOT / "tests" / "PowerShell.Presentation.Configuration.ps1").read_text(encoding="utf-8")
        output, stderr = self.run_powershell(source, "-Config", str(self.config))
        self.assertEqual({"adapter": "powershell", "configuration": "ok", "destination": "ok"}, output)
        self.assertEqual("", stderr)

    def test_powershell_construction_and_result_authoring(self):
        source = (ROOT / "tests" / "PowerShell.Presentation.Construction.ps1").read_text(encoding="utf-8")
        output, stderr = self.run_powershell(
            source, "-Bridge", str(self.bridge), "-DotNet", self.dotnet, "-Config", str(self.config),
        )
        self.assertEqual({"adapter": "powershell", "construction": "ok"}, output)
        self.assertEqual(2, stderr.splitlines().count("     2"), stderr)

    def test_powershell_adapter_projects_exact_native_and_fallback_values(self):
        output, stderr = self.run_powershell(POWERSHELL_PROJECTION, "-Fixture", str(self.fixture))
        self.assertEqual({"adapter": "powershell", "projection": "exact"}, output)
        self.assertEqual("", stderr)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bridge", help="Path to R3Cli.Bridge.dll or set R3CLI_BRIDGE_DLL")
    parser.add_argument("--dotnet", help="Path to dotnet or set R3CLI_DOTNET")
    parser.add_argument("--pwsh", help="Path to pwsh or set R3CLI_PWSH")
    settings, unittest_args = parser.parse_known_args()
    if settings.bridge:
        os.environ["R3CLI_BRIDGE_DLL"] = settings.bridge
    if settings.dotnet:
        os.environ["R3CLI_DOTNET"] = settings.dotnet
    if settings.pwsh:
        os.environ["R3CLI_PWSH"] = settings.pwsh
    if not os.environ.get("R3CLI_BRIDGE_DLL"):
        parser.error("--bridge or R3CLI_BRIDGE_DLL is required")
    unittest.main(argv=[__file__, *unittest_args])
