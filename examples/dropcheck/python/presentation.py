"""Compose Dropcheck's screens and help using public R3CLI components."""

import json
from base64 import b64encode
from dataclasses import dataclass, field
from decimal import Decimal

from delivery import Check, Manifest

import r3_cli.presentation as ui

LEADER = ui.TabLeader(19, ui.Symbol("."))
DESCRIPTIONS = {
    "File.Missing": (
        "The declared file is missing.",
        "Restore it at the declared relative path.",
    ),
    "File.SizeMismatch": (
        "The file size differs from the manifest.",
        "Restore the file from the delivery source.",
    ),
    "File.HashMismatch": (
        "The SHA-256 differs from the manifest.",
        "Restore the original file and verify again.",
    ),
    "File.Unreadable": (
        "The file could not be read safely.",
        "Use a regular file within the delivery directory.",
    ),
    "Dropcheck.InvalidArguments": (
        "The command or option is invalid.",
        "Check the supported command syntax.",
    ),
    "Dropcheck.InvalidManifest": (
        "The manifest does not describe a valid delivery.",
        "Correct the manifest and retry.",
    ),
    "Dropcheck.UnknownDiagnostic": (
        "The diagnostic code is unknown.",
        "Use a code printed by Dropcheck.",
    ),
}
LABELS = {
    "declared": "Declared",
    "verified": "Verified",
    "missing": "Missing",
    "mismatch": "Mismatch",
    "unreadable": "Unreadable",
}


def diagnostic(code, message, *, path=None):
    action = DESCRIPTIONS[code][1]
    level = (
        ui.DiagnosticLevel.WARNING
        if code == "File.Missing"
        else ui.DiagnosticLevel.ERROR
    )
    return ui.Diagnostic(level, code, message, details=path, recovery=action)


def _report_heading(manifest):
    return ui.View(
        ui.Banner(manifest.title, ui.Symbol("=")),
        ui.Line(
            ui.Text("Delivery "),
            ui.ColoredText.from_token(manifest.release, "accent.foreground"),
        ),
        ui.Title("Manifest"),
        ui.Field("Release", ui.SemanticVersion(manifest.release), LEADER),
        ui.Field("Created", ui.Timestamp(manifest.created_at), LEADER),
        ui.Field("Delivery date", ui.CalendarDate(manifest.delivery_date), LEADER),
        ui.Field("Cutoff", ui.TimeOfDay(manifest.cutoff), LEADER),
        ui.Field("Total size", ui.ByteSize(manifest.total_size), LEADER),
        ui.Separator(),
        ui.BlankLine(),
    )


@dataclass
class _Node:
    name: str
    children: dict[str, "_Node"] = field(default_factory=dict)
    check: Check | None = None

    def data(self):
        if self.check is None:
            return {"name": self.name, "kind": "directory"}
        return {
            "name": self.name,
            "path": self.check.file.path,
            "kind": self.check.kind,
            "size": ui.ByteSize(self.check.file.size),
        }

    def display(self):
        return (
            ui.Line(self.name + "/")
            if self.check is None
            else ui.Line(self.name, ui.Subtext(f"  {LABELS[self.check.kind]}"))
        )


def _tree(checks):
    root = _Node("Delivery")
    for check in checks:
        node = root
        directories = check.file.path.split("/")
        for name in directories:
            node = node.children.setdefault(name, _Node(name))
        node.check = check
    return ui.Tree.from_data(
        root,
        data=_Node.data,
        children=lambda node: node.children.values(),
        presentation=_Node.display,
    )


def _file_table(checks):
    return ui.Table(
        [
            ui.Column("File", field="path"),
            ui.Column("Size", field="size", alignment=ui.Alignment.RIGHT),
            ui.Column("Status", field="status"),
        ],
        [
            {
                "path": check.file.path,
                "size": ui.ByteSize(check.file.size),
                "status": LABELS[check.kind],
                "sha256": ui.BinaryData(check.file.checksum),
            }
            for check in checks
        ],
    )


def _outcome(operation, checks):
    if operation == "inspect":
        return ui.Section(
            "Outcome",
            ui.Info("Listed files in manifest order."),
            ui.ColoredInfo("Verification is available from the verify command."),
        )
    issues = [check for check in checks if check.code]
    if not issues:
        return ui.Section(
            "Outcome",
            ui.Success("Verified all declared files."),
            ui.ColoredSuccess(f"{len(checks)} files match the manifest."),
        )
    warnings = []
    for check in issues:
        if check.kind == "missing":
            warnings.append(ui.Warning(f"{check.file.path} is missing."))
        warnings.append(
            diagnostic(check.code, DESCRIPTIONS[check.code][0], path=check.file.path)
        )
    return ui.Section(
        "Outcome",
        ui.ColoredWarning(f"{len(issues)} files need attention."),
        ui.Failure("Verification finished with issues."),
        *warnings,
        ui.LiteralBlock("dropcheck explain File.HashMismatch"),
    )


def report(manifest, operation, checks):
    return ui.View(
        _report_heading(manifest),
        ui.Section(
            "Files", _file_table(checks), ui.Section("Directory tree", _tree(checks))
        ),
        _outcome(operation, checks),
    )


def _tag(kind, value):
    return {"$type": kind, "value": value}


