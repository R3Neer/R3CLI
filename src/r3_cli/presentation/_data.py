from __future__ import annotations

import base64
from collections.abc import Iterable, Mapping
from dataclasses import dataclass
from datetime import date, datetime, time, timedelta
from decimal import Decimal
import os
import re
from typing import Any

from ._transport import AdapterError, Bridge, dumps, loads


class _SemanticValue:
    def presentation(self, *, bridge: str | os.PathLike[str] | None = None):
        """Return the canonical inline presentation of this semantic value."""
        from ._components import Text

        return Text(_semantic_text(self, Bridge(bridge)))


@dataclass(frozen=True)
class ByteSize(_SemanticValue):
    bytes: int

    def __post_init__(self) -> None:
        _integer(self.bytes, minimum=0)


@dataclass(frozen=True)
class Duration(_SemanticValue):
    nanoseconds: int

    def __post_init__(self) -> None:
        _integer(self.nanoseconds)


@dataclass(frozen=True)
class Timestamp(_SemanticValue):
    value: datetime | str


@dataclass(frozen=True)
class CalendarDate(_SemanticValue):
    value: date | str


@dataclass(frozen=True)
class TimeOfDay(_SemanticValue):
    value: time | str


@dataclass(frozen=True)
class SemanticVersion(_SemanticValue):
    value: str


@dataclass(frozen=True)
class Percentage(_SemanticValue):
    ratio: Decimal | str | int


@dataclass(frozen=True)
class TransferRate(_SemanticValue):
    bytes_per_second: Decimal | str | int


@dataclass(frozen=True, init=False)
class BinaryData(_SemanticValue):
    bytes: bytes

    def __init__(self, bytes: Iterable[int]) -> None:
        object.__setattr__(self, "bytes", _capture_bytes(bytes))


def _capture_bytes(value: Iterable[int]) -> bytes:
    if isinstance(value, int):
        raise TypeError("BinaryData requires byte values.")
    return bytes(value)


def _integer(value: int, minimum: int = -(2**63)) -> int:
    if type(value) is not int or not minimum <= value <= 2**63 - 1:
        raise ValueError("Expected a portable signed 64-bit integer.")
    return value


def _decimal(value: Decimal | str | int, *, nonnegative: bool = False) -> str:
    if not isinstance(value, (Decimal, str)) and type(value) is not int:
        raise TypeError("Use a decimal value, an integer or decimal text.")
    number = Decimal(value)
    if not number.is_finite() or nonnegative and number < 0:
        raise ValueError("Expected a finite decimal value in range.")
    return format(number.copy_abs() if nonnegative else number, "f")


def semantic(value: object) -> tuple[str, int | str] | None:
    if isinstance(value, ByteSize):
        return "bytesize", value.bytes
    if isinstance(value, Duration):
        return "duration", value.nanoseconds
    if isinstance(value, Timestamp):
        return "timestamp", value.value if isinstance(value.value, str) else _timestamp(value.value)
    if isinstance(value, CalendarDate):
        return "calendar-date", value.value if isinstance(value.value, str) else value.value.isoformat()
    if isinstance(value, TimeOfDay):
        return "time-of-day", value.value if isinstance(value.value, str) else _time(value.value)
    if isinstance(value, SemanticVersion):
        return "semver", value.value
    if isinstance(value, Percentage):
        return "percentage", _decimal(value.ratio)
    if isinstance(value, TransferRate):
        return "transfer-rate", _decimal(value.bytes_per_second, nonnegative=True)
    if isinstance(value, BinaryData):
        return "binary", base64.b64encode(value.bytes).decode("ascii")

    if isinstance(value, datetime):
        return "timestamp", _timestamp(value)
    if isinstance(value, date):
        return "calendar-date", value.isoformat()
    if isinstance(value, time):
        return "time-of-day", _time(value)
    if isinstance(value, timedelta):
        nanos = ((value.days * 86400 + value.seconds) * 1_000_000 + value.microseconds) * 1000
        return "duration", _integer(nanos)
    if isinstance(value, (bytes, bytearray, memoryview)):
        return "binary", base64.b64encode(bytes(value)).decode("ascii")
    return None


def _timestamp(value: datetime) -> str:
    offset = value.utcoffset()
    if offset is None or offset % timedelta(minutes=1):
        raise ValueError("A timestamp requires a whole-minute UTC offset.")
    return value.isoformat()


def _time(value: time) -> str:
    if value.tzinfo is not None:
        raise ValueError("TimeOfDay does not carry a UTC offset.")
    return value.isoformat()


def portable(value: Any) -> Any:
    return _portable(value, set())


