from __future__ import annotations

from contextvars import ContextVar, Token
import os
from pathlib import Path
import subprocess
from threading import RLock
from types import TracebackType
from typing import Any, Self

from ._components import Component, _items
from ._transport import AdapterError, Bridge, dumps, loads


_active: ContextVar[Session | None] = ContextVar("r3cli_presentation_session", default=None)


def current_session() -> Session:
    session = _active.get()
    if session is None:
        raise AdapterError("Session.NotOpen", "Open a presentation Session before showing content.")
    return session


class ViewHandle:
    def __init__(self, owner: Session, identifier: str) -> None:
        self._owner = owner
        self._identifier = identifier
        self._generation = owner._generation

    def update(self, *content) -> ViewHandle:
        return self._owner.update(self, *content)

    def close(self) -> None:
        self._owner.close(self)

    def remove(self) -> None:
        self._owner.remove(self)


class Session:
    """One local presentation connection. Use a with block to release it."""

    def __init__(
        self,
        bridge: str | os.PathLike[str] | None = None,
        *,
        config: str | os.PathLike[str] | None = None,
    ) -> None:
        self._bridge = Bridge(bridge)
        self._config = config
        self._process: subprocess.Popen[bytes] | None = None
        self._lock = RLock()
        self._next_id = 0
        self._generation = 0
        self._active_token: Token | None = None

    def __enter__(self) -> Self:
        with self._lock:
            if self._process is not None or self._active_token is not None:
                raise RuntimeError("The session is already open.")
            arguments = ["--session"]
            if self._config is not None:
                arguments.extend(("--config", str(Path(self._config).expanduser().resolve())))
            try:
                self._process = subprocess.Popen(
                    self._bridge.command(*arguments),
                    stdin=subprocess.PIPE,
                    stdout=subprocess.PIPE,
                    stderr=None,
                )
            except OSError as error:
                raise AdapterError("Bridge.Transport", str(error)) from error
            try:
                self._request("open", output="stderr")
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

    def show(self, *content) -> ViewHandle:
        with self._lock:
            reply = self._request("show", inputs=self._inputs(content))
            return ViewHandle(self, reply["handle"])

    def update(self, view: ViewHandle, *content) -> ViewHandle:
        with self._lock:
            identifier = self._handle(view)
            reply = self._request("update", handle=identifier, inputs=self._inputs(content))
            if reply["handle"] != identifier:
                self._protocol_error("The bridge changed the view handle during an update.")
            return view

    def close(self, view: ViewHandle | None = None) -> None:
        with self._lock:
            if view is not None:
                self._request("close", handle=self._handle(view))
                return
            if self._process is not None:
                try:
                    self._request("close-session")
                finally:
                    self._release()

    def remove(self, view: ViewHandle) -> None:
        with self._lock:
            self._request("remove", handle=self._handle(view))

    def _inputs(self, content: tuple) -> list[dict[str, Any]]:
        self._get_process()
        return [component._input(self._bridge) for component in _items(content, Component)]

    def _handle(self, view: ViewHandle) -> str:
        if not isinstance(view, ViewHandle) or view._owner is not self or view._generation != self._generation:
            raise ValueError("The view belongs to another presentation connection.")
        return view._identifier

    def _get_process(self) -> subprocess.Popen[bytes]:
        if self._process is None:
            raise AdapterError("Session.NotOpen", "The presentation session is closed.")
        return self._process

    def _request(self, operation: str, **fields: Any) -> dict[str, Any]:
        process = self._get_process()
        if process.stdin is None or process.stdout is None:
            self._protocol_error("The presentation connection has no protocol streams.")
        self._next_id += 1
        identifier = self._next_id
        message = dumps({"version": 1, "id": identifier, "op": operation, **fields}).encode("utf-8")
        try:
            process.stdin.write(message + b"\n")
            process.stdin.flush()
            frame = process.stdout.readline()
        except OSError as error:
            self._release()
            raise AdapterError("Bridge.Transport", str(error)) from error
        if not frame:
            self._release()
            raise AdapterError("Bridge.Transport", "The bridge closed the presentation connection.")
        try:
            reply = loads(frame.decode("utf-8"))
        except (UnicodeError, ValueError):
            self._protocol_error("The bridge sent an invalid JSON frame.")
        if not isinstance(reply, dict) or type(reply.get("version")) is not int or reply["version"] != 1:
            self._protocol_error("The bridge sent an unsupported response version.")
        if reply.get("id") != identifier or type(reply.get("id")) is not int:
            self._protocol_error("The bridge response does not match the outstanding request.")
        if reply.get("ok") is False:
            error = reply.get("error")
            if (not isinstance(error, dict) or not isinstance(error.get("code"), str)
                    or not isinstance(error.get("message"), str)
                    or error.get("path") is not None and not isinstance(error["path"], str)):
                self._protocol_error("The bridge sent an invalid error response.")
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
        process, self._process = self._process, None
        if process is None:
            return

        try:
            if process.stdin:
                try:
                    process.stdin.close()
                except BrokenPipeError:
                    pass
            try:
                process.wait(timeout=3)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
        finally:
            if process.stdout:
                process.stdout.close()
