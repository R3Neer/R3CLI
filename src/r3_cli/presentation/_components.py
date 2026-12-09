from __future__ import annotations

from collections.abc import Iterable, Mapping
from contextvars import ContextVar
from dataclasses import dataclass
from enum import StrEnum
import os
from typing import Any
from uuid import uuid4

from ._bindings import State, _Binding, _BoundNode, _rendering
from ._data import _semantic_text, semantic
from ._transport import Bridge, dumps


_placing = ContextVar("r3cli_placing_view", default=False)


class Alignment(StrEnum):
    AUTO = "auto"
    LEFT = "left"
    CENTER = "center"
    RIGHT = "right"
    JUSTIFY = "justify"


class Component:
    def _node(self, bridge: Bridge) -> dict[str, Any]:
        raise NotImplementedError

    def _document(self, bridge: Bridge) -> dict[str, Any]:
        return {"version": 1, "component": self._node(bridge)}

    def _input(self, bridge: Bridge) -> dict[str, Any]:
        document = self._document(bridge)
        hints = list(_table_hints(document["component"]))
        result = {"mode": "description", "document": document}
        if hints:
            result["tableColumnCategories"] = hints
        return result

    def to_json(self, *, bridge: str | os.PathLike[str] | None = None) -> str:
        return dumps(self._document(Bridge(bridge)))

    def show(self, session=None):
        from ._session import current_session

        return (current_session() if session is None else session).show(self)


class _TableNode(dict):
    def __init__(self, node: dict, categories: tuple[str, ...]) -> None:
        super().__init__(node)
        self.categories = categories


def _table_hints(node, path=()):
    if isinstance(node, _BoundNode):
        node = node.node
    if isinstance(node, _TableNode) and node.categories:
        yield {"path": list(path), "columns": node.categories}
    if isinstance(node, dict):
        for name, child in node.items():
            yield from _table_hints(child, (*path, name))
    elif isinstance(node, list):
        for index, child in enumerate(node):
            yield from _table_hints(child, (*path, index))


class InlineContent(Component):
    pass


class MessageBody(InlineContent):
    pass


def _text(value: object) -> str:
    return "null" if value is None else str(value)


class _Text(MessageBody):
    _kind = "text"

    def __init__(self, value: object) -> None:
        self.original_value = value
        self.value = _text(value)
        self._alignment = None

    @classmethod
    def bind(cls, source: State, format=None) -> MessageBody:
        """Show the current state as text, optionally formatting its value."""
        return _BoundBody(_Binding(source, cls._kind, lambda value: cls(format(value) if format is not None else value)))

    def with_alignment(self, alignment: Alignment | str):
        from copy import copy

        result = copy(self)
        result._alignment = _text_alignment(alignment)
        return result

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        result = {"kind": self._kind, "text": self.value}
        if self._alignment is not None:
            result["alignment"] = self._alignment
        return result


class Text(_Text):
    pass


class Subtext(_Text):
    _kind = "subtext"


class ColoredText(_Text):
    _kind = "colored-text"

    def __init__(self, value: object, colour: str | None = None) -> None:
        super().__init__(value)
        self.colour = colour
        self.token = None

    @classmethod
    def bind(cls, source: State, colour: str | None = None, format=None) -> MessageBody:
        """Show the current state using a fixed colour or the surrounding colour."""
        return _BoundBody(_Binding(source, cls._kind,
            lambda value: cls(format(value) if format is not None else value, colour)))

    @classmethod
    def bind_from_token(cls, source: State, token: str, format=None) -> MessageBody:
        """Show the current state using the named colour token."""
        return _BoundBody(_Binding(source, cls._kind,
            lambda value: cls.from_token(format(value) if format is not None else value, token)))

    @classmethod
    def from_token(cls, value: object, token: str) -> ColoredText:
        if not isinstance(token, str) or not token:
            raise ValueError("A colour token requires a nonempty name.")
        result = cls(value)
        result.token = token
        return result

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        result = super()._node(bridge)
        if self.token is not None:
            result["colour"] = {"mode": "token", "name": self.token}
        elif self.colour is not None:
            result["colour"] = {"mode": "literal", "value": self.colour}
        else:
            result["colour"] = {"mode": "inherit"}
        return result


class _BoundBody(MessageBody):
    def __init__(self, binding: _Binding) -> None:
        self.binding = binding

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return self.binding.render(bridge)


class _BoundContent(Component):
    def __init__(self, binding: _Binding) -> None:
        self.binding = binding

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return self.binding.render(bridge)


