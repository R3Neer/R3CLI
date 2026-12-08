"""Tree and table layout cases."""

from .fixtures import (
    _description,
    _line,
    _section,
)
from .protocol import (
    SESSION,
    RunningSession,
)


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


class CollectionCases:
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
