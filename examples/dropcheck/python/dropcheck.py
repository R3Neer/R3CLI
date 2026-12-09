"""Dropcheck command line for the packaged Python R3CLI adapter."""

import argparse
import sys
from pathlib import Path
from time import perf_counter_ns, sleep

from delivery import Check, ManifestError, read_manifest, verify_file
from presentation import (
    DESCRIPTIONS,
    LiveVerification,
    command_help,
    diagnostic,
    explanation,
    report,
    result_json,
)

from r3_cli.presentation import AdapterError, ColoredFailure, OutputConfiguration, Session


class ArgumentsError(ValueError):
    """The input does not match the command interface."""


class UnknownDiagnostic(ValueError):
    """The requested code has no authored explanation."""


class Parser(argparse.ArgumentParser):
    def error(self, message):
        raise ArgumentsError(message)


def pacing(value: str) -> int:
    if (
        not value.isascii()
        or not value.isdecimal()
        or len(value) > 4
        or int(value) > 1000
    ):
        raise argparse.ArgumentTypeError(
            "Pacing must be between 0 and 1000 milliseconds."
        )
    return int(value)


def parse(arguments):
    parser = Parser(add_help=False, allow_abbrev=False)
    commands = parser.add_subparsers(dest="command", required=True, parser_class=Parser)
    for operation in ("inspect", "verify"):
        command = commands.add_parser(operation, add_help=False, allow_abbrev=False)
        command.add_argument("manifest", type=Path)
        command.add_argument(
            "--format", choices=("human", "data", "presentation"), default="human"
        )
        if operation == "verify":
            command.add_argument("--compact", action="store_true")
            command.add_argument("--pace-ms", type=pacing, default=0)

    commands.add_parser("help", add_help=False, allow_abbrev=False).add_argument(
        "topics", nargs="*"
    )
    commands.add_parser("explain", add_help=False, allow_abbrev=False).add_argument(
        "code"
    )
    return parser.parse_args(
        ["help"] if list(arguments) in ([], ["-h"], ["--help"]) else arguments
    )


def run_operation(options, live=None):
    try:
        manifest = read_manifest(options.manifest)
    except ManifestError:
        if live is not None:
            live.fail_manifest()
        raise
    if options.command == "inspect":
        checks = [Check(file) for file in manifest.files]
    elif live is None:
        checks = [verify_file(manifest.directory, file) for file in manifest.files]
    else:
        started = perf_counter_ns()
        total = len(manifest.files)
        live.start(total)
        checks = []
        bytes_read = 0
        for file in manifest.files:
            live.current(file.path)
            result = verify_file(manifest.directory, file)
            checks.append(result)
            bytes_read += result.bytes_read
            live.completed(len(checks), bytes_read, perf_counter_ns() - started)
            if options.pace_ms:
                sleep(options.pace_ms / 1000)
        live.finish(checks)
    return manifest, checks


def help_page(options):
    if options.command == "explain":
        if options.code not in DESCRIPTIONS:
            raise UnknownDiagnostic(f"Unknown diagnostic '{options.code}'.")
        return explanation(options.code)
    topics = options.topics
    topic = topics[0] if topics and topics[0] in {"inspect", "verify"} else None
    sections = topics[1:] if topic else topics
    try:
        return command_help(topic, sections)
    except ValueError as error:
        raise ArgumentsError(str(error)) from error


def run(options):
    if options.command in {"help", "explain"}:
        page = help_page(options)
        with Session(config=OutputConfiguration.from_environment()) as session:
            session.show(page).close()
        return 0
    if options.format == "human":
        with Session(config=OutputConfiguration.from_environment()) as session:
            live = (
                LiveVerification(session, options.compact)
                if options.command == "verify"
                else None
            )
            manifest, checks = run_operation(options, live)
            session.show(report(manifest, options.command, checks)).close()
    else:
        manifest, checks = run_operation(options)
        output = (
            result_json(manifest, options.command, checks)
            if options.format == "data"
            else report(manifest, options.command, checks).to_json()
        )
        print(output)
    return int(any(check.code for check in checks))


def show_failure(code, message, config=None):
    try:
        with Session(config=config) as session:
            session.show(
                ColoredFailure("Dropcheck could not complete the command."),
                diagnostic(code, message),
            ).close()
    except AdapterError as adapter:
        print(f"{code}: {message}\nR3CLI: {adapter}", file=sys.stderr)


def main(arguments):
    try:
        return run(parse(arguments))
    except (ArgumentsError, ManifestError, UnknownDiagnostic) as error:
        codes = {
            ArgumentsError: "Dropcheck.InvalidArguments",
            ManifestError: "Dropcheck.InvalidManifest",
            UnknownDiagnostic: "Dropcheck.UnknownDiagnostic",
        }
        code = codes[type(error)]
        message = " ".join(str(error).splitlines())
        show_failure(code, message, OutputConfiguration.from_environment())
        return 2
    except AdapterError as error:
        if error.code == "Configuration.Invalid":
            show_failure("Dropcheck.InvalidArguments", " ".join(str(error).splitlines()))
        else:
            print(f"R3CLI: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    raise SystemExit(main(sys.argv[1:]))
