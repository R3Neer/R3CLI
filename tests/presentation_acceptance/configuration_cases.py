"""TOML and terminal theme configuration cases."""

import re
import subprocess
from tempfile import TemporaryDirectory

from .fixtures import (
    _colored_text,
    _configuration_file,
    _description,
    _line,
)
from .protocol import (
    TIMEOUT,
    RunningSession,
)

ANSI_SGR = re.compile(r"\x1b\[[0-9;]*m")


def _ansi_rgb(plane, red, green, blue):
    return rf"\x1b\[(?:[0-9]+;)*{plane};2;{red};{green};{blue}(?:;[0-9]+)*m"


def _colour_configuration(policy):
    return f"""\
schema-version = 1

[output]
theme = "catppuccin-mocha"
colour = "{policy}"
characters = "ascii"
multiline-spacing = true

[tokens]
"warning.symbol.foreground" = "#123456"
"project.path.foreground" = "#ABCDEF"
"""


def _coloured_config_report():
    return _description(
        {
            "kind": "view",
            "children": [
                {"kind": "warning", "body": {"kind": "text", "text": "Missing metadata."}},
                _colored_text("Custom token sample", "token", name="project.path.foreground"),
                {"kind": "separator"},
                {"kind": "literal-block", "content": "Literal sample"},
            ],
        }
    )


def _alignment_report():
    return {
        "mode": "construct",
        "component": {
            "kind": "table",
            "columns": [
                {"header": "Name", "field": "name"},
                {"header": "ID", "field": "id"},
                {"header": "Pin", "field": "pin", "alignment": "right"},
            ],
            "rows": [
                {"name": "X", "id": 12, "pin": 56},
                {"name": "LongName", "id": 98765, "pin": 987654},
            ],
        },
    }


class ConfigurationCases:
    def test_toml_configuration_forces_colour_and_ascii_independently(self):
        truecolour = {**self.environment, "TERM": "xterm-256color", "COLORTERM": "truecolor"}
        captures = {}
        with TemporaryDirectory(prefix="r3cli colour config ") as temporary:
            for policy in ("always", "never"):
                config = _configuration_file(
                    temporary, _colour_configuration(policy), f"{policy} settings.toml"
                )
                with RunningSession(self, config=config, environment=truecolour) as session:
                    session.send("open", output="stderr")
                    session.send("show", inputs=[_coloured_config_report()])
                    session.send("close-session")
                    captures[policy] = session.expect_exit()

        styled_lines = captures["always"].strip("\r\n").splitlines()
        self.assertRegex(styled_lines[0], _ansi_rgb(38, 18, 52, 86))
        self.assertRegex(styled_lines[0], _ansi_rgb(38, 205, 214, 244))
        self.assertRegex(styled_lines[1], _ansi_rgb(38, 171, 205, 239))
        self.assertRegex(styled_lines[3], _ansi_rgb(48, 49, 50, 68))
        self.assertNotIn("\x1b", captures["never"])
        lines = captures["never"].splitlines()
        self.assertEqual(ANSI_SGR.sub("", captures["always"]).splitlines(), lines)
        self.assertEqual(
            ["! Missing metadata.", "Custom token sample", "-" * 80, " Literal sample "],
            lines,
        )
        self.assertTrue(captures["never"].isascii())

    def test_toml_configuration_applies_default_and_explicit_alignments(self):
        settings = """\
[output]
colour = "never"

[presentation.text]
alignment = "right"

[presentation.table.alignment]
headers = "right"
text = "right"
number = "left"
"""
        with TemporaryDirectory(prefix="r3cli alignment config ") as temporary:
            config = _configuration_file(temporary, settings)
            with RunningSession(self, config=config) as session:
                session.send("open", output="stderr")
                session.send(
                    "show",
                    inputs=[
                        _description(_line("Default")),
                        _description({**_line("Override"), "alignment": "left"}),
                        _alignment_report(),
                    ],
                )
                session.send("close-session")
                stderr = session.expect_exit()

        lines = stderr.strip("\r\n").splitlines()
        self.assertEqual("Default".rjust(80), lines[0])
        self.assertEqual("Override", lines[1])
        self.assertEqual("  ".join(("Name".rjust(8), "ID".rjust(5), "Pin".rjust(6))), lines[2])
        self.assertIn(lines[3], ("─" * 23, "-" * 23))
        self.assertEqual("  ".join(("X".rjust(8), "12".ljust(5), "56".rjust(6))), lines[4])
        self.assertEqual("LongName  98765  987654", lines[5])

    def test_toml_configuration_rejects_bad_files_without_protocol_output(self):
        cases = [
            ("bad value", '[output]\ncharacters = "legacy"\n', "output.characters"),
            ("bad syntax", "[output\n", None),
        ]
        for name, config_text, invalid_key in cases:
            with self.subTest(case=name), TemporaryDirectory(prefix="r3cli invalid config ") as temporary:
                config = _configuration_file(temporary, config_text).resolve()
                process = subprocess.run(
                    [*self.command, "--session", "--config", str(config)],
                    input=b'{"version":1,"id":1,"op":"open","output":"stderr"}\n',
                    capture_output=True,
                    env=self.environment,
                    timeout=TIMEOUT,
                    check=False,
                )
                self.assertNotEqual(0, process.returncode)
                self.assertEqual(b"", process.stdout)
                stderr = process.stderr.decode("utf-8").replace("\\", "/").casefold()
                self.assertIn(config.as_posix().casefold(), stderr)
                if invalid_key:
                    self.assertIn(invalid_key, stderr)
