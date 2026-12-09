"""Run the same acceptance scenarios against installed Dropcheck consumers."""

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import unittest
import xml.etree.ElementTree as ET
from base64 import b64encode
from datetime import datetime, time
from pathlib import Path
from tempfile import TemporaryDirectory

from artifacts import ArtifactCache, ROOT, nuget_source, python_key
from fixtures import make_fixtures

EXAMPLE = Path(__file__).resolve().parents[1]
SCHEMAS = ROOT / "docs" / "schemas"
LANGUAGES = ("csharp", "python", "powershell", "nushell")
TIMEOUT = 45


def load_validator(filename):
    from jsonschema import Draft202012Validator

    return Draft202012Validator(
        json.loads((SCHEMAS / filename).read_text(encoding="utf-8"))
    )


def build_csharp(options, bundle, directory, env):
    directory.mkdir(parents=True, exist_ok=True)
    project = EXAMPLE / "csharp" / "Dropcheck.csproj"
    artifacts = directory / "dotnet"
    restore_config = directory / "NuGet.Config"
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="bundle", value=str(bundle / "dotnet"))
    ET.SubElement(sources, "add", key="dependencies", value=nuget_source(options.nuget_source))
    mapping = ET.SubElement(config, "packageSourceMapping")
    ET.SubElement(ET.SubElement(mapping, "packageSource", key="bundle"), "package", pattern="R3Cli")
    ET.SubElement(ET.SubElement(mapping, "packageSource", key="dependencies"), "package", pattern="*")
    ET.ElementTree(config).write(restore_config, encoding="utf-8", xml_declaration=True)
    subprocess.run(
        [options.dotnet, "build", str(project), "-c", "Release", "--artifacts-path", str(artifacts),
         f"-p:RestoreConfigFile={restore_config}", "-p:NuGetAudit=false", "--nologo", "-v:q"],
        cwd=ROOT, check=True, env=dict(env, NUGET_PACKAGES=str(directory / "nuget-packages")), timeout=120,
    )
    (binary,) = (artifacts / "bin").glob("*/release/Dropcheck.dll")
    return binary


def install_python(bundle, wheelhouse, packages, env):
    (wheel,) = (bundle / "python").glob("r3_cli-*.whl")
    subprocess.run(
        [sys.executable, "-B", "-m", "pip", "--isolated", "install", "--no-index",
         "--find-links", str(wheelhouse.resolve(strict=True)), "--target", str(packages),
         "--disable-pip-version-check", "-q", str(wheel)],
        check=True, env=env, timeout=120,
    )


