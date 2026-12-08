"""Explicit and timed loading presentation cases."""

from time import sleep

from .fixtures import (
    _description,
    _line,
    _loading_spinner,
    _spinner_line,
)
from .protocol import (
    SESSION,
    RunningSession,
)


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


class LoadingCases:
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