class Command(InlineContent):
    def __init__(self, value: str) -> None:
        self.value = _single_line(value, "value")

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return {"kind": "command", "text": self.value}


class Title(Component):
    def __init__(self, value: str) -> None:
        self.value = _single_line(value, "value")

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return {"kind": "title", "text": self.value}


class _Message(Component):
    _kind: str

    def __init__(self, body: MessageBody | str) -> None:
        self.body = _component(body, MessageBody)

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return {"kind": self._kind, "body": self.body._node(bridge)}


class Info(_Message):
    _kind = "info"


class Activity(_Message):
    _kind = "activity"


class Warning(_Message):
    _kind = "warning"

    def _input(self, bridge: Bridge) -> dict[str, Any]:
        if type(self.body) in (Text, Subtext):
            return {"mode": "construct", "component": self._node(bridge)}
        return super()._input(bridge)


class Success(_Message):
    _kind = "success"


class Failure(_Message):
    _kind = "failure"


class ColoredInfo(Info):
    def __init__(self, body: str) -> None:
        super().__init__(ColoredText(_require_string(body, "body")))


class ColoredActivity(Activity):
    def __init__(self, body: str) -> None:
        super().__init__(ColoredText(_require_string(body, "body")))


class ColoredWarning(Warning):
    def __init__(self, body: str) -> None:
        super().__init__(ColoredText(_require_string(body, "body")))


class ColoredSuccess(Success):
    def __init__(self, body: str) -> None:
        super().__init__(ColoredText(_require_string(body, "body")))


class ColoredFailure(Failure):
    def __init__(self, body: str) -> None:
        super().__init__(ColoredText(_require_string(body, "body")))


class Inline(InlineContent):
    """Reuse an ordered group of pieces in the surrounding inline flow."""

    def __init__(self, *items: InlineContent | str | Iterable[InlineContent | str]) -> None:
        self.items = _items(items, InlineContent)

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return {"kind": "inline", "items": _nodes(self.items, bridge)}


class Line(Component):
    def __init__(self, *items: InlineContent | str | Iterable[InlineContent | str]) -> None:
        self.items = _items(items, InlineContent)
        self._alignment = None

    def with_alignment(self, alignment: Alignment | str) -> Line:
        result = Line(self.items)
        result._alignment = _text_alignment(alignment)
        return result

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        result = {"kind": "line", "items": _nodes(self.items, bridge)}
        if self._alignment is not None:
            result["alignment"] = self._alignment
        return result


class BlankLine(Component):
    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return {"kind": "blank-line"}


@dataclass(frozen=True)
class Symbol:
    value: str

    def __post_init__(self) -> None:
        if not self.value or not isinstance(self.value, str):
            raise ValueError("A symbol requires a nonempty string pattern.")


class TabLeader(InlineContent):
    def __init__(self, width: int = 0, symbol: Symbol | None = None) -> None:
        if type(width) is not int or not 0 <= width <= 2**31 - 1:
            raise ValueError("TabLeader width must be a nonnegative 32-bit integer.")
        self.width = width
        self.symbol = symbol

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return _symbol({"kind": "tab-leader", "width": self.width}, self.symbol)


class Separator(Component):
    def __init__(self, symbol: Symbol | None = None) -> None:
        self.symbol = symbol

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return _symbol({"kind": "separator"}, self.symbol)


class Field(Component):
    def __init__(self, label: str, value: object, separator: TabLeader | None = None) -> None:
        self.label = _single_line(label, "label")
        self.original_value = value
        self.separator = separator
        self._capture = None if semantic(value) is not None else _single_line(_text(value), "value")

    @classmethod
    def bind(cls, label: str, source: State, separator: TabLeader | None = None) -> Component:
        """Show the current state as a field value."""
        return _BoundContent(_Binding(source, "field", lambda value: cls(label, value, separator)))

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        if self._capture is None:
            self._capture = _semantic_text(self.original_value, bridge)
        node = {"kind": "field", "label": self.label, "text": self._capture}
        if self.separator is not None:
            node["separator"] = self.separator._node(bridge)
        return node


class Section(Component):
    def __init__(self, title: str, *children, count: int | None = None) -> None:
        if children and type(children[0]) is int and count is None:
            count, children = children[0], children[1:]
        self.title = _single_line(title, "title")
        self.children = _items(children, Component)
        self.count = count

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        result = {"kind": "section", "title": self.title, "children": _nodes(self.children, bridge)}
        if self.count is not None:
            result["count"] = self.count
        return result


