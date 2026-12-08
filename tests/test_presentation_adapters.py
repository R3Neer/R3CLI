"""Black-box checks for the native presentation adapters and result projections.

Run with R3CLI_BRIDGE_DLL and R3CLI_DOTNET, or use --bridge and --dotnet.
Optional R3CLI_PWSH or --pwsh selects the PowerShell executable.
"""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest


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
        self.folder = Path(temporary.name)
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
        self.assertNotIn("PowerShell rejected closed update", stderr)
        self.assertNotIn("2048", stderr)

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
