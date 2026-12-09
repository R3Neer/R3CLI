from __future__ import annotations

from contextvars import ContextVar, Token
from dataclasses import dataclass, replace
import os
import re
from pathlib import Path
from types import TracebackType
from typing import Any, Self, TypeVar

from uuid import uuid4

from ._bindings import State, _Binding, _BoundNode, _lock, _require_mutable
from ._components import Component, Diagnostic, _ViewNode, _items, _placing, _table_hints
from ._connection import MAX_FRAME_SIZE, LocalConnection
from ._progress import TaskDisplay, TaskProgress
from ._transport import AdapterError, Bridge, dumps, loads


_active: ContextVar[Session | None] = ContextVar("r3cli_presentation_session", default=None)


def current_session() -> Session:
    session = _active.get()
    if session is None:
        raise AdapterError("Session.NotOpen", "Open a presentation Session before showing content.")
    return session


class PresentationHandle:
    """Control the lifetime of a mounted presentation."""

    def __init__(self) -> None:
        self._owner: Session | None = None
        self._identifier: str | None = None
        self._generation: int | None = None

    def _bind(self, owner: Session, identifier: str) -> None:
        self._owner = owner
        self._identifier = identifier
        self._generation = owner._generation

    def _session(self) -> Session:
        if self._owner is None:
            raise AdapterError("View.Unknown", "The view has not been mounted.")
        return self._owner

    def close(self) -> None:
        self._session().close(self)

    def remove(self) -> None:
        self._session().remove(self)


_Handle = TypeVar("_Handle", bound=PresentationHandle)


class ViewHandle(PresentationHandle):
    """Update an ordered group of presentation components."""

    def update(self, *content) -> ViewHandle:
        return self._session().update(self, *content)


class TaskHandle(PresentationHandle):
    """Update a task and finish it with an explicit outcome."""

    def update(self, display: TaskDisplay) -> None:
        self._session().update(self, display)

    def succeed(self, *, progress: TaskProgress | None = None) -> None:
        """Finish successfully, optionally replacing the last counts."""
        self._session()._finish_task(self, "succeeded", progress=progress)

    def fail(self, diagnostic: Diagnostic | None = None, *, progress: TaskProgress | None = None) -> None:
        """Finish with a failure and optional updated diagnostic and counts."""
        self._session()._finish_task(self, "failed", diagnostic, progress=progress)

    def cancel(self, *, progress: TaskProgress | None = None) -> None:
        """Cancel the task, optionally replacing the last counts."""
        self._session()._finish_task(self, "cancelled", progress=progress)


@dataclass(frozen=True)
class OutputConfiguration:
    """Select a TOML path and optional host-provided terminal background."""

    path: Path | None = None
    terminal_background: str | None = None

    @classmethod
    def load(cls, path: str | os.PathLike[str]) -> OutputConfiguration:
        """Select a TOML file to validate when the session opens."""
        return cls(Path(path).expanduser().resolve())

    @classmethod
    def from_environment(cls) -> OutputConfiguration:
        """Read the current R3CLI_CONFIG selection, using defaults for unset or blank values."""
        path = os.environ.get("R3CLI_CONFIG")
        return cls.load(path) if path and path.strip() else cls()

    def with_terminal_background(self, value: str | None) -> OutputConfiguration:
        """Provide the known default terminal background as #RRGGBB."""
        if value is not None and not re.fullmatch(r"#[0-9a-fA-F]{6}", value):
            raise ValueError("Expected a terminal background in #RRGGBB form.")
        return replace(self, terminal_background=value)