def result_json(manifest: Manifest, operation, checks):
    kind = (
        "inspection"
        if operation == "inspect"
        else "issues"
        if any(item.code for item in checks)
        else "verified"
    )
    files = [
        {
            "path": item.file.path,
            "size": _tag("bytesize", item.file.size),
            "sha256": _tag("binary", b64encode(item.file.checksum).decode("ascii")),
            "kind": item.kind,
            "code": item.code,
        }
        for item in checks
    ]
    envelope = {
        "version": 1,
        "data": {
            "operation": operation,
            "kind": kind,
            "title": manifest.title,
            "release": _tag("semver", manifest.release),
            "createdAt": _tag("timestamp", manifest.created_at),
            "deliveryDate": _tag("calendar-date", manifest.delivery_date),
            "cutoff": _tag("time-of-day", manifest.cutoff),
            "totalSize": _tag("bytesize", manifest.total_size),
            "files": files,
        },
    }
    # The Python adapter validates and projects results. Keep the original tagged values on the wire.
    ui.decode_result(envelope)
    return json.dumps(
        envelope, ensure_ascii=True, separators=(",", ":"), allow_nan=False
    )


class LiveVerification:
    def __init__(self, session, compact):
        self.session = session
        self.compact = compact
        session.show(
            ui.Activity("Starting verification."),
            ui.ColoredActivity("Checking the local delivery."),
        ).close()
        self.stages = session.show(
            self._stages(
                ui.TaskState.RUNNING, ui.TaskState.PENDING, ui.TaskState.PENDING
            )
        )
        self.current = None

    @staticmethod
    def _stages(read, check, summarize):
        spinner = ui.Spinner(ui.TimedFrames())
        return ui.StagesDisplay(
            "Verification",
            ui.ActivityDisplay("Read manifest", state=read, spinner=spinner),
            ui.ActivityDisplay("Check files", state=check, spinner=spinner),
            ui.ActivityDisplay("Summarize", state=summarize),
        )

    def start(self):
        self.stages.update(
            self._stages(
                ui.TaskState.SUCCEEDED, ui.TaskState.RUNNING, ui.TaskState.PENDING
            )
        )
        self.current = self.session.show(ui.View(ui.Subtext("Waiting for files.")))

    def progress(self, path, completed, total):
        indicator = (
            ui.ProgressBar(completed, total)
            if self.compact
            else ui.ProgressDisplay(
                "Verify delivery", ui.TaskProgress(completed, total, "files")
            )
        )
        self.current.update(ui.View(ui.Field("Current file", path, LEADER), indicator))

    def finish(self, checks, elapsed):
        self.current.remove()
        check_state = (
            ui.TaskState.FAILED
            if any(item.code for item in checks)
            else ui.TaskState.SUCCEEDED
        )
        self.stages.update(
            self._stages(ui.TaskState.SUCCEEDED, check_state, ui.TaskState.SUCCEEDED)
        )
        self.stages.close()

        fields = [
            ui.Field("Completion", ui.Percentage(Decimal(1)), LEADER),
            ui.Field("Elapsed", ui.Duration(elapsed), LEADER),
        ]
        bytes_read = sum(item.bytes_read for item in checks)
        if elapsed and bytes_read:
            rate = round(Decimal(bytes_read) * 10**9 / elapsed, 2)
            fields.append(ui.Field("Read rate", ui.TransferRate(rate), LEADER))
        self.session.show(ui.Section("Verification metrics", *fields)).close()


def command_help(topic, sections):
    options = [
        ui.Line(
            ui.OptionName("format"),
            " ",
            ui.Alternatives("human", "data", "presentation"),
        ),
    ]
    if topic != "inspect":
        options.extend(
            [
                ui.Line(ui.OptionName("compact"), " Use a compact progress bar."),
                ui.Line(ui.OptionName("pace-ms"), " ", ui.ArgumentName("milliseconds")),
            ]
        )
    operations = ("inspect", "verify") if topic is None else (topic,)
    page = ui.Help(
        "Inspect and verify a local delivery against a JSON manifest.",
        ui.UsageSection(
            *(
                ui.Line(
                    ui.Command("dropcheck"),
                    " ",
                    ui.SyntaxSequence(
                        action,
                        ui.ArgumentName("manifest"),
                        ui.Optional(ui.OptionName("format")),
                    ),
                )
                for action in operations
            ),
            ui.Line(
                ui.Command("dropcheck"),
                " ",
                ui.SyntaxSequence(
                    "help",
                    ui.Optional(ui.Alternatives("inspect", "verify")),
                    ui.Repeated(ui.ArgumentName("section")),
                ),
            ),
        ),
        ui.SubcommandsSection(
            ui.Field("inspect", "Show the declared delivery."),
            ui.Field("verify", "Check size and SHA-256."),
            ui.Field("help", "Show this help."),
            ui.Field("explain", "Describe a diagnostic."),
        ),
        ui.ParametersSection(
            ui.Field("manifest", "Path to a Dropcheck manifest."),
            ui.Field("section", "Help section ID."),
        ),
        ui.OptionsSection(*options),
        ui.ExamplesSection(
            ui.LiteralBlock(f"dropcheck {topic or 'inspect'} manifest.json")
        ),
        ui.InputOutputSection(
            ui.Field("stdin", "Unused."),
            ui.Field("stdout", "A JSON document when requested."),
            ui.Field("stderr", "Human presentation and diagnostics."),
        ),
        ui.NotesSection("File checks are read-only."),
    )
    return page.select_sections(*sections)


def explanation(code):
    message, action = DESCRIPTIONS[code]
    return ui.Help(
        f"{code} — {message}",
        ui.HelpSection("cause", "Cause", message),
        ui.HelpSection("action", "Action", action),
        ui.ExamplesSection(ui.LiteralBlock(f"dropcheck explain {code}")),
    )