class Banner(Component):
    def __init__(self, title: str, symbol: Symbol | None = None) -> None:
        self.title = _single_line(title, "title")
        self.symbol = symbol

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return _symbol({"kind": "banner", "title": self.title}, self.symbol)


class LiteralBlock(Component):
    def __init__(self, content: str) -> None:
        self.content = _require_unicode(content, "content")

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        return {"kind": "literal-block", "content": self.content}


class DiagnosticLevel(StrEnum):
    INFO = "info"
    SUCCESS = "success"
    WARNING = "warning"
    ERROR = "error"


class Diagnostic(Component):
    def __init__(self, level: DiagnosticLevel | str, code: str, message: str,
                 details: str | None = None, recovery: InlineContent | str | None = None) -> None:
        self.level = DiagnosticLevel(level)
        self.code = _single_line(code, "code")
        if not self.code or any(char.isspace() or char in "[]" for char in self.code):
            raise ValueError("The diagnostic code cannot be empty or contain whitespace or brackets.")
        self.message = _single_line(message, "message")
        if not self.message or self.message != self.message.strip():
            raise ValueError("The diagnostic message must be nonempty and have no surrounding whitespace.")
        if details is not None:
            _require_unicode(details, "details")
            if not details.strip():
                raise ValueError("The diagnostic details cannot be blank.")
        self.details = details
        self.recovery = None if recovery is None else _component(recovery, InlineContent)

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        node = {"kind": "diagnostic", "level": self.level, "code": self.code, "message": self.message}
        if self.details is not None:
            node["details"] = self.details
        if self.recovery is not None:
            node["recovery"] = self.recovery._node(bridge)
        return node


class _ViewNode(dict):
    def __init__(self, view, children) -> None:
        super().__init__(kind="view", children=children)
        self.view = view


class View(Component):
    def __init__(self, *content) -> None:
        from ._session import ViewHandle

        self.initial_content = _items(content, Component)
        self._mount_key = uuid4().hex
        self._handle = ViewHandle()

    @classmethod
    def bind(cls, source: State, build) -> View:
        """Mount a view whose content is rebuilt from the current state."""
        if not callable(build):
            raise TypeError("Expected a callable.")
        def snapshot(value):
            result = _component(build(value))
            return result if isinstance(result, View) else cls(result)

        return cls(_BoundContent(_Binding(source, "view-content", snapshot)))

    @property
    def handle(self):
        """Return the reserved handle, which becomes usable when the view is mounted."""
        return self._handle

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        if _rendering.get():
            return {"kind": "view", "children": _nodes(self.initial_content, bridge)}
        from ._session import TaskHandle

        retained = _placing.get() and self.handle._owner is not None
        children = [] if retained and not isinstance(self.handle, TaskHandle) else _nodes(self.initial_content, bridge)
        return _ViewNode(self, children)


def _component(value, allowed: type[Component] = Component):
    if isinstance(value, str):
        value = Text(value)
    if not isinstance(value, allowed):
        raise TypeError(f"Expected {allowed.__name__} or a string.")
    return value


def _items(values: tuple, allowed: type[Component]) -> tuple:
    if len(values) == 1 and isinstance(values[0], Iterable) and not isinstance(values[0], (Component, str, bytes, Mapping)):
        values = values[0]
    return tuple(_component(value, allowed) for value in values)


def _nodes(values: Iterable[Component], bridge: Bridge) -> list[dict[str, Any]]:
    return [value._node(bridge) for value in values]


def _require_string(value, name: str) -> str:
    if not isinstance(value, str):
        raise TypeError(f"{name} must be a string.")
    return value


def _require_unicode(value, name: str) -> str:
    value = _require_string(value, name)
    if any(0xD800 <= ord(char) <= 0xDFFF for char in value):
        raise ValueError(f"{name} must contain valid Unicode.")
    return value


def _single_line(value, name: str) -> str:
    value = _require_unicode(value, name)
    if any(
        ord(char) < 32 or 127 <= ord(char) <= 159 or char in "\u061c\u200e\u200f\u2028\u2029"
        or "\u202a" <= char <= "\u202e" or "\u2066" <= char <= "\u2069"
        for char in value
    ):
        raise ValueError(f"{name} must be a single line without control characters.")
    return value


def _text_alignment(value: Alignment | str) -> Alignment:
    alignment = Alignment(value)
    if alignment == Alignment.AUTO:
        raise ValueError("A local text alignment cannot be Auto.")
    return alignment


def _symbol(node: dict[str, Any], symbol: Symbol | None) -> dict[str, Any]:
    if symbol is not None:
        node["symbol"] = symbol.value
    return node
