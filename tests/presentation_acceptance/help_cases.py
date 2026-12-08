"""Help construction, selection and layout cases."""

import re

from .fixtures import (
    _description,
    _line,
)
from .protocol import (
    SESSION,
    RunningSession,
)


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


class HelpCases:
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
