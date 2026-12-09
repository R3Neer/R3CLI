from __future__ import annotations

from collections.abc import Callable
from contextvars import ContextVar
from threading import RLock
from typing import Generic, TypeVar

from ._transport import AdapterError


T = TypeVar("T")
_lock = RLock()
_rendering = ContextVar("r3cli_rendering_binding", default=False)


def _require_mutable() -> None:
    if _rendering.get():
        raise AdapterError("Binding.Invalid", "A binding callback cannot modify presentation or state.")


class State(Generic[T]):
    """Publish a new value to all mounted consumers on assignment."""

    def __init__(self, value: T) -> None:
        self._value = value
        self._sessions = set()

    @property
    def value(self) -> T:
        """The current value. Assign to refresh mounted consumers."""
        return self._value

    @value.setter
    def value(self, value: T) -> None:
        _require_mutable()
        with _lock:
            self._value = value
            failure = None
            for session in tuple(self._sessions):
                try:
                    session._publish_state(self)
                except Exception as error:
                    if failure is None:
                        failure = error
            if failure is not None:
                raise failure


class _BoundNode(dict):
    def __init__(self, binding: _Binding, node: dict) -> None:
        super().__init__(node)
        self.binding = binding
        self.node = node


class _Binding:
    def __init__(self, source: State, kind: str, build: Callable) -> None:
        if not isinstance(source, State) or not callable(build):
            raise TypeError("Expected a State and a callable.")
        self.source = source
        self.kind = kind
        self.build = build

    def render(self, bridge) -> _BoundNode:
        if _rendering.get():
            raise AdapterError("Binding.Invalid", "A binding callback cannot introduce another binding.")
        token = _rendering.set(True)
        try:
            return _BoundNode(self, self.build(self.source.value)._node(bridge))
        finally:
            _rendering.reset(token)