def _portable(value: Any, ancestors: set[int]) -> Any:
    typed = semantic(value)
    if typed is not None:
        kind, exact = typed
        return {"$type": kind, "value": exact}
    if value is None or isinstance(value, (str, bool, float)):
        return value
    if isinstance(value, int):
        return _integer(value)
    if not isinstance(value, (Mapping, list, tuple)):
        raise TypeError(f"{type(value).__name__} has no portable representation.")
    identity = id(value)
    if identity in ancestors:
        raise ValueError("Portable results cannot contain cycles.")
    ancestors.add(identity)
    try:
        if isinstance(value, Mapping):
            if not all(isinstance(key, str) for key in value):
                raise TypeError("Portable records require string keys.")
            fields = {key: _portable(item, ancestors) for key, item in value.items()}
            return {"$type": "record", "value": fields} if fields.keys() == {"$type", "value"} else fields
        return [_portable(item, ancestors) for item in value]
    finally:
        ancestors.remove(identity)


def _semantic_text(value: object, bridge: Bridge) -> str:
    document = bridge.normalize("--normalize-component", {
        "mode": "construct",
        "component": {"kind": "table", "columns": [{"header": "Value", "index": 0}],
                      "rows": [[portable(value)]]},
    })
    try:
        text = document["component"]["rows"][0][0]["text"]
        if not isinstance(text, str):
            raise TypeError("Expected text in the normalized semantic cell.")
    except (KeyError, TypeError, IndexError) as error:
        raise AdapterError("Bridge.Protocol", "Expected a normalized semantic cell.") from error
    return text


def encode_result(
    data: Any,
    *,
    schema: Mapping[str, Any] | None = None,
    schema_id: str | None = None,
    bridge: str | os.PathLike[str] | None = None,
) -> str:
    """Encode and validate native Python values with the portable result contract."""
    if schema_id is not None and (schema is None or not isinstance(schema_id, str)):
        raise ValueError("A named result needs a schema ID and its resolved schema.")
    envelope = {"version": 1, "data": portable(data)}
    if schema is not None:
        envelope["schema"] = schema
    arguments = () if schema_id is None else ("--schema-id", schema_id)
    return dumps(Bridge(bridge).normalize("--encode-result", envelope, *arguments))


def decode_result(
    document: str | bytes | Mapping[str, Any],
    *,
    bridge: str | os.PathLike[str] | None = None,
    schemas: Mapping[str, Mapping[str, Any]] | None = None,
    preserve_types: bool = False,
) -> Any:
    """Validate a versioned result and project its data to exact Python values."""
    try:
        envelope = dict(document) if isinstance(document, Mapping) else loads(document)
    except (TypeError, ValueError) as error:
        raise AdapterError("Result.Invalid", str(error)) from error
    if isinstance(envelope, dict) and isinstance(identifier := envelope.get("schema"), str) and schemas is not None:
        if identifier not in schemas:
            raise AdapterError("Result.UnknownSchema", f"Unknown result schema {identifier!r}.")
        envelope = {**envelope, "schema": schemas[identifier]}
    normalized = Bridge(bridge).normalize("--normalize-result", envelope)
    if "data" not in normalized:
        raise AdapterError("Bridge.Protocol", "The normalized result has no data.")
    return _project(normalized["data"], preserve_types)


_SEMANTIC_TYPES = {
    "bytesize": ByteSize, "duration": Duration, "timestamp": Timestamp,
    "calendar-date": CalendarDate, "time-of-day": TimeOfDay, "semver": SemanticVersion,
    "percentage": Percentage, "transfer-rate": TransferRate, "binary": BinaryData,
}

_FRACTION = re.compile(r"\.([0-9]+)")


def _project(value: Any, preserve_types: bool) -> Any:
    if isinstance(value, list):
        return [_project(item, preserve_types) for item in value]
    if not isinstance(value, dict):
        return value
    if value.keys() != {"$type", "value"}:
        return {key: _project(item, preserve_types) for key, item in value.items()}

    kind, exact = value["$type"], value["value"]
    if kind == "record":
        return {key: _project(item, preserve_types) for key, item in exact.items()}
    if preserve_types:
        constructor = _SEMANTIC_TYPES.get(kind)
        if constructor is None:
            raise AdapterError("Bridge.Protocol", f"Unknown normalized type {kind!r}.")
        return constructor(base64.b64decode(exact, validate=True) if kind == "binary" else exact)
    if kind == "duration":
        return timedelta(microseconds=exact // 1000) if exact % 1000 == 0 else exact
    if kind in {"timestamp", "time-of-day"}:
        fraction = _FRACTION.search(exact)
        if fraction and any(digit != "0" for digit in fraction[1][6:]):
            return exact
        return datetime.fromisoformat(exact) if kind == "timestamp" else time.fromisoformat(exact)
    if kind == "calendar-date":
        return date.fromisoformat(exact)
    if kind in {"percentage", "transfer-rate"}:
        return Decimal(exact)
    if kind == "binary":
        return base64.b64decode(exact, validate=True)
    if kind in {"bytesize", "semver"}:
        return exact
    raise AdapterError("Bridge.Protocol", f"Unknown normalized type {kind!r}.")
