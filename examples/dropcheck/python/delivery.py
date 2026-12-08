"""Read the manifest and verify the declared delivery."""

import json
import re
import stat
from dataclasses import dataclass
from datetime import date, datetime, time
from functools import partial
from hashlib import sha256
from pathlib import Path

MAX_SIZE = 2**63 - 1
SEMVER = re.compile(
    r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)"
    r"(?:-(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)"
    r"(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?"
    r"(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?"
)
TIMESTAMP = re.compile(
    r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}"
    r"(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})"
)
CALENDAR = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}")
CUTOFF = re.compile(r"[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?")
WINDOWS_DEVICE = re.compile(
    r"(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[1-9¹²³])", re.I
)


class ManifestError(ValueError):
    """The input cannot represent a valid delivery."""


@dataclass(frozen=True)
class File:
    path: str
    size: int
    checksum: bytes


@dataclass(frozen=True)
class Manifest:
    directory: Path
    title: str
    release: str
    created_at: str
    delivery_date: str
    cutoff: str
    files: tuple[File, ...]

    @property
    def total_size(self) -> int:
        return sum(file.size for file in self.files)


@dataclass(frozen=True)
class Check:
    file: File
    kind: str = "declared"
    code: str | None = None
    bytes_read: int = 0


def _text(item, key: str) -> str:
    value = item.get(key) if isinstance(item, dict) else None
    if not isinstance(value, str) or not value.strip():
        raise ManifestError(f"The '{key}' field must be a nonblank string.")
    return value


def _temporal_value(item, key, pattern, parse) -> str:
    value = _text(item, key)
    if not pattern.fullmatch(value) or value.endswith("-00:00"):
        raise ManifestError(f"The '{key}' field has an invalid date or time format.")
    try:
        # Keep the original value to preserve precision beyond Python's microseconds.
        normalized = (
            value.removesuffix("Z") + "+00:00" if value.endswith("Z") else value
        )
        exact = parse(normalized)
        if (
            isinstance(exact, datetime)
            and abs(exact.utcoffset().total_seconds()) > 14 * 3600
        ):
            raise ValueError("Offset out of range.")
        if isinstance(exact, datetime) and value[-1] != "Z" and int(value[-2:]) > 59:
            raise ValueError("Offset minutes out of range.")
    except ValueError as error:
        raise ManifestError(
            f"The '{key}' field has an invalid date or time value."
        ) from error
    return value


def _file_declarations(document) -> tuple[File, ...]:
    entries = document.get("files")
    if not isinstance(entries, list) or not entries:
        raise ManifestError("The 'files' field must be a nonempty array.")
    files = []
    paths = set()
    for entry in entries:
        name = _text(entry, "path")
        if (
            "\\" in name
            or ":" in name
            or any(part in {"", ".", ".."} for part in name.split("/"))
            or any(ord(char) < 32 or 127 <= ord(char) < 160 for char in name)
        ):
            raise ManifestError(
                "File paths must use safe relative segments separated by '/'."
            )
        folded = name.casefold()
        if folded in paths:
            raise ManifestError(f"Duplicate file path '{name}'.")
        paths.add(folded)
        size = entry.get("size")
        if type(size) is not int or not 0 <= size <= MAX_SIZE:
            raise ManifestError(
                f"The size for '{name}' must be a nonnegative signed 64-bit integer."
            )
        digest = _text(entry, "sha256")
        if not re.fullmatch(r"[a-fA-F0-9]{64}", digest):
            raise ManifestError(
                f"The SHA-256 for '{name}' must be 64 hexadecimal digits."
            )
        files.append(File(name, size, bytes.fromhex(digest)))
    for file in files:
        if any(
            parent.as_posix().casefold() in paths for parent in Path(file.path).parents
        ):
            raise ManifestError(f"A declared file is an ancestor of '{file.path}'.")
    if sum(file.size for file in files) > MAX_SIZE:
        raise ManifestError(
            "The total declared size exceeds a signed 64-bit byte count."
        )
    return tuple(files)


def read_manifest(path: Path) -> Manifest:
    try:
        document = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError, RecursionError) as error:
        raise ManifestError(f"Unable to read manifest '{path}': {error}.") from error
    title = _text(document, "title")
    if re.search(r"[\x00-\x1f\x7f-\x9f\u2028\u2029]", title):
        raise ManifestError("The 'title' field must contain one printable line.")
    release = _text(document, "version")
    if not SEMVER.fullmatch(release):
        raise ManifestError("The 'version' field must be a semantic version.")
    return Manifest(
        path.absolute().parent,
        title,
        release,
        _temporal_value(document, "createdAt", TIMESTAMP, datetime.fromisoformat),
        _temporal_value(document, "deliveryDate", CALENDAR, date.fromisoformat),
        _temporal_value(document, "cutoff", CUTOFF, time.fromisoformat),
        _file_declarations(document),
    )


def _safe_file(root: Path, relative_path: str) -> tuple[Path, int]:
    parts = relative_path.split("/")
    path = root
    for index, part in enumerate(parts):
        if not part.isprintable():
            raise OSError("Unprintable or invalid path")
        if path.drive and (
            part.endswith((".", " "))
            or WINDOWS_DEVICE.fullmatch(part.split(".")[0].rstrip())
        ):
            raise OSError("Aliased or device path")
        path = path / part
        metadata = path.lstat()
        if stat.S_ISLNK(metadata.st_mode) or (
            getattr(metadata, "st_file_attributes", 0)
            & stat.FILE_ATTRIBUTE_REPARSE_POINT
        ):
            raise OSError("Symbolic link or reparse point")
        expected = stat.S_ISREG if index == len(parts) - 1 else stat.S_ISDIR
        if not expected(metadata.st_mode):
            raise OSError("Unexpected file type")
    return path, metadata.st_size


def verify_file(root: Path, file: File) -> Check:
    bytes_read = 0
    try:
        path, actual_size = _safe_file(root, file.path)
        if actual_size != file.size:
            return Check(file, "mismatch", "File.SizeMismatch")
        digest = sha256()
        with path.open("rb") as stream:
            for chunk in iter(partial(stream.read, 128 * 1024), b""):
                digest.update(chunk)
                bytes_read += len(chunk)
        if bytes_read != file.size:
            return Check(file, "mismatch", "File.SizeMismatch", bytes_read)
        if digest.digest() != file.checksum:
            return Check(file, "mismatch", "File.HashMismatch", bytes_read)
    except FileNotFoundError:
        return Check(file, "missing", "File.Missing", bytes_read)
    except OSError:
        return Check(file, "unreadable", "File.Unreadable", bytes_read)
    return Check(file, "verified", bytes_read=bytes_read)
