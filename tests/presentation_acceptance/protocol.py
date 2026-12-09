"""Protocol fixtures and execution of a real bridge child process."""

import json
import subprocess
from pathlib import Path
from queue import Empty, Queue
from tempfile import TemporaryFile
from threading import Thread

try:
    from jsonschema import Draft202012Validator
    from referencing import Registry, Resource
except ImportError:
    Draft202012Validator = None
SCHEMA_NAMES = {
    "adapter-session-v1.schema.json": "urn:r3cli:adapter-session:v1",
    "adapter-session-v2.schema.json": "urn:r3cli:adapter-session:v2",
    "component-input-v1.schema.json": "urn:r3cli:component-input:v1",
    "structured-result-v1.schema.json": "urn:r3cli:structured-result:v1",
    "presentation-component-v1.schema.json": "urn:r3cli:presentation-component:v1",
}

SESSION = "urn:r3cli:adapter-session:v1"
RESULT = "urn:r3cli:structured-result:v1"
PRESENTATION = "urn:r3cli:presentation-component:v1"
SCHEMA_DIR = Path(__file__).resolve().parents[2] / "docs" / "schemas"
TIMEOUT = 15


def _unique_pairs(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate JSON key {key!r}")
        result[key] = value
    return result


def _reject_constant(token):
    raise ValueError(f"{token} is not JSON")


def _json(raw):
    return json.loads(
        raw.decode("utf-8"),
        object_pairs_hook=_unique_pairs,
        parse_constant=_reject_constant,
    )


def _schema_validators():
    if Draft202012Validator is None:
        return {}
    registry = Registry()
    schemas = {}
    for file_name, uri in SCHEMA_NAMES.items():
        document = _json((SCHEMA_DIR / file_name).read_bytes())
        if document["$id"] != uri:
            raise ValueError(f"{file_name} has unexpected schema ID {document['$id']}")
        Draft202012Validator.check_schema(document)
        schemas[uri] = document
        registry = registry.with_resource(uri, Resource.from_contents(document))
    return {
        uri: Draft202012Validator(schema, registry=registry)
        for uri, schema in schemas.items()
    }


class RunningSession:
    """A session client that demands each reply before it sends its next request."""

    def __init__(self, checks, *, config=None, environment=None):
        self.checks = checks
        self.stderr = TemporaryFile()
        command = [*checks.command, "--session"]
        if config is not None:
            command.extend(("--config", str(config)))
        self.process = subprocess.Popen(
            command,
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=self.stderr,
            env=checks.environment if environment is None else environment,
        )
        self.lines = Queue()
        self.reader = Thread(target=self._read_stdout, daemon=True)
        self.reader.start()
        self.request_id = 0

    def _read_stdout(self):
        for line in self.process.stdout:
            self.lines.put(line)
        self.lines.put(b"")

    def send(
        self, operation, *, success=True, separator=b"\n", validate_request=True, **fields
    ):
        self.request_id += 1
        request = {"version": 1, "id": self.request_id, "op": operation, **fields}
        if validate_request:
            self.checks.assert_schema(SESSION, request)
        frame = json.dumps(request, ensure_ascii=False).encode("utf-8")
        self.process.stdin.write(frame + separator)
        self.process.stdin.flush()
        reply = self.read_frame()
        self.checks.assertEqual(self.request_id, reply["id"])
        self.checks.assertIs(reply["ok"], success)
        if success:
            self.checks.assertEqual(operation, reply["op"])
        else:
            self.checks.assertTrue(reply["error"]["code"])
            self.checks.assertTrue(reply["error"]["message"])
        return reply

    def _next_line(self):
        try:
            return self.lines.get(timeout=TIMEOUT)
        except Empty:
            raise AssertionError("Session did not emit a response or EOF in time") from None

    def read_frame(self):
        raw = self._next_line()
        self.checks.assertTrue(raw.endswith(b"\n"), f"Expected a complete frame, got {raw!r}")
        self.checks.assertFalse(raw.endswith(b"\r\n"), f"Expected LF framing, got {raw!r}")
        response = _json(raw)
        self.checks.assert_schema(SESSION, response)
        self.checks.assertEqual(1, response["version"])
        return response

    def expect_exit(self, *, disconnect=False):
        if disconnect:
            self.process.stdin.close()
        self.checks.assertEqual(
            b"", self._next_line(), "Unexpected stdout after the final response"
        )
        self.checks.assertEqual(0, self.process.wait(timeout=TIMEOUT))
        self.stderr.seek(0)
        return self.stderr.read().decode("utf-8")

    def __enter__(self):
        return self

    def __exit__(self, *_):
        if self.process.poll() is None:
            self.process.kill()
        self.process.wait(timeout=TIMEOUT)
        self.reader.join(timeout=TIMEOUT)
        self.process.stdin.close()
        self.process.stdout.close()
        self.stderr.close()
