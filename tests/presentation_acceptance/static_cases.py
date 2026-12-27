"""Static text, layout and composed component cases."""

from .fixtures import (
    _colored_text,
    _description,
    _field_with_leader,
    _line,
    _section,
)
from .protocol import (
    SESSION,
    RunningSession,
)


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
                _line("z" * 79 + "e\u0301!"),
                {
                    "kind": "line",
                    "items": [
                        {"kind": "text", "text": "z" * 79 + "1"},
                        {"kind": "subtext", "text": "\uFE0F\u20E3"},
                    ],
                },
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
                {"kind": "banner", "title": "界a"},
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


class StaticCases:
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
        component = _line("Esc: \x1b[31mred\tend\r\nNext line\r\x9b0m\u202eRTL\u2069")
        with RunningSession(self) as session:
            session.send("open", output="stderr")
            session.send("show", inputs=[_description(component)])
            session.send("close-session")
            stderr = session.expect_exit()

        self.assertNotIn("\x1b", stderr)
        self.assertNotIn("\t", stderr)
        self.assertEqual(
            [r"Esc: \u001B[31mred\tend", r"Next line\u000D\u009B0m\u202ERTL\u2069"],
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
                "z" * 79,
                "1\uFE0F\u20E3",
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
                "=" * 18,
                "Default banner",
                "=" * 18,
                "",
                "=-" * 8 + "=",
                "Custom banner",
                "=-" * 8 + "=",
                "",
                "=" * 7,
                "界a",
                "=" * 7,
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
