"""Black-box acceptance for the R3CLI presentation vertical slice.

Run `python tests/test_presentation_vertical_slice.py --bridge path/to/R3Cli.Bridge.dll`.
R3CLI_BRIDGE_DLL and R3CLI_DOTNET can provide the binary paths. Install
jsonschema to also validate requests and responses with the documented schemas.
The ConPTY width tests require Windows and optional pywinpty.

Terminal check, separate from the redirected-stream tests: run the same bridge
with --demo-report in an interactive terminal. Inspect the header rule, the
"2 KiB" cell, and the warning marker. Then redirect stdout and leave stderr
attached to a terminal to verify the warning still appears on that destination.
To inspect message colours, send the _message_report fixture to --session
in a colour-capable terminal, redirecting protocol stdout to a file or null
while leaving stderr interactive. Repeat with NO_COLOR set for plain output.
"""

import argparse
import os
import subprocess
import unittest
from pathlib import Path

from presentation_acceptance.collection_cases import CollectionCases
from presentation_acceptance.configuration_cases import ConfigurationCases
from presentation_acceptance.fixtures import (
    _table,
    _warning,
)
from presentation_acceptance.help_cases import HelpCases
from presentation_acceptance.loading_cases import LoadingCases
from presentation_acceptance.protocol import (
    PRESENTATION,
    RESULT,
    TIMEOUT,
    RunningSession,
    _json,
    _schema_validators,
)
from presentation_acceptance.semantic_cases import SemanticCases
from presentation_acceptance.static_cases import StaticCases
from presentation_acceptance.terminal_cases import TerminalCases


