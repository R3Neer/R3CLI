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
        self.addCleanup(temporary.cleanup)
        self.folder = Path(temporary.name)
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

    def test_nushell_plugin_keeps_and_disposes_the_implicit_session(self):
        self.run_nushell(
            "-c", "plugin add --plugin-config $env.R3CLI_TEST_REGISTRY $env.R3CLI_TEST_PLUGIN_PATH"
        )
        self.assertTrue(self.registry.is_file(), f"Registry was not created at {self.registry}")
        script = self.folder / "native presentation driver.nu"
        use = f"plugin use --plugin-config r#'{self.registry}'# r3cli"
        script.write_text(NUSHELL_SESSION.replace("plugin use r3cli", use, 1), encoding="utf-8")
        stdout, stderr = self.run_nushell(str(script))
        result = json.loads(stdout)
        self.assertEqual("nushell", result["adapter"])
        self.assertEqual("ok", result["status"])
        self.assertIs(type(result["plugin_pid"]), int)
        self.assertIs(type(result["bridge_pid"]), int)
        self.assertNotEqual(result["plugin_pid"], result["bridge_pid"])
        self.wait_for_exit(result["plugin_pid"], result["bridge_pid"])

        for visible in (
            "Nushell warning for pack with spaces", "Nushell replacement after idle wait",
            "Nushell session recovered", "Nushell new group after remove",
        ):
            self.assertIn(visible, stderr)
        self.assertNotIn("\x1b", stderr)
        self.assertNotIn("Do not write invalid table", stderr)
        self.assertNotIn("Nushell rejected closed update", stderr)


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
