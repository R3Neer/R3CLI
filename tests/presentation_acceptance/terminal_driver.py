"""Windows pseudoterminal and screen fixtures."""

import re
import subprocess
import sys
from time import monotonic, sleep

try:
    from winpty import PTY, Backend
except ImportError:
    PTY = None

from .protocol import (
    TIMEOUT,
)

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
