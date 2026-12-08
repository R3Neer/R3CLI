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
from base64 import b64encode
import json
import os
from pathlib import Path
from queue import Empty, Queue
import re
import subprocess
import sys
from tempfile import TemporaryDirectory, TemporaryFile
from threading import Thread
from time import monotonic, sleep
import unittest

try:
    from jsonschema import Draft202012Validator
    from referencing import Registry, Resource
except ImportError:
    Draft202012Validator = None

try:
    from winpty import Backend, PTY
except ImportError:
    PTY = None


SCHEMA_NAMES = {
    "adapter-session-v1.schema.json": "urn:r3cli:adapter-session:v1",
    "component-input-v1.schema.json": "urn:r3cli:component-input:v1",
    "structured-result-v1.schema.json": "urn:r3cli:structured-result:v1",
    "presentation-component-v1.schema.json": "urn:r3cli:presentation-component:v1",
}
SESSION = "urn:r3cli:adapter-session:v1"
RESULT = "urn:r3cli:structured-result:v1"
PRESENTATION = "urn:r3cli:presentation-component:v1"
SCHEMA_DIR = Path(__file__).resolve().parents[1] / "docs" / "schemas"
TIMEOUT = 15


def _unique_pairs(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate JSON key {key!r}")
        result[key] = value
    return result


def _reject_constant(token):
    raise ValueError(f"{token} is not JSON")


def _json(raw):
    return json.loads(
        raw.decode("utf-8"),
        object_pairs_hook=_unique_pairs,
        parse_constant=_reject_constant,
    )


def _schema_validators():
    if Draft202012Validator is None:
        return {}
    registry = Registry()
    schemas = {}
    for file_name, uri in SCHEMA_NAMES.items():
        document = _json((SCHEMA_DIR / file_name).read_bytes())
        if document["$id"] != uri:
            raise ValueError(f"{file_name} has unexpected schema ID {document['$id']}")
        Draft202012Validator.check_schema(document)
        schemas[uri] = document
        registry = registry.with_resource(uri, Resource.from_contents(document))
    return {
        uri: Draft202012Validator(schema, registry=registry)
        for uri, schema in schemas.items()
    }


def _warning(message):
    return {
        "mode": "construct",
        "component": {"kind": "warning", "body": {"kind": "text", "text": message}},
    }


def _table(field="name"):
    return {
        "mode": "construct",
        "component": {
            "kind": "table",
            "columns": [{"header": "File", "field": field}, {"header": "Size", "field": "size"}],
            "rowSchema": {"fields": {"size": {"type": "bytesize"}}},
            "rows": [{"name": "demo.jar", "size": 2048}],
        },
    }


def _description(component):
    return {"mode": "description", "document": {"version": 1, "component": component}}


def _line(text):
    return {"kind": "line", "items": [{"kind": "text", "text": text}]}


def _field_with_leader(label, text, width):
    return {
        "kind": "field",
        "label": label,
        "text": text,
        "separator": {"kind": "tab-leader", "width": width, "symbol": "."},
    }


def _static_view():
    return _description({
        "kind": "view",
        "children": [
            {
                "kind": "line",
                "items": [
                    {"kind": "text", "text": "Project: "},
                    {"kind": "subtext", "text": "demo"},
                ],
            },
            {"kind": "blank-line"},
            {"kind": "blank-line"},
            _field_with_leader("Files", "12", 14),
            _field_with_leader("Archives", "2", 14),
            _field_with_leader("Already past the target", "3", 14),
            {"kind": "field", "label": "State", "text": "Stable"},
            {"kind": "separator", "symbol": "=-"},
            _line("Ready"),
        ],
    })


def _invalid_static_view():
    return _description({
        "kind": "view",
        "children": [
            _line("This content must not be written"),
            {"kind": "line", "items": [{"kind": "blank-line"}]},
        ],
    })

def _colored_text(text, mode, **selection):
    return {"kind": "colored-text", "text": text, "colour": {"mode": mode, **selection}}


def _message_report():
    return _description(
        {
            "kind": "view",
            "children": [
                {"kind": "info", "body": {"kind": "text", "text": "Using the project"}},
                {"kind": "success", "body": {"kind": "subtext", "text": "Configuration saved"}},
                {
                    "kind": "warning",
                    "body": _colored_text("Optional metadata is missing", "inherit"),
                },
                {
                    "kind": "failure",
                    "body": _colored_text("Could not complete", "literal", value="#E879F9"),
                },
                {
                    "kind": "activity",
                    "body": _colored_text("Checking metadata", "token", name="accent.foreground"),
                },
                _colored_text("Outside a message", "inherit"),
                {
                    "kind": "line",
                    "items": [
                        {"kind": "text", "text": "Run: "},
                        {"kind": "command", "text": "modpack project list"},
                    ],
                },
            ],
        }
    )


def _aligned_text_report():
    return _description(
        {
            "kind": "view",
            "children": [
                {"kind": "text", "text": "界", "alignment": "right"},
                {**_line("L界R"), "alignment": "center"},
                _line("a" * 74 + "   " + "next"),
                _line("z" * 79 + "界"),
                _line("z" * 79 + "e\u0301!")
            ],
        }
    )


def _invalid_text_reports():
    components = [
        ("RGB syntax", _colored_text("Invalid RGB", "literal", value="#00GG00"), False),
        ("multiline Command", {"kind": "command", "text": "first line\nsecond line"}, False),
        (
            "missing token",
            _colored_text("Unknown token", "token", name="r3cli-test.missing.foreground"),
            True,
        ),
    ]
    return [
        (
            case,
            _description(
                {"kind": "view", "children": [_line("This content must not be written"), component]}
            ),
            valid_in_schema,
        )
        for case, component, valid_in_schema in components
    ]


def _section(title, *children, count=None):
    section = {"kind": "section", "title": title, "children": list(children)}
    if count is not None:
        section["count"] = count
    return section


def _section_report():
    nested = _section(
        "Project",
        _section("Content", _section("Validation", _line("Checks passed."))),
        _section("Metadata", _line("Metadata body.")),
        count=3,
    )
    flat = _section("Flat", _line("Flat body."))
    return _description({"kind": "view", "children": [nested, flat, _line("Report complete.")]})


def _literal_and_banner_report():
    return _description(
        {
            "kind": "view",
            "children": [
                {"kind": "banner", "title": "Default banner"},
                {"kind": "banner", "title": "Custom banner", "symbol": "=-"},
                {"kind": "literal-block", "content": "a\tb\r\n\r\n\x1b[31mred"},
                _line("Text: a\tb"),
            ],
        }
    )


def _diagnostic_report(**overrides):
    return {
        "kind": "diagnostic",
        "level": "error",
        "code": "Project.RootNotFound",
        "message": "Project folder missing.",
        "details": "Directory: D:/Projects/demo",
        "recovery": {"kind": "command", "text": "modpack config set root D:/Projects"},
        **overrides,
    }


def _tree_node(label, *children):
    return {"line": _line(label), "children": list(children)}


def _tree_report():
    root = _tree_node(
        "project/",
        _tree_node("src/", _tree_node("config.cs"), _tree_node("a" * 70 + " tail")),
        _tree_node("README.md"),
    )
    return _description(
        {"kind": "view", "children": [{"kind": "tree", "root": root}, _line("After tree.")]}
    )


def _deep_tree_report(levels):
    node = _tree_node(f"Node {levels:02d}")
    for depth in range(levels - 1, 0, -1):
        node = _tree_node(f"Node {depth:02d}", node)
    return _description(
        {"kind": "tree", "root": _tree_node("deep-root", node, _tree_node("Final sibling"))}
    )


def _table_width_report():
    columns = [
        {"header": f"Field {column:02d}", "alignment": "left"}
        for column in range(1, 9)
    ]
    rows = [
        [{"kind": "text", "text": f"R{row}-{column:02d}"} for column in range(1, 9)]
        for row in (1, 2)
    ]
    table = {"kind": "table", "columns": columns, "rows": rows}
    return _description(
        {
            "kind": "view",
            "children": [
                table,
                _section("Narrow report", _section("Data", table)),
                _line("End of report."),
            ],
        }
    )


def _invalid_tree_report():
    return _description(
        {
            "kind": "tree",
            "root": _tree_node("Do not write tree root", {"line": _line("Missing children")}),
        }
    )


ANSI_SGR = re.compile(r"\x1b\[[0-9;]*m")


def _ansi_rgb(plane, red, green, blue):
    return rf"\x1b\[(?:[0-9]+;)*{plane};2;{red};{green};{blue}(?:;[0-9]+)*m"


def _configuration_file(directory, content, name="presentation settings.toml"):
    path = Path(directory) / name
    path.write_text(content, encoding="utf-8")
    return path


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


CONPTY_DRIVER = r"""
import os
from pathlib import Path
import subprocess
import sys
import time

folder = Path(sys.argv[1])
mode = sys.argv[2]
command = sys.argv[3:]
if mode == "report":
    with (folder / "human.txt").open("wb") as errors:
        raise SystemExit(subprocess.run(
            command, stdin=subprocess.DEVNULL, stderr=errors, timeout=15
        ).returncode)

with (folder / "protocol.ndjson").open("wb") as responses:
    errors = (folder / "human.txt").open("wb") if mode == "redirected" else None
    try:
        with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=responses, stderr=errors) as bridge:
            try:
                for index, frame in enumerate((folder / "requests.ndjson").read_bytes().splitlines()):
                    if index == 2:
                        deadline = time.monotonic() + 15
                        while not (
                            (folder / "resized").exists() and os.get_terminal_size(2).columns == 42
                        ):
                            if time.monotonic() >= deadline:
                                raise TimeoutError("ConPTY did not resize to 42 columns")
                            time.sleep(0.01)
                    bridge.stdin.write(frame + b"\n")
                    bridge.stdin.flush()
                bridge.stdin.close()
                raise SystemExit(bridge.wait(timeout=15))
            finally:
                if bridge.poll() is None:
                    bridge.kill()
    finally:
        if errors is not None:
            errors.close()
"""
VT_CSI = re.compile(r"\x1b\[[0-?]*[ -/]*[@-~]")


def _window_test_requests():
    separator = _description({"kind": "separator", "symbol": "="})
    return [
        {"version": 1, "id": 1, "op": "open", "output": "stderr"},
        {"version": 1, "id": 2, "op": "show", "inputs": [separator]},
        {"version": 1, "id": 3, "op": "show", "inputs": [separator]},
        {"version": 1, "id": 4, "op": "close-session"},
    ]


def _capture_conpty(
    folder, mode, command, environment, width, *, resize=False, driver_source=CONPTY_DRIVER
):
    driver = folder / "bridge driver.py"
    driver.write_text(driver_source, encoding="utf-8")
    child = ["-B", str(driver), str(folder), mode, *command]
    environment_block = "\0".join(f"{key}={value}" for key, value in environment.items()) + "\0"
    console = PTY(width, 24, backend=Backend.ConPTY)
    if not console.spawn(sys.executable, cmdline=" " + subprocess.list2cmdline(child),
                         env=environment_block):
        raise AssertionError("The bridge driver did not start in ConPTY")

    chunks = []
    protocol = folder / "protocol.ndjson"
    deadline = monotonic() + TIMEOUT
    try:
        while monotonic() < deadline:
            chunk = console.read()
            if chunk:
                chunks.append(chunk)
            elif not console.isalive():
                break
            if resize and protocol.exists() and protocol.read_bytes().count(b"\n") >= 2:
                console.set_size(42, 24)
                (folder / "resized").touch()
                resize = False
            if not chunk:
                sleep(0.01)
        else:
            raise TimeoutError("The bridge driver did not exit from ConPTY")
        if console.get_exitstatus() != 0:
            raise AssertionError(f"ConPTY bridge driver failed: {''.join(chunks)!r}")
        return VT_CSI.sub("", "".join(chunks))
    finally:
        console.cancel_io()


CONPTY_SCREEN_HELPERS = r"""
import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import subprocess
import sys


class Coordinate(ctypes.Structure):
    _fields_ = [("x", ctypes.c_short), ("y", ctypes.c_short)]


def visible_rows(kernel, handle):
    rows = []
    for row in range(24):
        cell_buffer = ctypes.create_unicode_buffer(43)
        count = wintypes.DWORD()
        if not kernel.ReadConsoleOutputCharacterW(
            handle, cell_buffer, 42, Coordinate(0, row), ctypes.byref(count)
        ):
            raise ctypes.WinError(ctypes.get_last_error())
        rows.append(cell_buffer[:count.value].rstrip())
    while rows and not rows[-1]:
        rows.pop()
    return rows


kernel = ctypes.WinDLL("kernel32", use_last_error=True)
kernel.CreateFileW.argtypes = [
    wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p,
    wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE,
]
kernel.CreateFileW.restype = wintypes.HANDLE
kernel.ReadConsoleOutputCharacterW.argtypes = [
    wintypes.HANDLE, wintypes.LPWSTR, wintypes.DWORD, Coordinate, ctypes.POINTER(wintypes.DWORD),
]
kernel.ReadConsoleOutputCharacterW.restype = wintypes.BOOL
kernel.CloseHandle.argtypes = [wintypes.HANDLE]

screen = kernel.CreateFileW("CONOUT$", 0xC0000000, 3, None, 3, 0, None)
if screen in (None, ctypes.c_void_p(-1).value):
    raise ctypes.WinError(ctypes.get_last_error())
"""

CONPTY_REPAINT_DRIVER = CONPTY_SCREEN_HELPERS + r"""
folder = Path(sys.argv[1])
command = sys.argv[3:]
snapshots = {}
handles = {}
try:
    with (folder / "protocol.ndjson").open("wb") as responses:
        with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as bridge:
            try:
                print("Outside before", flush=True)
                for line in (folder / "requests.ndjson").read_bytes().splitlines():
                    request = json.loads(line)
                    identifier = request["id"]
                    if identifier == 8:
                        print("External output", flush=True)
                    if "handle" in request:
                        request["handle"] = handles[request["handle"]]
                    bridge.stdin.write(json.dumps(request).encode("utf-8") + b"\n")
                    bridge.stdin.flush()

                    frame = bridge.stdout.readline()
                    if not frame:
                        raise AssertionError(f"Missing reply to request {identifier}")
                    responses.write(frame)
                    responses.flush()
                    reply = json.loads(frame)
                    if reply.get("ok") and request["op"] == "show":
                        handles[f"root-{len(handles) + 1}"] = reply["handle"]
                    snapshots[str(identifier)] = visible_rows(kernel, screen)
                bridge.stdin.close()
                exit_code = bridge.wait(timeout=15)
                (folder / "snapshot.json").write_text(json.dumps(snapshots), encoding="utf-8")
                raise SystemExit(exit_code)
            finally:
                if bridge.poll() is None:
                    bridge.kill()
finally:
    kernel.CloseHandle(screen)
"""


def _repaint_test_requests():
    def request(identifier, operation, **fields):
        return {"version": 1, "id": identifier, "op": operation, **fields}

    def prompts(*labels):
        return [_description(_line(label)) for label in labels]

    return [
        request(1, "open", output="stderr"),
        request(2, "show", inputs=prompts("Old A", "Old B", "Old C")),
        request(3, "show", inputs=prompts("Keep visible")),
        request(4, "update", handle="root-1", inputs=prompts("Short")),
        request(5, "close", handle="root-2"),
        request(6, "update", handle="root-1", inputs=prompts("Tall A", "Tall B", "Tall C", "Tall D")),
        request(7, "remove", handle="root-2"),
        request(8, "update", handle="root-1", inputs=prompts("Stable after external")),
        request(9, "close-session"),
    ]


def _loading_spinner(frames, kind, **settings):
    return {"kind": "spinner", "frames": frames, "source": {"kind": kind, **settings}}


def _spinner_line(label, spinner):
    return {
        "kind": "line",
        "items": [
            {"kind": "text", "text": label + ": "},
            spinner,
            {"kind": "text", "text": " end"},
        ],
    }


def _activity_task(title, state, **detail):
    return {"kind": "activity-display", "title": title, "state": state, **detail}


def _progress_task(title, state, completed, total, **detail):
    return {
        "kind": "progress-display",
        "title": title,
        "state": state,
        "progress": {"completed": completed, "total": total, "unit": "files"},
        **detail,
    }


def _loading_report():
    selected = _loading_spinner(["-", "+"], "selected", index=1)
    maximum = (1 << 63) - 1
    stages = [
        _activity_task("Resolve dependencies", "succeeded"),
        _progress_task("Download files", "running", 12, 40, spinner=selected),
        _activity_task("Validate project", "pending"),
    ]
    return _description(
        {
            "kind": "view",
            "children": [
                {"kind": "progress-bar", "completed": 0, "total": 0},
                {"kind": "progress-bar", "completed": maximum, "total": maximum},
                _progress_task("Empty workload", "pending", 0, 0),
                _progress_task("Large workload", "running", maximum // 3, maximum, spinner=selected),
                {
                    "kind": "stages-display",
                    "title": "Updating project",
                    "stages": [{"kind": "view", "children": [stage]} for stage in stages],
                },
                _line("After loading displays."),
            ],
        }
    )


def _invalid_loading_reports():
    return [
        ("negative count", {"kind": "progress-bar", "completed": -1, "total": 0}, False),
        ("completed exceeds total", {"kind": "progress-bar", "completed": 5, "total": 4}, True),
        ("display exceeds total", _progress_task("Invalid progress", "running", 1, 0), True),
        (
            "selected frame outside list",
            _spinner_line("Invalid frame", _loading_spinner(["-", "+"], "selected", index=2)),
            True,
        ),
        (
            "zero frame interval",
            _spinner_line("Invalid interval", _loading_spinner(["-", "+"], "timed", intervalMs=0)),
            False,
        ),
    ]


CONPTY_MOTION_DRIVER = CONPTY_SCREEN_HELPERS + r"""

import time


def observe(milliseconds):
    deadline = time.monotonic() + milliseconds / 1000
    snapshots = []
    while True:
        rows = visible_rows(kernel, screen)
        if not snapshots or rows != snapshots[-1]:
            snapshots.append(rows)
        if time.monotonic() >= deadline:
            return snapshots
        time.sleep(0.02)


folder = Path(sys.argv[1])
command = sys.argv[3:]
plan = json.loads((folder / "observation plan.json").read_text(encoding="utf-8"))
observations = {}
handles = {}
try:
    with (folder / "protocol.ndjson").open("wb") as responses:
        with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as bridge:
            try:
                for line in (folder / "requests.ndjson").read_bytes().splitlines():
                    request = json.loads(line)
                    identifier = str(request["id"])
                    if "handle" in request:
                        request["handle"] = handles[request["handle"]]
                    bridge.stdin.write(json.dumps(request).encode("utf-8") + b"\n")
                    bridge.stdin.flush()
                    frame = bridge.stdout.readline()
                    if not frame:
                        raise AssertionError(f"Missing reply to request {identifier}")
                    responses.write(frame)
                    responses.flush()
                    reply = json.loads(frame)
                    if reply.get("ok") and request["op"] == "show":
                        handles[f"root-{len(handles) + 1}"] = reply["handle"]
                    if identifier in plan:
                        settings = plan[identifier]
                        result = {"after": visible_rows(kernel, screen)}
                        result["samples"] = observe(settings["milliseconds"])
                        if settings.get("external"):
                            # Write just after a visible change, leaving nearly one full
                            # interval before the next timer boundary.
                            baseline = visible_rows(kernel, screen)
                            deadline = time.monotonic() + 0.6
                            while visible_rows(kernel, screen) == baseline and time.monotonic() < deadline:
                                time.sleep(0.01)
                            print("External tick marker", flush=True)
                            result["external"] = visible_rows(kernel, screen)
                            result["afterExternal"] = observe(360)
                        observations[identifier] = result
                bridge.stdin.close()
                exit_code = bridge.wait(timeout=15)
                (folder / "observations.json").write_text(json.dumps(observations), encoding="utf-8")
                raise SystemExit(exit_code)
            finally:
                if bridge.poll() is None:
                    bridge.kill()
finally:
    kernel.CloseHandle(screen)
"""


def _motion_test_requests(*, external=False):
    def request(identifier, operation, **fields):
        return {"version": 1, "id": identifier, "op": operation, **fields}

    def show_spinner(identifier, label, spinner):
        return request(identifier, "show", inputs=[_description(_spinner_line(label, spinner))])

    timed = _loading_spinner(["A", "B", "C"], "timed", intervalMs=100)
    opening = request(1, "open", output="stderr")
    if external:
        return [opening, show_spinner(2, "Detached", timed), request(3, "close-session")]

    selected = _loading_spinner(["X", "Y", "Z"], "selected", index=1)
    return [
        opening,
        show_spinner(2, "Timed", timed),
        show_spinner(3, "Selected", selected),
        request(4, "close", handle="root-1"),
        show_spinner(5, "Removable", timed),
        request(6, "remove", handle="root-3"),
        show_spinner(7, "Final", timed),
        request(8, "close-session"),
    ]


def _help_syntax_line(*items):
    return {"kind": "line", "items": [{"kind": "syntax-sequence", "items": list(items)}]}


def _help_profile(name="profile"):
    return {"kind": "optional", "item": {"kind": "argument-name", "name": name}}


def _help_section(identifier, title, *children):
    return {"kind": "help-section", "id": identifier, "title": title, "children": list(children)}


def _help_report(*, selected=False):
    usage = _help_syntax_line(
        {"kind": "command", "text": "modpack project use"},
        _help_profile(),
        {
            "kind": "alternatives",
            "items": [
                {"kind": "option-name", "name": "local"},
                {"kind": "repeated", "item": {"kind": "argument-name", "name": "tag"}},
            ],
        },
    )
    sections = [
        _help_section("usage", "Usage", usage),
        _help_section("options", "Options", _line("Choose output mode.")),
        _help_section("examples", "Examples", _line("modpack project use demo")),
    ]
    if selected:
        return _description({"kind": "help", "sections": sections[1:]})
    return _description(
        {"kind": "help", "description": "Use a saved project.", "sections": sections}
    )


def _invalid_help_reports():
    bad_syntax = [
        ("empty syntax sequence", {"kind": "syntax-sequence", "items": []}),
        ("single alternative", {"kind": "alternatives", "items": [{"kind": "argument-name", "name": "only"}]}),
        ("optional without operand", {"kind": "optional"}),
        ("repeated with two operands", {
            "kind": "repeated",
            "item": {"kind": "argument-name", "name": "first"},
            "items": [{"kind": "argument-name", "name": "second"}],
        }),
    ]
    for label, component in bad_syntax:
        invalid_line = {"kind": "line", "items": [component]}
        yield label, {"kind": "help", "sections": [_help_section("usage", "Usage", invalid_line)]}, False
    duplicate = [
        _help_section("options", "First options", _line("First")),
        _help_section("options", "Second options", _line("Second")),
    ]
    yield "duplicate section ids", {"kind": "help", "sections": duplicate}, True


SEMANTIC_TABLE_FIELDS = (
    ("File size", "size", "bytesize", 2048, "2 KiB"),
    ("Elapsed time", "elapsed", "duration", -350_000_000, "-350 ms"),
    ("Started at", "starts", "timestamp", "2026-12-08T14:30:00+01:00", "2026-12-08 14:30:00 +01:00"),
    ("Project date", "date", "calendar-date", "2026-12-08", "2026-12-08"),
    ("Check time", "clock", "time-of-day", "09:30:15.12", "09:30:15.12"),
    ("Release version", "release", "semver", "5.0.0-rc.2+build.7", "5.0.0-rc.2+build.7"),
    ("Progress ratio", "ratio", "percentage", "0.725", "72.5 %"),
    ("File throughput", "rate", "transfer-rate", "12582912", "12 MiB/s"),
    ("Payload data", "blob", "binary", b64encode(bytes(range(32))).decode("ascii"), "32 B"),
)


def _semantic_table():
    return {
        "mode": "construct",
        "component": {
            "kind": "table",
            "columns": [{"header": label, "field": name}
                        for label, name, _, _, _ in SEMANTIC_TABLE_FIELDS],
            "rowSchema": {"fields": {name: {"type": kind}
                                     for _, name, kind, _, _ in SEMANTIC_TABLE_FIELDS}},
            "rows": [{name: value for _, name, _, value, _ in SEMANTIC_TABLE_FIELDS}],
        },
    }


def _tagged_semantic_table():
    return {
        "mode": "construct",
        "component": {
            "kind": "table",
            "columns": [{"header": "Size", "field": "size"},
                        {"header": "Declared", "field": "explicit"}],
            "rows": [
                {"size": 2048, "explicit": {"$type": "bytesize", "value": 2048}},
                {"size": 1024, "explicit": {"$type": "percentage", "value": "1.125"}},
                {"size": 4096, "explicit": {"$type": "percentage", "value": "-0.125"}},
            ],
        },
    }


def _invalid_semantic_table(kind, good, invalid):
    return {
        "mode": "construct",
        "component": {
            "kind": "table",
            "columns": [{"header": "Value", "field": "datum"}],
            "rowSchema": {"fields": {"datum": {"type": kind}}},
            "rows": [{"datum": good}, {"datum": invalid}],
        },
    }


class RunningSession:
    """A session client that demands each reply before it sends its next request."""

    def __init__(self, checks, *, config=None, environment=None):
        self.checks = checks
        self.stderr = TemporaryFile()
        command = [*checks.command, "--session"]
        if config is not None:
            command.extend(("--config", str(config)))
        self.process = subprocess.Popen(
            command,
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=self.stderr,
            env=checks.environment if environment is None else environment,
        )
        self.lines = Queue()
        self.reader = Thread(target=self._read_stdout, daemon=True)
        self.reader.start()
        self.request_id = 0

    def _read_stdout(self):
        for line in self.process.stdout:
            self.lines.put(line)
        self.lines.put(b"")

    def send(
        self, operation, *, success=True, separator=b"\n", validate_request=True, **fields
    ):
        self.request_id += 1
        request = {"version": 1, "id": self.request_id, "op": operation, **fields}
        if validate_request:
            self.checks.assert_schema(SESSION, request)
        frame = json.dumps(request, ensure_ascii=False).encode("utf-8")
        self.process.stdin.write(frame + separator)
        self.process.stdin.flush()
        reply = self.read_frame()
        self.checks.assertEqual(self.request_id, reply["id"])
        self.checks.assertIs(reply["ok"], success)
        if success:
            self.checks.assertEqual(operation, reply["op"])
        else:
            self.checks.assertTrue(reply["error"]["code"])
            self.checks.assertTrue(reply["error"]["message"])
        return reply

    def _next_line(self):
        try:
            return self.lines.get(timeout=TIMEOUT)
        except Empty:
            raise AssertionError("Session did not emit a response or EOF in time") from None

    def read_frame(self):
        raw = self._next_line()
        self.checks.assertTrue(raw.endswith(b"\n"), f"Expected a complete frame, got {raw!r}")
        self.checks.assertFalse(raw.endswith(b"\r\n"), f"Expected LF framing, got {raw!r}")
        response = _json(raw)
        self.checks.assert_schema(SESSION, response)
        self.checks.assertEqual(1, response["version"])
        return response

    def expect_exit(self, *, disconnect=False):
        if disconnect:
            self.process.stdin.close()
        self.checks.assertEqual(
            b"", self._next_line(), "Unexpected stdout after the final response"
        )
        self.checks.assertEqual(0, self.process.wait(timeout=TIMEOUT))
        self.stderr.seek(0)
        return self.stderr.read().decode("utf-8")

    def __enter__(self):
        return self

    def __exit__(self, *_):
        if self.process.poll() is None:
            self.process.kill()
        self.process.wait(timeout=TIMEOUT)
        self.reader.join(timeout=TIMEOUT)
        self.process.stdin.close()
        self.process.stdout.close()
        self.stderr.close()


class PresentationVerticalSlice(unittest.TestCase):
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


    def test_static_replay_view_preserves_order_spacing_and_tab_stops(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            self.assertTrue(session.send("show", inputs=[_static_view()])["handle"])
            session.send("close-session")
            stderr = session.expect_exit()

        lines = stderr.strip("\r\n").splitlines()
        self.assertEqual(
            [
                "Project: demo",
                "",
                "",
                "Files.........12",
                "Archives......2",
                "Already past the target 3",
                "State: Stable",
                "=-" * 40,
                "Ready",
            ],
            lines,
        )

    def test_static_replay_escapes_text_controls_without_losing_line_breaks(self):
        component = _line("Esc: \x1b[31mred\tend\r\nNext line")
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_description(component)])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        self.assertNotIn("\t", stderr)
        self.assertEqual(
            [r"Esc: \u001B[31mred\tend", "Next line"],
            stderr.strip("\r\n").splitlines(),
        )

    def test_static_replay_rejects_an_invalid_view_without_partial_output(self):
        invalid = _invalid_static_view()
        if self.validators:
            self.assertFalse(self.validators[SESSION].is_valid(
                {"version": 1, "id": 2, "op": "show", "inputs": [invalid]}
            ))

        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send(
                "show", inputs=[invalid], success=False, validate_request=False
            )
            recovered = _description(_line("Still available"))
            session.send("show", inputs=[recovered])
            session.send("close-session")
            self.assertEqual("Still available", session.expect_exit().strip("\r\n"))

    def test_text_replay_preserves_message_markers_with_plain_redirected_output(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_message_report()])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        self.assertEqual(
            [
                "• Using the project",
                "✓ Configuration saved",
                "! Optional metadata is missing",
                "× Could not complete",
                "→ Checking metadata",
                "Outside a message",
                "Run: modpack project list",
            ],
            stderr.strip("\r\n").splitlines(),
        )

    def test_text_replay_wraps_unicode_and_applies_alignment_by_cells(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_aligned_text_report()])
            session.send("close-session")
            stderr = session.expect_exit()

        lines = stderr.strip("\r\n").splitlines()
        self.assertEqual(
            [
                " " * 78 + "界",
                " " * 38 + "L界R",
                "a" * 74,
                "  next",
                "z" * 79,
                "界",
                "z" * 79 + "e\u0301",
                "!",
            ],
            lines,
        )

    def test_text_replay_rejects_invalid_input_without_partial_output(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            for case, invalid, valid_in_schema in _invalid_text_reports():
                with self.subTest(case=case):
                    session.send(
                        "show", inputs=[invalid], success=False, validate_request=valid_in_schema
                    )
            recovered = _description(_line("Still available"))
            session.send("show", inputs=[recovered])
            session.send("close-session")
            self.assertEqual("Still available", session.expect_exit().strip("\r\n"))


    def test_composed_replay_applies_section_rules_and_collapses_automatic_gaps(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_section_report()])
            session.send("close-session")
            stderr = session.expect_exit()

        rows = []
        for line in stderr.strip("\r\n").splitlines():
            if line.strip() and set(line.strip()) in ({"═"}, {"─"}, {"-"}):
                self.assertLessEqual(len(line), 80)
                rows.append(line[: len(line) - len(line.lstrip())] + line.lstrip()[0])
            else:
                rows.append(line)
        self.assertEqual(
            [
                "3. Project",
                "═",
                "",
                "  Content",
                "  ─",
                "",
                "    Validation",
                "    -",
                "      Checks passed.",
                "",
                "  Metadata",
                "  ─",
                "    Metadata body.",
                "",
                "Flat",
                "─",
                "  Flat body.",
                "",
                "Report complete.",
            ],
            rows,
        )

    def test_composed_replay_renders_banner_rules_and_padded_literal_content(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_literal_and_banner_report()])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        self.assertNotIn("\t", stderr)
        wide_literal = r"\u001B[31mred"
        self.assertEqual(
            [
                "=" * 80,
                "Default banner",
                "=" * 80,
                "",
                "=-" * 40,
                "Custom banner",
                "=-" * 40,
                "",
                " " + "a   b".ljust(len(wide_literal)) + " ",
                " " * (len(wide_literal) + 2),
                " " + wide_literal + " ",
                "",
                r"Text: a\tb",
            ],
            stderr.strip("\r\n").splitlines(),
        )

    def test_composed_replay_renders_diagnostic_and_rejects_invalid_parts_atomically(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            bad_diagnostics = [
                (_diagnostic_report(code="[Project.RootNotFound]"), False),
                (_diagnostic_report(recovery={"kind": "text", "text": "line\nbreak"}), True),
            ]
            for bad, valid_in_schema in bad_diagnostics:
                invalid = _description(
                    {"kind": "view", "children": [_line("Do not write this"), bad]}
                )
                session.send(
                    "show", inputs=[invalid], success=False, validate_request=valid_in_schema
                )

            diagnostic = _description(
                {"kind": "view", "children": [_diagnostic_report(), _line("After diagnostic.")]}
            )
            session.send("show", inputs=[diagnostic])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertEqual(
            [
                "× Project folder missing.",
                "  [Project.RootNotFound]",
                "  Details: Directory: D:/Projects/demo",
                "  Try: modpack config set root D:/Projects",
                "",
                "After diagnostic.",
            ],
            stderr.strip("\r\n").splitlines(),
        )


    def test_collection_replay_tree_keeps_ancestor_connectors_and_preorder(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_tree_report()])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertEqual(
            [
                "project/",
                "├── src/",
                "│   ├── config.cs",
                "│   └── " + "a" * 70,
                "│       tail",
                "└── README.md",
                "",
                "After tree.",
            ],
            stderr.strip("\r\n").splitlines(),
        )

    def test_collection_replay_tree_uses_compact_connectors_when_full_depth_cannot_fit(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_deep_tree_report(20)])
            session.send("close-session")
            stderr = session.expect_exit()

        expected = ["deep-root", "├ Node 01"]
        expected.extend("│ " + "  " * (depth - 2) + f"└ Node {depth:02d}"
                        for depth in range(2, 21))
        expected.append("└ Final sibling")
        self.assertEqual(expected, stderr.strip("\r\n").splitlines())

    def test_collection_replay_tree_uses_linear_preorder_when_compact_cannot_fit(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_deep_tree_report(42)])
            session.send("close-session")
            stderr = session.expect_exit()

        expected = ["deep-root", *(f"Node {depth:02d}" for depth in range(1, 43)), "Final sibling"]
        self.assertEqual(expected, stderr.strip("\r\n").splitlines())

    def test_collection_replay_table_switches_to_labelled_records_at_narrow_width(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_table_width_report()])
            session.send("close-session")
            stderr = session.expect_exit()

        lines = stderr.strip("\r\n").splitlines()
        headers = [f"Field {column:02d}" for column in range(1, 9)]
        self.assertEqual("  ".join(headers), lines[0])
        self.assertIn(lines[1], ("─" * 78, "-" * 78))
        for row in (1, 2):
            self.assertEqual(
                [f"R{row}-{column:02d}" for column in range(1, 9)], lines[1 + row].split()
            )
        self.assertEqual(["", "Narrow report"], lines[4:6])
        record_start = lines.index("  Data") + 2
        expected = []
        for row in (1, 2):
            expected.extend(
                f"    {label}: R{row}-{column:02d}" for column, label in enumerate(headers, 1)
            )
            expected.append("")
        expected.append("End of report.")
        self.assertEqual(expected, lines[record_start:])

    def test_collection_replay_rejects_a_malformed_tree_without_partial_output(self):
        invalid = _invalid_tree_report()
        if self.validators:
            self.assertFalse(self.validators[SESSION].is_valid(
                {"version": 1, "id": 2, "op": "show", "inputs": [invalid]}
            ))

        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send(
                "show",
                inputs=[_description(_line("Do not write this")), invalid],
                success=False,
                validate_request=False,
            )
            session.send("show", inputs=[_description(_line("Still available"))])
            session.send("close-session")
            self.assertEqual("Still available", session.expect_exit().strip("\r\n"))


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
                config = _configuration_file(temporary, config_text)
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


    @unittest.skipUnless(os.name == "nt" and PTY is not None, "Requires Windows and pywinpty")
    def test_terminal_destination_reads_stderr_width_after_resize(self):
        requests = _window_test_requests()
        for request in requests:
            self.assert_schema(SESSION, request)
        settings = '[output]\ncolour = "never"\ncharacters = "ascii"\nmotion = "never"\n'
        for mode, expected in (("terminal", [31, 42]), ("redirected", [80, 80])):
            with self.subTest(mode=mode), TemporaryDirectory(prefix="r3cli conpty ") as temporary:
                folder = Path(temporary)
                config = _configuration_file(folder, settings)
                (folder / "requests.ndjson").write_bytes(
                    b"".join(json.dumps(request).encode("utf-8") + b"\n" for request in requests)
                )
                terminal_output = _capture_conpty(
                    folder, mode, [*self.command, "--session", "--config", str(config)],
                    self.environment, 31, resize=True,
                )
                if mode == "redirected":
                    self.assertNotIn("=", terminal_output)
                    output = (folder / "human.txt").read_text(encoding="utf-8")
                else:
                    output = terminal_output
                self.assertEqual(expected, [len(rule) for rule in re.findall(r"=+", output)])

                frames = (folder / "protocol.ndjson").read_bytes().splitlines(keepends=True)
                self.assertEqual(4, len(frames))
                handles = []
                for request, frame in zip(requests, frames):
                    self.assertTrue(frame.endswith(b"\n"))
                    self.assertFalse(frame.endswith(b"\r\n"))
                    reply = _json(frame)
                    self.assert_schema(SESSION, reply)
                    self.assertEqual(request["id"], reply["id"])
                    self.assertEqual(request["op"], reply["op"])
                    self.assertIs(reply["ok"], True)
                    if reply["op"] == "show":
                        handles.append(reply["handle"])
                self.assertEqual(2, len(set(handles)))

    @unittest.skipUnless(os.name == "nt" and PTY is not None, "Requires Windows and pywinpty")
    def test_terminal_destination_reads_stdout_width_when_only_stderr_is_redirected(self):
        environment = {**self.environment, "NO_COLOR": "1"}
        with TemporaryDirectory(prefix="r3cli conpty ") as temporary:
            folder = Path(temporary)
            output = _capture_conpty(folder, "report", [*self.command, "--demo-report"],
                                     environment, 12)
            stderr = (folder / "human.txt").read_text(encoding="utf-8")
        self.assertIn("File:", output)
        self.assertIn("Size:", output)
        self.assertIn("2 KiB", output)
        self.assertNotIn("File:", stderr)
        self.assertNotIn("\x1b", stderr)
        self.assertRegex(stderr, r"(?m)^[ \t]*!\s+\S")


    @unittest.skipUnless(os.name == "nt" and PTY is not None, "Requires Windows and pywinpty")
    def test_terminal_repaint_only_changes_owned_screen_rows(self):
        requests = _repaint_test_requests()
        for request in requests:
            self.assert_schema(SESSION, request)
        settings = '[output]\ncolour = "never"\ncharacters = "ascii"\nmotion = "always"\n'
        with TemporaryDirectory(prefix="r3cli repaint conpty ") as temporary:
            folder = Path(temporary)
            config = _configuration_file(folder, settings)
            (folder / "requests.ndjson").write_bytes(
                b"".join(json.dumps(request).encode("utf-8") + b"\n" for request in requests)
            )
            _capture_conpty(
                folder,
                "repaint",
                [*self.command, "--session", "--config", str(config)],
                self.environment,
                42,
                driver_source=CONPTY_REPAINT_DRIVER,
            )
            frames = (folder / "protocol.ndjson").read_bytes().splitlines(keepends=True)
            snapshots = json.loads((folder / "snapshot.json").read_text(encoding="utf-8"))

        self.assertEqual(len(requests), len(frames))
        for request, frame in zip(requests, frames):
            self.assertTrue(frame.endswith(b"\n"))
            self.assertFalse(frame.endswith(b"\r\n"))
            reply = _json(frame)
            self.assert_schema(SESSION, reply)
            self.assertEqual(request["id"], reply["id"])
            self.assertEqual(request["op"], reply["op"])
            self.assertIs(reply["ok"], True)

        before = ["Outside before"]
        tall = ["Tall A", "Tall B", "Tall C", "Tall D"]
        expected = {
            "2": before + ["Old A", "Old B", "Old C"],
            "3": before + ["Old A", "Old B", "Old C", "Keep visible"],
            "4": before + ["Short", "Keep visible"],
            "5": before + ["Short", "Keep visible"],
            "6": before + tall + ["Keep visible"],
            "7": before + tall,
            "8": before + tall + ["External output", "Stable after external"],
        }
        for identifier, rows in expected.items():
            with self.subTest(operation=requests[int(identifier) - 1]["op"], request=identifier):
                self.assertEqual(rows, snapshots[identifier])


    def test_loading_replay_selects_frames_and_keeps_redirected_timing_stable(self):
        selected = _spinner_line("Selected", _loading_spinner(["-", "+"], "selected", index=1))
        timed = _spinner_line("Timed", _loading_spinner(["A", "界"], "timed", intervalMs=1))
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_description(selected), _description(timed)])
            sleep(0.06)
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertEqual(["Selected: + end", "Timed: A  end"], stderr.splitlines())

    def test_loading_replay_activity_display_uses_explicit_task_states(self):
        selected = _loading_spinner(["-", "+"], "selected", index=1)
        states = ("pending", "running", "succeeded", "failed", "cancelled")
        displays = [
            _activity_task(f"{state.title()} task", state, spinner=selected)
            for state in states
        ]
        displays[1]["detail"] = "One current detail"
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_description(display) for display in displays])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        rows = [line for line in stderr.splitlines() if line]
        self.assertEqual(
            [
                "○ Pending task",
                "+ Running task",
                "  One current detail",
                "✓ Succeeded task",
                "× Failed task",
            ],
            rows[:-1],
        )
        self.assertRegex(rows[-1], r"^\S+ Cancelled task$")
        self.assertNotEqual("+ Cancelled task", rows[-1])

    def test_loading_replay_keeps_full_int64_counts_and_stage_order(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_loading_report()])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        rows = stderr.strip("\r\n").splitlines()
        self.assertTrue(rows[0].strip(), "The standalone bar must display a bar for 0/0")
        self.assertEqual(rows[0], rows[2], "0/0 must render as the fully completed bar")
        self.assertLessEqual(len(rows[0]), 80)

        empty = stderr[stderr.index("○ Empty workload"):stderr.index("Large workload")]
        self.assertIn("0/0 files", empty)
        self.assertIn("100%", empty)
        large = stderr[stderr.index("Large workload"):stderr.index("Updating project")]
        self.assertIn("3074457345618258602/9223372036854775807 files", large)
        self.assertIn("33%", large)

        heading = rows.index("Updating project")
        self.assertRegex(rows[heading + 1], r"^(?:─+|-+)$")
        resolve = rows.index("  ✓ Resolve dependencies")
        download = resolve + 1
        self.assertRegex(rows[download], r"^  \+ Download files\s+")
        validate = rows.index("  ○ Validate project")
        self.assertEqual(heading + 2, resolve)
        self.assertLess(download, validate)
        self.assertNotIn("", rows[resolve:validate])
        self.assertIn("12/40 files", rows[download])
        self.assertIn("30%", rows[download])
        self.assertEqual(["", "After loading displays."], rows[validate + 1:])

    def test_loading_replay_rejects_bad_counts_and_frames_atomically(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            for case, component, valid_in_schema in _invalid_loading_reports():
                with self.subTest(case=case):
                    invalid = _description(
                        {"kind": "view", "children": [_line("Do not write this"), component]}
                    )
                    if self.validators and not valid_in_schema:
                        frame = {"version": 1, "id": 2, "op": "show", "inputs": [invalid]}
                        self.assertFalse(self.validators[SESSION].is_valid(frame))
                    session.send(
                        "show", inputs=[invalid], success=False, validate_request=valid_in_schema
                    )
            session.send("show", inputs=[_description(_line("Still available"))])
            session.send("close-session")
            self.assertEqual(["Still available"], session.expect_exit().splitlines())


    def _motion_observations(self, requests, plan):
        for request in requests:
            self.assert_schema(SESSION, request)
        settings = '[output]\ncolour = "never"\ncharacters = "ascii"\nmotion = "always"\n'
        with TemporaryDirectory(prefix="r3cli motion conpty ") as temporary:
            folder = Path(temporary)
            config = _configuration_file(folder, settings)
            (folder / "requests.ndjson").write_bytes(
                b"".join(json.dumps(request).encode("utf-8") + b"\n" for request in requests)
            )
            (folder / "observation plan.json").write_text(json.dumps(plan), encoding="utf-8")
            _capture_conpty(
                folder,
                "motion",
                [*self.command, "--session", "--config", str(config)],
                self.environment,
                42,
                driver_source=CONPTY_MOTION_DRIVER,
            )
            frames = (folder / "protocol.ndjson").read_bytes().splitlines(keepends=True)
            observed = json.loads((folder / "observations.json").read_text(encoding="utf-8"))

        self.assertEqual(len(requests), len(frames))
        for request, frame in zip(requests, frames):
            self.assertTrue(frame.endswith(b"\n"))
            self.assertFalse(frame.endswith(b"\r\n"))
            reply = _json(frame)
            self.assert_schema(SESSION, reply)
            self.assertEqual(request["id"], reply["id"])
            self.assertEqual(request["op"], reply["op"])
            self.assertIs(reply["ok"], True)
        return observed

    def _assert_clock_frames(self, snapshots, label):
        observed = {
            row for sample in snapshots for row in sample if row.startswith(label + ": ")
        }
        self.assertEqual({f"{label}: {frame} end" for frame in "ABC"}, observed)

    @unittest.skipUnless(os.name == "nt" and PTY is not None, "Requires Windows and pywinpty")
    def test_terminal_motion_timed_frames_stop_on_close_remove_and_disposal(self):
        plan = {
            "3": {"milliseconds": 1100},
            "4": {"milliseconds": 360},
            "5": {"milliseconds": 1100},
            "6": {"milliseconds": 360},
            "7": {"milliseconds": 1100},
            "8": {"milliseconds": 360},
        }
        observed = self._motion_observations(_motion_test_requests(), plan)

        self._assert_clock_frames(observed["3"]["samples"], "Timed")
        selected = {
            row for sample in observed["3"]["samples"] for row in sample
            if row.startswith("Selected: ")
        }
        self.assertEqual({"Selected: Y end"}, selected)
        closed = observed["4"]
        self.assertRegex(closed["after"][0], r"^Timed: [ABC] end$")
        self.assertEqual([closed["after"]], closed["samples"])

        self._assert_clock_frames(observed["5"]["samples"], "Removable")
        removed = observed["6"]
        self.assertEqual(closed["after"], removed["after"])
        self.assertEqual([removed["after"]], removed["samples"])

        self._assert_clock_frames(observed["7"]["samples"], "Final")
        disposed = observed["8"]
        self.assertRegex(disposed["after"][-1], r"^Final: [ABC] end$")
        self.assertEqual([disposed["after"]], disposed["samples"])

    @unittest.skipUnless(os.name == "nt" and PTY is not None, "Requires Windows and pywinpty")
    def test_terminal_motion_loses_ownership_without_appending_ticks(self):
        observed = self._motion_observations(
            _motion_test_requests(external=True), {"2": {"milliseconds": 1100, "external": True}}
        )["2"]
        self._assert_clock_frames(observed["samples"], "Detached")
        after_external = observed["external"]
        self.assertRegex(after_external[0], r"^Detached: [ABC] end$")
        self.assertEqual(["External tick marker"], after_external[1:])
        self.assertEqual([after_external], observed["afterExternal"])

    def test_terminal_motion_never_appends_frames_to_redirected_stderr(self):
        settings = '[output]\ncolour = "never"\ncharacters = "ascii"\nmotion = "always"\n'
        spinner = _spinner_line(
            "Redirected", _loading_spinner(["A", "B", "C"], "timed", intervalMs=100)
        )
        with TemporaryDirectory(prefix="r3cli motion redirect ") as temporary:
            config = _configuration_file(temporary, settings)
            with RunningSession(self, config=config) as session:
                session.send("open", output="stderr")
                view = session.send("show", inputs=[_description(spinner)])["handle"]
                sleep(0.36)
                session.send("close", handle=view)
                session.send("remove", handle=view)
                session.send("close-session")
                stderr = session.expect_exit()

        self.assertEqual(["Redirected: A end"], stderr.splitlines())


    def test_help_replay_complete_and_selected_pages_follow_section_geometry(self):
        for selected in (False, True):
            with self.subTest(selected=selected), RunningSession(self) as session:
                session.send("open", output="stderr")
                session.send("show", inputs=[_help_report(selected=selected)])
                session.send("close-session")
                stderr = session.expect_exit()

                rows = stderr.strip("\r\n").splitlines()
                self.assertNotIn("\x1b", stderr)
                if selected:
                    self.assertEqual("Options", rows[0])
                    self.assertNotIn("Usage", rows)
                    self.assertNotIn("Use a saved project.", rows)
                    headings = ["Options", "Examples"]
                else:
                    self.assertEqual("Use a saved project.", rows[0])
                    self.assertIn("  modpack project use [<profile>] --local | <tag>...", rows)
                    headings = ["Usage", "Options", "Examples"]

                positions = [rows.index(heading) for heading in headings]
                self.assertEqual(sorted(positions), positions)
                for position in positions:
                    self.assertRegex(rows[position + 1], r"^(?:─+|-+)$")
                self.assertEqual(
                    len(headings),
                    sum(bool(re.fullmatch(r"─+|-+", row)) for row in rows),
                    "Help has one rule per section and no additional top/bottom banner rules",
                )
                self.assertIn("  Choose output mode.", rows)
                self.assertIn("  modpack project use demo", rows)

    def test_help_replay_preserves_affixed_syntax_across_width_boundaries(self):
        prefix = "p" * 72
        long_name = "r" * 80
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send(
                "show",
                inputs=[
                    _description(_help_syntax_line({"kind": "command", "text": prefix}, _help_profile())),
                    _description(_help_syntax_line(_help_profile(long_name))),
                ],
            )
            session.send("close-session")
            stderr = session.expect_exit()

        rows = stderr.strip("\r\n").splitlines()
        self.assertEqual([prefix, "[<profile>]", "[<" + "r" * 78, "rr>]"], rows)
        self.assertLessEqual(max(map(len, rows)), 80)

    def test_help_replay_rejects_bad_syntax_arity_and_duplicate_ids_atomically(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            for case, component, valid_in_schema in _invalid_help_reports():
                with self.subTest(case=case):
                    inputs = [_description(_line("Do not write this")), _description(component)]
                    if self.validators and not valid_in_schema:
                        frame = {"version": 1, "id": 2, "op": "show", "inputs": inputs}
                        self.assertFalse(self.validators[SESSION].is_valid(frame))
                    session.send(
                        "show", inputs=inputs, success=False, validate_request=valid_in_schema
                    )
            session.send("show", inputs=[_description(_line("Still available"))])
            session.send("close-session")
            self.assertEqual(["Still available"], session.expect_exit().splitlines())


    def test_semantic_data_renders_every_declared_type_in_field_order(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_semantic_table()])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        self.assertEqual(
            [f"{label}: {presented}" for label, _, _, _, presented in SEMANTIC_TABLE_FIELDS],
            stderr.strip("\r\n").splitlines(),
        )

    def test_semantic_data_uses_value_tags_without_inferring_from_field_names(self):
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_tagged_semantic_table()])
            session.send("close-session")
            stderr = session.expect_exit()

        lines = stderr.strip("\r\n").splitlines()
        self.assertEqual(["Size", "Declared"], lines[0].split())
        self.assertRegex(lines[1], r"^(?:─+|-+)$")
        self.assertEqual(
            ["2048 2 KiB", "1024 112.5 %", "4096 -12.5 %"],
            [" ".join(line.split()) for line in lines[2:]],
        )

    def test_semantic_data_rejects_bad_formats_sign_and_precision_atomically(self):
        cases = [
            ("strict SemVer prerelease", "semver", "1.2.3-rc.1", "1.2.3-01"),
            ("decimal precision", "percentage", "0.725", "0.00000000000000000000000000001"),
            ("decimal overflow", "transfer-rate", "12582912", "79228162514264337593543950336"),
            ("negative transfer rate", "transfer-rate", "12582912", "-1"),
            ("timestamp offset outside range", "timestamp", "2026-12-08T14:30:00+01:00",
             "2026-12-08T14:30:00+25:00"),
            ("timestamp invalid offset minutes", "timestamp", "2026-12-08T14:30:00+01:00",
             "2026-12-08T14:30:00+00:60"),
            ("negative ByteSize", "bytesize", 2048, -1),
            ("ByteSize overflow", "bytesize", 2048, 1 << 63),
            ("tag mismatches field schema", "bytesize", 2048, {"$type": "duration", "value": 2048}),
        ]
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            for label, kind, good, invalid in cases:
                with self.subTest(case=label):
                    session.send(
                        "show",
                        inputs=[
                            _description(_line("Do not write invalid batch")),
                            _invalid_semantic_table(kind, good, invalid),
                        ],
                        success=False,
                    )
            session.send("show", inputs=[_description(_line("Still available"))])
            session.send("close-session")
            self.assertEqual(["Still available"], session.expect_exit().splitlines())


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
