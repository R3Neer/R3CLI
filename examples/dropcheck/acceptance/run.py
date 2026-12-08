"""Run the same acceptance scenarios against installed Dropcheck consumers."""

import argparse
import json
import os
import re
import subprocess
import sys
import unittest
from base64 import b64encode
from datetime import datetime, time
from pathlib import Path
from tempfile import TemporaryDirectory

from fixtures import make_fixtures
from jsonschema import Draft202012Validator

EXAMPLE = Path(__file__).resolve().parents[1]
SCHEMAS = EXAMPLE.parents[1] / "docs" / "schemas"
LANGUAGES = ("csharp", "python", "powershell", "nushell")
TIMEOUT = 45


def load_validator(filename):
    return Draft202012Validator(
        json.loads((SCHEMAS / filename).read_text(encoding="utf-8"))
    )


def bootstrap(options, directory):
    bundle = options.bundle.resolve(strict=True)
    env = dict(os.environ)
    env.update(
        PYTHONUTF8="1",
        PYTHONDONTWRITEBYTECODE="1",
        NO_COLOR="1",
        R3CLI_BUNDLE=str(bundle),
        R3CLI_DOTNET=options.dotnet,
        R3CLI_BRIDGE=str(bundle / "bin" / "R3Cli.Bridge.dll"),
    )
    for key in ("R3CLI_CONFIG", "PYTHONPATH", "PYTHONHOME"):
        env.pop(key, None)
    if options.language == "csharp":
        project = EXAMPLE / "csharp" / "Dropcheck.csproj"
        artifacts = directory / "dotnet"
        subprocess.run(
            [
                options.dotnet,
                "build",
                str(project),
                "-c",
                "Release",
                "--artifacts-path",
                str(artifacts),
                "--source",
                str(bundle / "dotnet"),
                "--source",
                str(options.nuget_source.resolve()),
                "-p:NuGetAudit=false",
                "--nologo",
                "-v:q",
            ],
            check=True,
            env=env,
            timeout=120,
        )
        (binary,) = (artifacts / "bin").glob("*/release/Dropcheck.dll")
        return [options.dotnet, str(binary)], env
    if options.language == "python":
        packages = directory / "python site"
        (wheel,) = (bundle / "python").glob("r3_cli-*.whl")
        subprocess.run(
            [
                sys.executable,
                "-B",
                "-m",
                "pip",
                "--isolated",
                "install",
                "--no-index",
                "--find-links",
                str(options.wheelhouse.resolve()),
                "--target",
                str(packages),
                "--disable-pip-version-check",
                "-q",
                str(wheel),
            ],
            check=True,
            env=env,
            timeout=120,
        )
        env["PYTHONPATH"] = str(packages)
        return [sys.executable, "-B", str(EXAMPLE / "python" / "dropcheck.py")], env
    if options.language == "powershell":
        return [
            options.pwsh,
            "-NoLogo",
            "-NoProfile",
            "-File",
            str(EXAMPLE / "powershell" / "Dropcheck.ps1"),
        ], env

    apphost = "nu_plugin_r3cli.exe" if os.name == "nt" else "nu_plugin_r3cli"
    env["NU_LIB_DIRS"] = str(bundle / "nushell" / "r3cli")
    return [
        options.nu,
        "--no-config-file",
        "--plugins",
        str(bundle / "bin" / apphost),
        str(EXAMPLE / "nushell" / "dropcheck.nu"),
    ], env


def tags(document):
    if isinstance(document, dict):
        if isinstance(document.get("kind"), str):
            yield document["kind"]
        for item in document.values():
            yield from tags(item)
    elif isinstance(document, list):
        for item in document:
            yield from tags(item)


def tagged(kind, value):
    return {"$type": kind, "value": value}


def filesystem_snapshot(delivery):
    return {
        path.relative_to(delivery).as_posix(): path.read_bytes()
        for path in delivery.rglob("*")
        if path.is_file()
    }