class Session:
    """One local presentation connection. Use a with block to release it."""

    def __init__(
        self,
        bridge: str | os.PathLike[str] | None = None,
        *,
        config: OutputConfiguration | str | os.PathLike[str] | None = None,
        output_file: str | os.PathLike[str] | None = None,
        output: str = "stderr",
    ) -> None:
        self._bridge = Bridge(bridge)
        self._config = config if isinstance(config, OutputConfiguration) else (
            OutputConfiguration.load(config) if config is not None else OutputConfiguration()
        )
        if output not in ("stderr", "stdout"):
            raise ValueError("Expected stderr or stdout output.")
        if output == "stdout" and output_file is not None:
            raise ValueError("Choose stdout or an output file.")
        self._output = output
        self._output_file = None if output_file is None else Path(output_file).expanduser().resolve()
        self._connection: LocalConnection | None = None
        self._lock = _lock
        self._bindings: dict[str, _Binding] = {}
        self._state_slots: dict[State, dict[str, _Binding]] = {}
        self._next_id = 0
        self._generation = 0
        self._active_token: Token | None = None

    def __enter__(self) -> Self:
        _require_mutable()
        with self._lock:
            if self._connection is not None or self._active_token is not None:
                raise RuntimeError("The session is already open.")
            self._connection = LocalConnection.open(self._bridge)
            self._next_id = 0
            try:
                output = {"kind": self._output} if self._output_file is None else {
                    "kind": "file", "path": str(self._output_file),
                }
                config = {}
                if self._config.path is not None:
                    config["path"] = str(self._config.path)
                if self._config.terminal_background is not None:
                    config["terminalBackground"] = self._config.terminal_background
                self._request("open", output=output, config=config)
            except BaseException:
                self._release()
                raise
            self._generation += 1
            self._active_token = _active.set(self)
            return self

    def __exit__(
        self,
        exc_type: type[BaseException] | None,
        exc: BaseException | None,
        traceback: TracebackType | None,
    ) -> None:
        try:
            self.close()
        except AdapterError:
            if exc is None:
                raise
        finally:
            if self._active_token is not None:
                _active.reset(self._active_token)
                self._active_token = None

    def show(self, *content) -> ViewHandle | TaskHandle:
        with self._lock:
            components = _items(content, Component)
            root_kind = "task" if len(components) == 1 and isinstance(components[0], TaskDisplay) else "view"
            reply = self._place("show", components, rootKind=root_kind)
            handle_type = TaskHandle if root_kind == "task" else ViewHandle
            handle = handle_type()
            handle._bind(self, reply["handle"])
            return handle

    def update(self, view: _Handle, *content) -> _Handle:
        with self._lock:
            identifier = self._handle(view)
            components = _items(content, Component)
            if isinstance(view, TaskHandle) and (len(components) != 1 or not isinstance(components[0], TaskDisplay)):
                raise AdapterError("Task.Expected", "Expected exactly one task display.")
            reply = self._place("update", components, handle=identifier)
            if reply["handle"] != identifier:
                self._protocol_error("The bridge changed the view handle during an update.")
            return view

    def close(self, view: PresentationHandle | None = None) -> None:
        _require_mutable()
        with self._lock:
            if view is not None:
                self._reconcile_bindings(self._request("close", handle=self._handle(view)))
                return
            if self._connection is not None:
                try:
                    self._request("close-session")
                finally:
                    self._release()

    def remove(self, view: PresentationHandle) -> None:
        with self._lock:
            self._reconcile_bindings(self._request("remove", handle=self._handle(view)))

    def _finish_task(self, task: TaskHandle, outcome: str, diagnostic: Diagnostic | None = None,
                     *, progress: TaskProgress | None = None) -> None:
        with self._lock:
            fields = {}
            if progress is not None:
                if not isinstance(progress, TaskProgress) or progress.total is None:
                    raise ValueError("Final progress needs a known total.")
                fields["progress"] = progress._node()
            if diagnostic is not None:
                if not isinstance(diagnostic, Diagnostic):
                    raise TypeError("Expected a Diagnostic.")
                fields["diagnostic"] = diagnostic._node(self._bridge)
            self._reconcile_bindings(self._request("finish-task", handle=self._handle(task), outcome=outcome, **fields))

    def _place(self, operation: str, components: tuple, **fields: Any) -> dict[str, Any]:
        _require_mutable()
        self._get_connection()
        mounts: list[dict] = []
        pending: dict[str, PresentationHandle] = {}
        seen: set[str] = set()
        annotations = []
        binding_keys = {}

        def collect(node, path):
            if isinstance(node, _BoundNode):
                key = uuid4().hex
                annotations.append({"key": key, "path": list(path), "kind": node.binding.kind})
                binding_keys[key] = node.binding
                return
            if isinstance(node, _ViewNode):
                view = node.view
                key = view._mount_key
                if key in seen:
                    raise AdapterError("Mount.Invalid", "A view cannot occupy two positions in one placement.")
                seen.add(key)
                mounts.append({"key": key, "path": list(path)})
                handle = view.handle
                if handle._owner is not None:
                    self._handle(handle)
                    return
                pending[key] = handle
            if isinstance(node, dict):
                for name, child in node.items():
                    collect(child, (*path, name))
            elif isinstance(node, list):
                for index, child in enumerate(node):
                    collect(child, (*path, index))

        token = _placing.set(True)
        try:
            inputs = [component._input(self._bridge) for component in components]
        finally:
            _placing.reset(token)
        for index, item in enumerate(inputs):
            if item["mode"] == "description":
                collect(item["document"]["component"], (index,))

        reply = self._request(operation, inputs=inputs, mounts=mounts, bindings=annotations, **fields)
        self._reconcile_bindings(reply, binding_keys)
        mounted = (reply.get("changes") or {}).get("mounted") if isinstance(reply.get("changes"), dict) else None
        if not isinstance(mounted, list):
            self._protocol_error("The bridge returned no view placement map.")
        placements = {}
        for entry in mounted:
            if (not isinstance(entry, dict) or not isinstance(entry.get("key"), str)
                    or not isinstance(entry.get("handle"), str) or not entry["handle"]
                    or entry.get("kind") not in ("view", "task") or entry["key"] in placements):
                self._protocol_error("The bridge sent an invalid view placement.")
            expected = pending.get(entry["key"])
            if expected is None or (entry["kind"] == "task") != isinstance(expected, TaskHandle):
                self._protocol_error("The bridge returned the wrong handle kind.")
            placements[entry["key"]] = entry["handle"]
        if placements.keys() != pending.keys() or len(set(placements.values())) != len(placements):
            self._protocol_error("The bridge did not mount the requested views.")
        for key, handle in pending.items():
            handle._bind(self, placements[key])
        return reply

    def _publish_state(self, state: State) -> None:
        slots = self._state_slots.get(state)
        if not slots:
            return
        updates = []
        for identifier, binding in slots.items():
            node = binding.render(self._bridge)
            data = {"mode": "description", "document": {"version": 1, "component": node}}
            hints = list(_table_hints(node))
            if hints:
                data["tableColumnCategories"] = hints
            updates.append({"binding": identifier, "input": data})
        self._reconcile_bindings(self._request("bind-update", updates=updates))

    def _reconcile_bindings(self, reply, pending=None) -> None:
        pending = {} if pending is None else pending
        changes = reply.get("changes")
        if not isinstance(changes, dict):
            self._protocol_error("The bridge returned no binding changes.")
        attached, detached = changes.get("attached"), changes.get("detached")
        if not isinstance(attached, list) or not isinstance(detached, list):
            self._protocol_error("The bridge sent invalid binding changes.")
        attached_slots = {}
        attached_keys = set()
        for entry in attached:
            if not isinstance(entry, dict):
                self._protocol_error("The bridge sent an invalid binding attachment.")
            key, identifier = entry.get("key"), entry.get("binding")
            if (not isinstance(key, str) or key not in pending or key in attached_keys
                    or not isinstance(identifier, str) or not identifier
                    or identifier in self._bindings or identifier in attached_slots):
                self._protocol_error("The bridge sent an invalid binding attachment.")
            attached_keys.add(key)
            attached_slots[identifier] = pending[key]
        if attached_keys != pending.keys():
            self._protocol_error("The bridge did not attach the requested bindings.")
        if (any(not isinstance(identifier, str) or identifier not in self._bindings for identifier in detached)
                or len(set(detached)) != len(detached)):
            self._protocol_error("The bridge detached an unknown binding.")
        for identifier in detached:
            binding = self._bindings.pop(identifier)
            slots = self._state_slots[binding.source]
            del slots[identifier]
            if not slots:
                del self._state_slots[binding.source]
                binding.source._sessions.discard(self)
        for identifier, binding in attached_slots.items():
            self._bindings[identifier] = binding
            self._state_slots.setdefault(binding.source, {})[identifier] = binding
            binding.source._sessions.add(self)

    def _handle(self, view: PresentationHandle) -> str:
        if not isinstance(view, PresentationHandle) or view._owner is not self or view._generation != self._generation:
            raise ValueError("The view belongs to another presentation connection.")
        assert view._identifier is not None
        return view._identifier

    def _get_connection(self) -> LocalConnection:
        if self._connection is None:
            raise AdapterError("Session.NotOpen", "The presentation session is closed.")
        return self._connection

    def _request(self, operation: str, **fields: Any) -> dict[str, Any]:
        _require_mutable()
        connection = self._get_connection()
        identifier = self._next_id + 1
        message = dumps({"version": 2, "id": identifier, "op": operation, **fields}).encode("utf-8")
        if len(message) > MAX_FRAME_SIZE:
            raise AdapterError("Protocol.InvalidRequest", "The request exceeds the session frame limit.")
        self._next_id = identifier
        try:
            frame = connection.exchange(message)
            reply = loads(frame.decode("utf-8"))
        except OSError as error:
            self._release()
            raise AdapterError("Bridge.Transport", str(error)) from error
        except (UnicodeError, ValueError):
            self._protocol_error("The bridge sent an invalid JSON frame.")
        if not isinstance(reply, dict) or type(reply.get("version")) is not int or reply["version"] != 2:
            self._protocol_error("The bridge sent an unsupported response version.")
        if reply.get("id") != identifier or type(reply.get("id")) is not int:
            self._protocol_error("The bridge response does not match the outstanding request.")
        if reply.get("ok") is False:
            error = reply.get("error")
            if (not isinstance(error, dict) or not isinstance(error.get("code"), str)
                    or not isinstance(error.get("message"), str) or type(error.get("fatal")) is not bool
                    or error.get("path") is not None and not isinstance(error["path"], str)):
                self._protocol_error("The bridge sent an invalid error response.")
            if error["fatal"]:
                self._release()
            raise AdapterError(error["code"], error["message"], error.get("path"))
        if reply.get("ok") is not True or reply.get("op") != operation:
            self._protocol_error("The bridge response identified a different operation.")
        if operation in {"show", "update"} and (not isinstance(reply.get("handle"), str) or not reply["handle"]):
            self._protocol_error("The bridge sent no view handle.")
        return reply

    def _protocol_error(self, message: str):
        self._release()
        raise AdapterError("Bridge.Protocol", message)

    def _release(self) -> None:
        for state in self._state_slots:
            state._sessions.discard(self)
        self._state_slots.clear()
        self._bindings.clear()
        connection, self._connection = self._connection, None
        if connection is not None:
            connection.close()
