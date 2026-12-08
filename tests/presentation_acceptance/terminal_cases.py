"""Destination width, repainting and animation in an actual pseudoterminal."""

import json
import os
import re
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from time import sleep

from .fixtures import (
    _configuration_file,
    _description,
    _line,
    _loading_spinner,
    _spinner_line,
)
from .protocol import (
    SESSION,
    RunningSession,
    _json,
)
from .terminal_driver import (
    CONPTY_MOTION_DRIVER,
    CONPTY_REPAINT_DRIVER,
    PTY,
    _capture_conpty,
)


def _window_test_requests():
    separator = _description({"kind": "separator", "symbol": "="})
    return [
        {"version": 1, "id": 1, "op": "open", "output": "stderr"},
        {"version": 1, "id": 2, "op": "show", "inputs": [separator]},
        {"version": 1, "id": 3, "op": "show", "inputs": [separator]},
        {"version": 1, "id": 4, "op": "close-session"},
    ]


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


class TerminalCases:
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