class PresentationVerticalSlice(
    StaticCases,
    CollectionCases,
    ConfigurationCases,
    TerminalCases,
    LoadingCases,
    HelpCases,
    SemanticCases,
    unittest.TestCase,
):
    @classmethod
    def setUpClass(cls):
        bridge = os.environ.get("R3CLI_BRIDGE_DLL")
        if not bridge:
            raise unittest.SkipTest("Set R3CLI_BRIDGE_DLL to run the C# acceptance suite")
        binary = Path(bridge).resolve(strict=True)
        cls.command = [os.environ.get("R3CLI_DOTNET", "dotnet"), str(binary)]
        cls.environment = dict(os.environ)
        for name in ("COLORTERM", "CLICOLOR", "CLICOLOR_FORCE", "FORCE_COLOR", "NO_COLOR"):
            cls.environment.pop(name, None)
        cls.validators = _schema_validators()

    def assert_schema(self, uri, value):
        if self.validators:
            self.validators[uri].validate(value)

    def demo(self, *args):
        process = subprocess.run(
            [*self.command, "--demo-report", *args],
            stdin=subprocess.DEVNULL,
            capture_output=True,
            env=self.environment,
            timeout=TIMEOUT,
            check=False,
        )
        self.assertEqual(0, process.returncode, process.stderr.decode("utf-8"))
        self.assertNotIn(b"\x1b", process.stdout)
        self.assertNotIn(b"\x1b", process.stderr)
        self.assertRegex(process.stderr.decode("utf-8"), r"(?m)^[ \t]*!\s+\S")
        self.assertNotIn(b"demo.jar", process.stderr)
        return process

    def test_human_report_routes_warning_and_renders_bytesize(self):
        process = self.demo()
        human = process.stdout.decode("utf-8")
        lines = human.splitlines()
        header = next(index for index, line in enumerate(lines) if "File" in line)
        self.assertIn("Size", lines[header])
        self.assertRegex(lines[header + 1].strip(), r"^(?:─{2,}|-{2,})$")
        self.assertIn("demo.jar", lines[header + 2])
        self.assertIn("2 KiB", lines[header + 2])
        self.assertNotIn("2048", human)
        for warning_line in process.stderr.decode("utf-8").splitlines():
            if warning_line.strip():
                self.assertNotIn(warning_line.strip(), human)

    def test_structured_report_preserves_the_original_bytesize(self):
        process = self.demo("--json")
        result = _json(process.stdout)
        self.assert_schema(RESULT, result)
        self.assertEqual(1, result["version"])
        self.assertEqual("sequence", result["schema"]["type"])
        item = result["schema"]["items"]
        self.assertEqual("record", item["type"])
        self.assertEqual("bytesize", item["fields"]["size"]["type"])
        self.assertIsInstance(result["data"], list)
        report_row = next(row for row in result["data"] if row["name"] == "demo.jar")
        self.assertIs(type(report_row["size"]), int)
        self.assertEqual(2048, report_row["size"])
        self.assertNotIn(b"2 KiB", process.stdout)

    def test_presentation_json_preserves_the_visual_table(self):
        process = self.demo("--presentation-json")
        document = _json(process.stdout)
        self.assert_schema(PRESENTATION, document)
        self.assertEqual(1, document["version"])
        table = document["component"]
        self.assertEqual("table", table["kind"])
        self.assertEqual(["File", "Size"], [column["header"] for column in table["columns"]])
        self.assertTrue(
            any([cell["text"] for cell in row] == ["demo.jar", "2 KiB"] for row in table["rows"])
        )
        self.assertNotIn(b"2048", process.stdout)

    def test_session_routes_rendering_and_preserves_handle_lifecycle(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr", separator=b"\r\n")
            warning = "Checking façade files"
            handle = session.send("show", inputs=[_warning(warning)])["handle"]
            table_handle = session.send("show", inputs=[_table()])["handle"]
            self.assertTrue(handle)
            self.assertTrue(table_handle)
            self.assertNotEqual(handle, table_handle)

            success = "12 files checked"
            update = {
                "mode": "description",
                "document": {
                    "version": 1,
                    "component": {"kind": "success", "body": {"kind": "text", "text": success}},
                },
            }
            self.assertEqual(handle, session.send("update", handle=handle, inputs=[update])["handle"])
            self.assertEqual(handle, session.send("update", handle=handle, inputs=[])["handle"])
            session.send("close", handle=handle)
            session.send("close", handle=handle)
            failure = session.send("update", success=False, handle=handle, inputs=[])
            self.assertEqual("View.Closed", failure["error"]["code"])
            if "path" in failure["error"]:
                self.assertEqual("/handle", failure["error"]["path"])
            session.send("remove", handle=handle)
            session.send("remove", handle=handle)
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        for expected in [warning, success, "File", "Size", "demo.jar", "2 KiB"]:
            self.assertIn(expected, stderr)
        self.assertIn(f"! {warning}", stderr)
        self.assertNotIn("2048", stderr)

    def test_session_rejects_an_invalid_table_without_partial_rendering(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_table(field="missing")], success=False)
            empty = session.send("show", inputs=[])["handle"]
            self.assertTrue(empty)
            self.assertEqual(empty, session.send("update", handle=empty, inputs=[])["handle"])
            session.send("close-session")
            self.assertEqual("", session.expect_exit())

    def test_session_disconnect_exits_even_when_a_view_is_open(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            message = "Still open at disconnect"
            session.send("show", inputs=[_warning(message)])
            self.assertIn(message, session.expect_exit(disconnect=True))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bridge", help="Path to R3Cli.Bridge.dll (or set R3CLI_BRIDGE_DLL)")
    parser.add_argument("--dotnet", help="Path to dotnet (or set R3CLI_DOTNET)")
    options, unittest_args = parser.parse_known_args()
    if options.bridge:
        os.environ["R3CLI_BRIDGE_DLL"] = options.bridge
    if options.dotnet:
        os.environ["R3CLI_DOTNET"] = options.dotnet
    if not os.environ.get("R3CLI_BRIDGE_DLL"):
        parser.error("--bridge or R3CLI_BRIDGE_DLL is required")
    unittest.main(argv=[__file__, *unittest_args])