class Acceptance(unittest.TestCase):
    def invoke(self, *arguments, status=0):
        result = subprocess.run(
            [*self.command, *map(str, arguments)],
            capture_output=True,
            encoding="utf-8",
            timeout=TIMEOUT,
            cwd=self.scratch,
            env=self.env,
        )
        self.assertEqual(
            status, result.returncode, f"{arguments}\n{result.stdout}\n{result.stderr}"
        )
        return result

    def assert_data(self, result, operation, kind, expected_files):
        self.assertEqual("", result.stderr, result.stderr)
        document = json.loads(result.stdout)
        self.data_validator.validate(document)
        data = document["data"]
        self.assertEqual(
            (operation, kind, "Field report"),
            (data["operation"], data["kind"], data["title"]),
        )
        self.assertEqual(tagged("semver", "1.2.0"), data["release"])
        self.assertEqual(tagged("calendar-date", "2026-12-10"), data["deliveryDate"])
        cutoff = data["cutoff"]
        self.assertEqual("time-of-day", cutoff["$type"])
        self.assertEqual(time(17, 30), time.fromisoformat(cutoff["value"]))
        timestamp = data["createdAt"]
        self.assertEqual("timestamp", timestamp["$type"])
        expected_timestamp = datetime.fromisoformat("2026-12-08T14:30:00+01:00")
        self.assertEqual(expected_timestamp, datetime.fromisoformat(timestamp["value"]))
        self.assertEqual(
            expected_timestamp.utcoffset(),
            datetime.fromisoformat(timestamp["value"]).utcoffset(),
        )
        self.assertEqual(
            tagged("bytesize", sum(file["size"] for file in self.manifest["files"])),
            data["totalSize"],
        )
        self.assertEqual(
            [
                {
                    "path": file["path"],
                    "size": tagged("bytesize", file["size"]),
                    "sha256": tagged(
                        "binary",
                        b64encode(bytes.fromhex(file["sha256"])).decode("ascii"),
                    ),
                    "kind": state,
                    "code": code,
                }
                for file, (state, code) in zip(
                    self.manifest["files"], expected_files, strict=True
                )
            ],
            data["files"],
        )

    def test_inspection_is_based_on_the_manifest(self):
        result = self.invoke(
            "inspect", self.fixtures / "issues" / "manifest.json", "--format", "data"
        )
        self.assert_data(result, "inspect", "inspection", [("declared", None)] * 3)

    def test_valid_verification_matches_the_package_contents(self):
        directory = self.fixtures / "valid"
        before = filesystem_snapshot(directory)
        result = self.invoke("verify", directory / "manifest.json", "--format", "data")
        self.assert_data(result, "verify", "verified", [("verified", None)] * 3)
        self.assertEqual(before, filesystem_snapshot(directory))

    def test_mismatch_and_absence_are_reported_in_manifest_order(self):
        result = self.invoke(
            "verify",
            self.fixtures / "issues" / "manifest.json",
            "--format",
            "data",
            status=1,
        )
        self.assert_data(
            result,
            "verify",
            "issues",
            [
                ("mismatch", "File.SizeMismatch"),
                ("mismatch", "File.HashMismatch"),
                ("missing", "File.Missing"),
            ],
        )

    def test_static_presentation_export_uses_the_component_schema(self):
        for operation, fixture, status in (
            ("inspect", "valid", 0),
            ("verify", "issues", 1),
        ):
            with self.subTest(operation=operation):
                result = self.invoke(
                    operation,
                    self.fixtures / fixture / "manifest.json",
                    "--format",
                    "presentation",
                    status=status,
                )
                self.assertEqual("", result.stderr, result.stderr)
                document = json.loads(result.stdout)
                self.presentation_validator.validate(document)
                self.assertEqual("view", document["component"]["kind"])
                self.assertTrue(
                    {"banner", "section", "table", "tree", "field"}
                    <= set(tags(document))
                )
                if fixture == "issues":
                    self.assertIn("diagnostic", set(tags(document)))

    def test_readable_output_is_on_stderr_and_respects_redirection(self):
        result = self.invoke("inspect", self.fixtures / "valid" / "manifest.json")
        self.assertEqual("", result.stdout)
        for text in ("Field report", "report.txt", "overview.txt", "2 KiB"):
            self.assertIn(text, result.stderr)
        self.assertNotIn("\x1b", result.stderr)

    def test_live_and_compact_verification_complete_when_redirected(self):
        for options in ((), ("--compact",)):
            with self.subTest(options=options):
                result = self.invoke(
                    "verify",
                    self.fixtures / "paced" / "manifest.json",
                    "--pace-ms",
                    "5",
                    *options,
                )
                self.assertEqual("", result.stdout)
                for text in ("Check files", "Summarize", "image 09.bin"):
                    self.assertIn(text, result.stderr)
                self.assertNotIn("\x1b", result.stderr)

    def test_invalid_inputs_report_diagnostics_without_polluting_stdout(self):
        title_manifest = self.scratch / "invalid title.json"
        title_manifest.write_text(
            json.dumps({**self.manifest, "title": "Field\nreport"}), encoding="utf-8"
        )
        result = self.invoke("inspect", title_manifest, "--format", "data", status=2)
        self.assertEqual("", result.stdout)
        self.assertIn("Dropcheck.InvalidManifest", result.stderr)
        cases = [
            (
                ("inspect", self.fixtures / "invalid.json", "--format", "data"),
                "Dropcheck.InvalidManifest",
            ),
            (
                (
                    "verify",
                    self.fixtures / "valid" / "manifest.json",
                    "--pace-ms",
                    "-1",
                ),
                "Dropcheck.InvalidArguments",
            ),
            (("help", "verify", "nonexistent"), "Dropcheck.InvalidArguments"),
            (("explain", "File.Unknown"), "Dropcheck.UnknownDiagnostic"),
        ]
        for arguments, code in cases:
            with self.subTest(arguments=arguments):
                result = self.invoke(*arguments, status=2)
                self.assertEqual("", result.stdout)
                self.assertIn(code, result.stderr)

    def test_authored_help_and_diagnostic_examples(self):
        root = self.invoke("help")
        self.assertEqual("", root.stdout)
        self.assertIn("inspect", root.stderr)
        self.assertIn("verify", root.stderr)
        for arguments in ((), ("--help",), ("-h",)):
            with self.subTest(arguments=arguments):
                alias = self.invoke(*arguments)
                self.assertEqual(root.stderr, alias.stderr)
                self.assertEqual("", alias.stdout)
        selection = self.invoke("help", "verify", "examples", "options")
        self.assertEqual("", selection.stdout)
        self.assertIn("Options", selection.stderr)
        self.assertIn("Examples", selection.stderr)
        self.assertLess(
            selection.stderr.index("Options"), selection.stderr.index("Examples")
        )
        self.assertNotIn("Subcommands", selection.stderr)
        diagnostic = self.invoke("explain", "File.HashMismatch")
        self.assertEqual("", diagnostic.stdout)
        self.assertIn("File.HashMismatch", diagnostic.stderr)

    def test_links_do_not_escape_the_delivery(self):
        manifest = self.fixtures / "valid" / "manifest.json"
        linked_delivery = self.fixtures / "linked"
        linked_delivery.mkdir()
        (linked_delivery / "manifest.json").write_text(
            manifest.read_text(encoding="utf-8"), encoding="utf-8"
        )
        outside = self.scratch / "outside payload"
        outside.mkdir()
        (outside / "overview.txt").write_bytes(b"map data\n")
        linked_directory = linked_delivery / "maps"
        if os.name == "nt":
            env = dict(
                self.env,
                DROPCHECK_TEST_LINK=str(linked_directory),
                DROPCHECK_TEST_TARGET=str(outside),
            )
            result = subprocess.run(
                [
                    self.pwsh,
                    "-NoProfile",
                    "-Command",
                    "$ErrorActionPreference = 'Stop'; "
                    "New-Item -ItemType Junction -Path $env:DROPCHECK_TEST_LINK "
                    "-Target $env:DROPCHECK_TEST_TARGET | Out-Null",
                ],
                env=env,
                capture_output=True,
                encoding="utf-8",
                timeout=TIMEOUT,
            )
            self.assertEqual(0, result.returncode, result.stderr)
        else:
            linked_directory.symlink_to(outside, target_is_directory=True)
        result = self.invoke(
            "verify", linked_delivery / "manifest.json", "--format", "data", status=1
        )
        self.assert_data(
            result,
            "verify",
            "issues",
            [
                ("missing", "File.Missing"),
                ("unreadable", "File.Unreadable"),
                ("unreadable", "File.Unreadable"),
            ],
        )

    def test_interactive_verification(self):
        if not self.terminal:
            self.skipTest(
                "Pass --terminal to exercise the application through Windows ConPTY"
            )
        from winpty import Backend, PtyProcess

        configuration = self.scratch / "terminal.toml"
        configuration.write_text(
            '[output]\ncolour = "never"\nmotion = "always"\ncharacters = "unicode"\n',
            encoding="utf-8",
        )
        env = dict(self.env, R3CLI_CONFIG=str(configuration))
        argv = [
            *self.command,
            "verify",
            str(self.fixtures / "paced" / "manifest.json"),
            "--pace-ms",
            "165",
        ]
        terminal = PtyProcess.spawn(
            argv,
            cwd=str(self.scratch),
            env=env,
            dimensions=(32, 54),
            backend=Backend.ConPTY,
        )
        try:
            terminal.fileobj.settimeout(TIMEOUT)
            chunks = []
            while True:
                try:
                    chunks.append(terminal.read(8192))
                except EOFError:
                    break
            self.assertEqual(0, terminal.exitstatus)
        finally:
            terminal.close(force=True)
        output = "".join(chunks)
        frames = set(re.findall(r"[\u2801-\u28ff]", output))
        self.assertGreaterEqual(
            len(frames), 2, "The default timed spinner did not visibly change"
        )
        visible = re.sub(r"\x1b\[[0-?]*[ -/]*[@-~]", "", output)
        for text in ("Check files", "Summarize", "image 09.bin"):
            self.assertIn(text, visible)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bundle", type=Path, required=True)
    parser.add_argument("--language", choices=LANGUAGES, required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--nu", default="nu")
    parser.add_argument("--pwsh", default="pwsh")
    parser.add_argument("--nuget-source", type=Path)
    parser.add_argument("--wheelhouse", type=Path)
    parser.add_argument(
        "--terminal", action="store_true", help="Run the Windows ConPTY smoke test"
    )
    arguments = parser.parse_args()
    if arguments.language == "csharp" and arguments.nuget_source is None:
        parser.error("--nuget-source is required for C#")
    if arguments.language == "python" and arguments.wheelhouse is None:
        parser.error("--wheelhouse is required for Python")
    Acceptance.terminal = arguments.terminal
    Acceptance.pwsh = arguments.pwsh
    with TemporaryDirectory(prefix="Dropcheck acceptance ") as temporary:
        root = Path(temporary)
        Acceptance.scratch = root
        Acceptance.fixtures = root / "example deliveries"
        Acceptance.manifest, _, _ = make_fixtures(Acceptance.fixtures)
        Acceptance.data_validator = load_validator("structured-result-v1.schema.json")
        Acceptance.presentation_validator = load_validator(
            "presentation-component-v1.schema.json"
        )
        Acceptance.command, Acceptance.env = bootstrap(arguments, root)
        suite = unittest.defaultTestLoader.loadTestsFromTestCase(Acceptance)
        return (
            0 if unittest.TextTestRunner(verbosity=2).run(suite).wasSuccessful() else 1
        )


if __name__ == "__main__":
    raise SystemExit(main())
