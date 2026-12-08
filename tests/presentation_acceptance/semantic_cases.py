"""Semantic values and schema validation cases."""

from base64 import b64encode

from .fixtures import (
    _description,
    _line,
)
from .protocol import (
    RunningSession,
)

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


class SemanticCases:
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