def bootstrap(options, directory, *, cache=None, key=None, demo=False):
    bundle = options.bundle.resolve(strict=True)
    env = dict(os.environ)
    env.update(
        PYTHONUTF8="1",
        PYTHONDONTWRITEBYTECODE="1",
        R3CLI_BUNDLE=str(bundle),
        R3CLI_DOTNET=options.dotnet,
        R3CLI_BRIDGE=str(bundle / "bin" / "R3Cli.Bridge.dll"),
    )
    for setting in ("PYTHONPATH", "PYTHONHOME"):
        env.pop(setting, None)
    if not demo:
        env["NO_COLOR"] = "1"
        env.pop("R3CLI_CONFIG", None)
    if options.language == "csharp":
        if cache is None:
            binary = build_csharp(options, bundle, directory, env)
        else:
            def prepare(target):
                binary = build_csharp(options, bundle, directory, env)
                shutil.copytree(binary.parent, target)

            binary = cache.prepare(f"csharp-{key}", "C# Dropcheck", prepare) / "Dropcheck.dll"
        return [options.dotnet, str(binary)], env
    if options.language == "python":
        if cache is None:
            packages = directory / "python site"
            install_python(bundle, options.wheelhouse, packages, env)
        else:
            packages = cache.prepare(
                f"python-{python_key()}-{key}", "Python Dropcheck",
                lambda target: install_python(bundle, options.wheelhouse, target, env),
            )
        env["PYTHONPATH"] = str(packages)
        return [sys.executable, "-B", str(EXAMPLE / "python" / "dropcheck.py")], env
    if options.language == "powershell":
        return [
            options.pwsh, "-NoLogo", "-NoProfile", "-File",
            str(EXAMPLE / "powershell" / "Dropcheck.ps1"),
        ], env

    apphost = "nu_plugin_r3cli.exe" if os.name == "nt" else "nu_plugin_r3cli"
    env["NU_LIB_DIRS"] = str(bundle / "nushell" / "r3cli")
    return [
        options.nu, "--no-config-file", "--plugin-config", str(directory / "plugins.msgpackz"),
        "--plugins", str(bundle / "bin" / apphost), str(EXAMPLE / "nushell" / "dropcheck.nu"),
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
    def invoke(self, *arguments, status=0, config=None, **environment):
        env = dict(self.env, **environment)
        if config is not None:
            env["R3CLI_CONFIG"] = str(config)
        result = subprocess.run(
            [*self.command, *map(str, arguments)],
            capture_output=True,
            encoding="utf-8",
            timeout=TIMEOUT,
            cwd=self.scratch,
            env=env,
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
        if self.language == "csharp":
            self.assertIn("caf\u00e9 notes.txt", result.stderr)
        if self.language in {"powershell", "nushell"}:
            redirected = self.invoke("verify", self.fixtures / "valid" / "manifest.json",
                                     DROPCHECK_HUMAN_OUTPUT="stdout")
            self.assertEqual("", redirected.stderr)
            self.assertIn("Field report", redirected.stdout)
            self.assertNotIn("\x1b", redirected.stdout)

    def require_configuration_api(self):
        if self.language not in {"csharp", "python", "powershell"}:
            self.skipTest("This adapter does not provide the configuration convenience API")

    def test_environment_configuration_uses_defaults_when_blank(self):
        self.require_configuration_api()
        manifest = self.fixtures / "valid" / "manifest.json"
        baseline = self.invoke("inspect", manifest)
        self.assertIn("Field report", baseline.stderr)
        self.assertEqual("", baseline.stdout)

        for configuration in ("", " \t "):
            with self.subTest(configuration=configuration):
                result = self.invoke("inspect", manifest, config=configuration)
                self.assertEqual("", result.stdout)
                self.assertEqual(baseline.stderr, result.stderr)

    def test_environment_configuration_loads_absolute_and_relative_paths(self):
        self.require_configuration_api()
        manifest = self.fixtures / "valid" / "manifest.json"
        directory = self.scratch / "configuration files"
        directory.mkdir()
        configuration = directory / "no outer spacing.toml"
        configuration.write_text(
            "[output]\nmultiline-spacing = false\n", encoding="utf-8"
        )

        baseline = self.invoke("inspect", manifest)
        self.assertTrue(baseline.stderr.startswith("\n"))
        for path in (configuration, configuration.relative_to(self.scratch)):
            with self.subTest(path=path):
                result = self.invoke("inspect", manifest, config=path)
                self.assertEqual("", result.stdout)
                self.assertIn("Field report", result.stderr)
                self.assertFalse(result.stderr.startswith("\n"))

    def test_environment_configuration_reports_invalid_or_unreadable_files(self):
        self.require_configuration_api()
        manifest = self.fixtures / "valid" / "manifest.json"
        invalid = self.scratch / "invalid-config.toml"
        invalid.write_text('[output]\ncolour = "unknown"\n', encoding="utf-8")
        malformed = self.scratch / "malformed-config.toml"
        malformed.write_text('[output\ncolour = "never"\n', encoding="utf-8")
        missing = self.scratch / "missing-config.toml"

        for configuration in (invalid, malformed, missing):
            with self.subTest(configuration=configuration):
                result = self.invoke(
                    "inspect", manifest, config=configuration, status=2
                )
                self.assertEqual("", result.stdout)
                self.assertIn("Dropcheck.InvalidArguments", result.stderr)
                self.assertIn(configuration.name, result.stderr)
                self.assertNotIn("Field report", result.stderr)

    def test_environment_configuration_does_not_affect_machine_output(self):
        self.require_configuration_api()
        manifest = self.fixtures / "valid" / "manifest.json"
        invalid = self.scratch / "unused-config.toml"
        invalid.write_text('[output]\ncolour = "unknown"\n', encoding="utf-8")

        for output_format in ("data", "presentation"):
            with self.subTest(output_format=output_format):
                arguments = ("inspect", manifest, "--format", output_format)
                baseline = self.invoke(*arguments)
                result = self.invoke(*arguments, config=invalid)
                self.assertEqual("", result.stderr)
                self.assertEqual(baseline.stdout, result.stdout)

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
        if self.language in {"csharp", "python"}:
            failed_read = self.invoke("verify", title_manifest, status=2)
            self.assertEqual("", failed_read.stdout)
            self.assertRegex(failed_read.stderr, r"[×x] Read manifest")
            self.assertIn("Dropcheck.InvalidManifest", failed_read.stderr)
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

    def test_short_terminal_leaves_one_final_summary(self):
        if not self.terminal or self.language not in {"csharp", "python", "powershell", "nushell"}:
            self.skipTest("Requires Windows ConPTY and a v2 or native session")
        from pyte import HistoryScreen, Stream
        from winpty import Backend, PtyProcess

        delivery = self.scratch / "short terminal with one failed file"
        shutil.copytree(self.fixtures / "paced", delivery)
        (delivery / "images" / "image 04.bin").unlink()
        configuration = self.scratch / "short-terminal.toml"
        configuration.write_text('[output]\ncharacters = "unicode"\n', encoding="utf-8")
        env = dict(self.env, R3CLI_CONFIG=str(configuration), TERM="xterm-256color",
                   TERM_PROGRAM="vscode", COLORTERM="truecolor")
        env.pop("NO_COLOR", None)
        env.pop("CI", None)

        success = (self.fixtures / "paced", 0, "\u2713")
        failure = (delivery, 1, "\u00d7")
        cases = ((10, *success), (10, *failure), (6, *success), (6, *failure))
        for height, sample, status, marker in cases:
            with self.subTest(height=height, exit_code=status):
                width = 106
                screen = HistoryScreen(width, height, history=512)
                stream = Stream(screen)
                argv = [*self.command, "verify", str(sample / "manifest.json"), "--pace-ms", "120"]
                if self.language in {"powershell", "nushell"}:
                    env["DROPCHECK_HUMAN_OUTPUT"] = "stdout"
                    errors = self.scratch / f"stderr-{height}-{status}.txt"
                    driver = ("import subprocess, sys\n"
                              "with open(sys.argv[1], 'wb') as errors:\n"
                              "    raise SystemExit(subprocess.call(sys.argv[2:], stderr=errors))")
                    argv = [sys.executable, "-B", "-c", driver, str(errors), *argv]
                chunks = []
                terminal = PtyProcess.spawn(
                    argv,
                    cwd=str(self.scratch), env=env, dimensions=(height, width), backend=Backend.ConPTY,
                )
                try:
                    terminal.fileobj.settimeout(TIMEOUT)
                    while True:
                        try:
                            chunk = terminal.read(8192)
                            chunks.append(chunk)
                            stream.feed(chunk)
                        except EOFError:
                            break
                    self.assertEqual(status, terminal.exitstatus)
                finally:
                    terminal.close(force=True)

                rows = ["".join(line[column].data for column in range(width)) for line in screen.history.top]
                rows.extend(screen.display)
                lines = [row.strip() for row in rows]
                transcript = "\n".join(line for line in lines if line)
                if self.language in {"powershell", "nushell"}:
                    self.assertEqual("", errors.read_text(encoding="utf-8"))
                    raw = "".join(chunks)
                    self.assertGreaterEqual(len(set(re.findall(r"[\u2801-\u28ff]", raw))), 2, raw)
                    self.assertRegex(raw, r"\x1b\[[0-9;:]*(?:3[0-8]|9[0-7])(?:[;:]\d+)*m")
                    self.assertNotIn("Current file", transcript)
                title = "Verify delivery" if self.language == "powershell" else "Verification"
                self.assertEqual(1, lines.count(title), transcript)
                self.assertEqual(1, lines.count("\u2713 Read manifest"), transcript)
                self.assertEqual(1, lines.count("\u2713 Summarize"), transcript)
                check_lines = [line for line in lines if "Check files" in line]
                self.assertEqual(1, len(check_lines), transcript)
                self.assertTrue(check_lines[0].startswith(f"{marker} Check files 10/10 files"), transcript)
                self.assertNotRegex(transcript, r"[\u2801-\u28ff\u25cb]\s+(?:Read manifest|Check files|Summarize|Verify delivery)")
                self.assertIn("image 09.bin", transcript)
                if self.language in {"powershell", "nushell"} and status == 1:
                    self.assertIn("image 04.bin", transcript)
                    self.assertIn("missing", transcript.lower())

    def test_interactive_verification(self):
        if not self.terminal:
            self.skipTest(
                "Pass --terminal to exercise the application through Windows ConPTY"
            )
        from winpty import Backend, PtyProcess

        configuration = self.scratch / "terminal.toml"
        native_console = self.language in {"csharp", "python"}
        settings = '[output]\ncharacters = "unicode"\n'
        if not native_console:
            settings += 'colour = "never"\nmotion = "always"\n'
        configuration.write_text(settings, encoding="utf-8")
        env = dict(self.env, R3CLI_CONFIG=str(configuration))
        if native_console:
            env.pop("NO_COLOR", None)
            env.pop("CI", None)
            env.update(TERM="xterm-256color", TERM_PROGRAM="vscode", COLORTERM="truecolor")
        argv = [
            *self.command,
            "verify",
            str(self.fixtures / "paced" / "manifest.json"),
            "--pace-ms",
            "165",
        ]
        observations = self.scratch / "terminal progress.json"
        if native_console:
            # Exercise an already-scrolled terminal, with Windows VT initially disabled.
            driver = """
import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import subprocess
import sys
import time

class Coord(ctypes.Structure):
    _fields_ = [("x", ctypes.c_short), ("y", ctypes.c_short)]

console = ctypes.WinDLL("kernel32", use_last_error=True)
console.GetStdHandle.restype = wintypes.HANDLE
console.GetConsoleMode.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
console.SetConsoleMode.argtypes = [wintypes.HANDLE, wintypes.DWORD]
console.ReadConsoleOutputCharacterW.argtypes = [
    wintypes.HANDLE, wintypes.LPWSTR, wintypes.DWORD, Coord, ctypes.POINTER(wintypes.DWORD),
]
output = console.GetStdHandle(-12)
mode = wintypes.DWORD()
if not console.GetConsoleMode(output, ctypes.byref(mode)):
    raise ctypes.WinError(ctypes.get_last_error())
initial_mode = mode.value & ~0x000C
if not console.SetConsoleMode(output, initial_mode):
    raise ctypes.WinError(ctypes.get_last_error())
if not console.SetConsoleOutputCP(437):
    raise ctypes.WinError(ctypes.get_last_error())

width, height = 54, 22
for row in range(height + 3):
    print(f"Previous terminal output {row}", flush=True)

observations = []
read_completed = False
live_metrics = False
with subprocess.Popen(sys.argv[2:]) as child:
    while child.poll() is None:
        buffer = ctypes.create_unicode_buffer(width * height)
        count = wintypes.DWORD()
        if not console.ReadConsoleOutputCharacterW(
            output, buffer, len(buffer), Coord(0, 0), ctypes.byref(count)
        ):
            raise ctypes.WinError(ctypes.get_last_error())
        screen = buffer[:count.value]
        observations.append([screen.count("Verify delivery"), screen.count("Current file")])
        if "Verify delivery" in screen:
            live_metrics |= all(label in screen for label in ("Completion", "Elapsed", "Read rate"))
            read_completed |= ("\u2713 Read manifest" in screen
                               and not any(chr(frame) + " Read manifest" in screen
                                           for frame in range(0x2801, 0x2900)))
        time.sleep(0.045)

Path(sys.argv[1]).write_text(json.dumps({
    "counts": observations,
    "readCompleted": read_completed,
    "liveMetrics": live_metrics,
}), encoding="utf-8")
if not console.GetConsoleMode(output, ctypes.byref(mode)) or mode.value != initial_mode:
    raise RuntimeError("The application changed the console output mode.")
if console.GetConsoleOutputCP() != 437:
    raise RuntimeError("The application changed the console output code page.")
raise SystemExit(child.returncode)
"""
            argv = [sys.executable, "-B", "-c", driver, str(observations), *argv]

        terminal = PtyProcess.spawn(
            argv,
            cwd=str(self.scratch),
            env=env,
            dimensions=(22 if native_console else 32, 54),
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
            self.assertEqual(0, terminal.exitstatus, "".join(chunks)[-4000:])
        finally:
            terminal.close(force=True)
        output = "".join(chunks)
        if native_console:
            with self.subTest("automatic colour"):
                colours = set(re.findall(r"\x1b\[([0-9;:]+)m", output))
                self.assertTrue(
                    any(re.search(r"(?:^|;)(?:3[0-8]|9[0-7])(?:[;:]|$)", style) for style in colours),
                    f"Expected a terminal foreground colour, got SGR styles {sorted(colours)}",
                )
            with self.subTest("in-place progress"):
                result = json.loads(observations.read_text(encoding="utf-8"))
                self.assertTrue(result["readCompleted"], "The manifest spinner must be replaced with a tick.")
                self.assertTrue(result["liveMetrics"], "Progress metrics should be visible during verification.")
                counts = result["counts"]
                observed = sorted({tuple(count) for count in counts})
                self.assertGreaterEqual(counts.count([1, 1]), 3, observed)
                self.assertFalse(any(progress > 1 or current > 1 for progress, current in counts), observed)
        frames = set(re.findall(r"[\u2801-\u28ff]", output))
        self.assertGreaterEqual(
            len(frames), 2, "The default timed spinner did not visibly change"
        )
        visible = re.sub(r"\x1b\[[0-?]*[ -/]*[@-~]", "", output)
        if self.language == "powershell":
            for label in ("Current file", "Completion", "Read rate", "0/10 files", "9/10 files"):
                self.assertIn(label, visible, f"Live progress did not show {label!r}")
        for text in ("Check files", "Summarize", "image 09.bin"):
            self.assertIn(text, visible)
        if native_console:
            self.assertRegex(visible, "\u2713" r" Check files\s+10/10 files")
            self.assertIn("\u2713 Summarize", visible)


def run_language(options, *, cache=None, key=None):
    if options.language == "powershell" or (os.name == "nt" and not options.demo):
        options.pwsh = resolve_executable(options.pwsh, "PowerShell")
    if options.language == "nushell":
        options.nu = resolve_executable(options.nu, "Nushell")
    print(f"\n=== Dropcheck: {options.language} ===", flush=True)
    with TemporaryDirectory(prefix="Dropcheck acceptance ") as temporary:
        root = Path(temporary)
        fixtures = root / "example deliveries"
        manifest, _, _ = make_fixtures(fixtures)
        command, env = bootstrap(options, root, cache=cache, key=key, demo=options.demo)
        if options.demo:
            sample = fixtures / "paced" / "manifest.json"
            result = subprocess.run([*command, "verify", str(sample), "--pace-ms", "250"], env=env)
            return result.returncode if result.returncode >= 0 else 128 - result.returncode

        Acceptance.terminal = options.terminal
        Acceptance.language = options.language
        Acceptance.pwsh = options.pwsh
        Acceptance.scratch = root
        Acceptance.fixtures = fixtures
        Acceptance.manifest = manifest
        Acceptance.data_validator = load_validator("structured-result-v1.schema.json")
        Acceptance.presentation_validator = load_validator("presentation-component-v1.schema.json")
        Acceptance.command, Acceptance.env = command, env
        suite = unittest.defaultTestLoader.loadTestsFromTestCase(Acceptance)
        return 0 if unittest.TextTestRunner(verbosity=2).run(suite).wasSuccessful() else 1


def resolve_executable(command, label):
    executable = shutil.which(command)
    if executable is None:
        raise ValueError(f"{label} executable {command!r} was not found. Use PATH or the corresponding option.")
    return str(Path(executable).resolve())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--language", choices=(*LANGUAGES, "all"), required=True)
    parser.add_argument("--demo", action="store_true", help="Run a paced verification instead of the tests")
    parser.add_argument("--bundle", type=Path, help="Reuse a staged bundle instead of building one")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--nu", default="nu")
    parser.add_argument("--pwsh", default="pwsh")
    parser.add_argument("--nuget-source", type=Path, help="Use a local C# dependency feed instead of NuGet.org")
    parser.add_argument("--wheelhouse", type=Path, help="Use local Python runtime wheels instead of downloading them")
    parser.add_argument("--terminal", action="store_true", help="Add the Windows ConPTY test")
    arguments = parser.parse_args()
    if arguments.terminal and (arguments.demo or os.name != "nt"):
        parser.error("--terminal requires a Windows acceptance run")
    languages = LANGUAGES if arguments.language == "all" else (arguments.language,)
    try:
        arguments.dotnet = resolve_executable(arguments.dotnet, ".NET")
        cache = ArtifactCache()
        key = None
        if arguments.bundle is None:
            arguments.bundle, key = cache.bundle(arguments.dotnet)
        else:
            arguments.bundle = arguments.bundle.resolve(strict=True)
        if not arguments.demo:
            cache.test_dependencies(arguments.terminal)
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
        print(f"Dropcheck setup: {error}", file=sys.stderr)
        return 2

    status = 0
    for language in languages:
        options = argparse.Namespace(**vars(arguments))
        options.language = language
        reusable = key is not None and options.nuget_source is None and options.wheelhouse is None
        try:
            if language == "python" and options.wheelhouse is None:
                options.wheelhouse = cache.wheelhouse(options.bundle)
            result = run_language(options, cache=cache if reusable else None, key=key)
        except (OSError, ValueError, RuntimeError, ImportError, subprocess.SubprocessError) as error:
            print(f"Dropcheck ({language}): {error}", file=sys.stderr)
            result = 2
        status = max(status, result)
    return status


if __name__ == "__main__":
    raise SystemExit(main())
