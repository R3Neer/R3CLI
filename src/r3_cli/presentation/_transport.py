from __future__ import annotations

import json
import os
from pathlib import Path
import subprocess
from typing import Any


class AdapterError(RuntimeError):
    """An error returned by or communicating with the R3CLI bridge."""

    def __init__(self, code: str, message: str, path: str | None = None) -> None:
        super().__init__(message)
        self.code = code
        self.path = path


class Bridge:
    def __init__(self, path: str | os.PathLike[str] | None = None) -> None:
        self.path = path

    def command(self, *arguments: str) -> list[str]:
        path = self.path if self.path is not None else os.environ.get("R3CLI_BRIDGE")
        if not path:
            raise AdapterError("Bridge.NotConfigured", "Pass a bridge path or set R3CLI_BRIDGE.")
        endpoint = Path(path).expanduser().resolve()
        if not endpoint.is_file():
            raise AdapterError("Bridge.NotFound", f"R3CLI bridge '{endpoint}' does not exist.")
        command = [str(endpoint)]
        if endpoint.suffix.lower() == ".dll":
            command.insert(0, os.environ.get("R3CLI_DOTNET") or "dotnet")
        return [*command, *arguments]

    def normalize(self, operation: str, data: object, *arguments: str) -> dict[str, Any]:
        command = self.command(operation, *arguments)
        try:
            process = subprocess.run(
                command,
                input=dumps(data).encode("utf-8"),
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                timeout=30,
                check=False,
            )
        except (OSError, subprocess.TimeoutExpired) as error:
            raise AdapterError("Bridge.Transport", str(error)) from error
        if process.returncode:
            reason = process.stderr.decode("utf-8", errors="replace").strip()
            raise AdapterError("Bridge.InvalidInput", reason or f"Bridge exited with status {process.returncode}.")
        try:
            result = loads(process.stdout.decode("utf-8"))
        except (UnicodeError, ValueError) as error:
            raise AdapterError("Bridge.Protocol", "The bridge did not return valid UTF-8 JSON.") from error
        if not isinstance(result, dict) or type(result.get("version")) is not int or result["version"] != 1:
            raise AdapterError("Bridge.Protocol", "The bridge did not return a version 1 document.")
        return result


def dumps(value: object) -> str:
    return json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":"))


def loads(value: str | bytes) -> Any:
    def pairs(members: list[tuple[str, Any]]) -> dict[str, Any]:
        result: dict[str, Any] = {}
        for key, member in members:
            if key in result:
                raise ValueError(f"Duplicate JSON property {key!r}.")
            result[key] = member
        return result

    def constant(name: str) -> None:
        raise ValueError(f"{name!r} is not valid JSON.")

    return json.loads(value, object_pairs_hook=pairs, parse_constant=constant)
