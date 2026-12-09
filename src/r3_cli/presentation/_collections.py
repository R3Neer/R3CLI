from __future__ import annotations

from collections.abc import Callable, Iterable, Mapping
from dataclasses import dataclass
from datetime import date, time, timedelta
from decimal import Decimal
from types import MappingProxyType
from typing import Any

from ._components import Alignment, Component, InlineContent, Line, _TableNode, _component, _single_line, _text
from ._data import (
    ByteSize, CalendarDate, Duration, Percentage, TimeOfDay, Timestamp, TransferRate,
    encode_result, portable,
)
from ._transport import AdapterError, Bridge


@dataclass(frozen=True)
class Column:
    header: str
    selector: int | str | Callable
    presentation: Callable[[object], InlineContent | str] | None = None
    alignment: Alignment = Alignment.AUTO

    def __init__(
        self,
        header: str,
        selector: int | str | Callable | None = None,
        *,
        index: int | None = None,
        field: str | None = None,
        presentation: Callable[[object], InlineContent | str] | None = None,
        alignment: Alignment | str = Alignment.AUTO,
    ) -> None:
        selectors = [value for value in (selector, index, field) if value is not None]
        if len(selectors) != 1:
            raise ValueError("A column needs one index, field or selector function.")
        selected = selectors[0]
        if type(selected) is int:
            if not 0 <= selected <= 2**31 - 1:
                raise ValueError("A column index must be a nonnegative 32-bit integer.")
        elif not (isinstance(selected, str) and selected or callable(selected)):
            raise ValueError("Invalid column selector.")
        if index is not None and type(index) is not int or field is not None and not isinstance(field, str):
            raise TypeError("Expected an integer index or a string field.")
        alignment = Alignment(alignment)
        if alignment == Alignment.JUSTIFY:
            raise ValueError("A column cannot use justified alignment.")
        if presentation is not None and not callable(presentation):
            raise TypeError("The column's presentation must be callable.")
        if not _single_line(header, "header").strip():
            raise ValueError("A column needs a header.")
        object.__setattr__(self, "header", header)
        object.__setattr__(self, "selector", selected)
        object.__setattr__(self, "presentation", presentation)
        object.__setattr__(self, "alignment", alignment)

    def _value(self, row: object) -> object:
        if callable(self.selector):
            return self.selector(row)
        if isinstance(self.selector, str):
            return row[self.selector]
        if isinstance(row, Mapping):
            return tuple(row.values())[self.selector]
        return row[self.selector]

    def _input(self, selector: int | str | None = None) -> dict[str, Any]:
        selector = self.selector if selector is None else selector
        return {"header": self.header, "alignment": self.alignment,
                "field" if isinstance(selector, str) else "index": selector}


class Row:
    def __init__(self, *values: object) -> None:
        self.values = values
        self.fields: Mapping[str, object] | None = None

    @classmethod
    def from_fields(cls, fields: Mapping[str, object]) -> Row:
        if not isinstance(fields, Mapping) or not all(isinstance(name, str) for name in fields):
            raise TypeError("A named row requires string keys.")
        row = cls(*fields.values())
        row.fields = MappingProxyType(dict(fields))
        return row

    def __getitem__(self, selector: int | str) -> object:
        return self.fields[selector] if isinstance(selector, str) else self.values[selector]


class Table(Component):
    def __init__(self, columns: Iterable[Column | str], rows: Iterable[object]) -> None:
        self.columns = tuple(
            Column(header, index=index) if isinstance(header, str) else header
            for index, header in enumerate(columns)
        )
        if not all(isinstance(column, Column) for column in self.columns):
            raise TypeError("Columns must be Column instances or header strings.")
        self.rows = tuple(_capture_row(row) for row in rows)
        if not self.rows:
            raise ValueError("A table needs at least one row.")
        self._selected = tuple(
            tuple(_select(column, row, r, c) for c, column in enumerate(self.columns))
            for r, row in enumerate(self.rows)
        )
        self._presented = tuple(
            tuple(_present_cell(column, value, row_index, column_index)
                  for column_index, (column, value) in enumerate(zip(self.columns, selected)))
            for row_index, selected in enumerate(self._selected)
        )
        self._custom = any(cell is not None for row in self._presented for cell in row)
        self._categories = tuple(
            _column_category(row[index] for row in self._selected)
            for index in range(len(self.columns))
        ) if any(column.alignment == Alignment.AUTO for column in self.columns) else ()
        self._uses_projection = False
        self._wire = self._capture_wire()
        self._normalized: dict[str, Any] | None = None

    @classmethod
    def from_data(cls, columns: Iterable[Column | str], rows: Iterable[object]) -> Table:
        return cls(columns, rows)

    def _capture_wire(self) -> dict[str, Any]:
        try:
            if any(callable(column.selector) for column in self.columns):
                raise TypeError("A Python selector needs captured positional input.")
            rows = [
                {name: portable(value) for name, value in row.items()} if isinstance(row, Mapping)
                else [portable(value) for value in row]
                for row in self.rows
            ]
        except TypeError:
            self._uses_projection = True
            rows = [
                [_portable_cell(value, shown) for value, shown in zip(row, presented)]
                for row, presented in zip(self._selected, self._presented)
            ]
            columns = [column._input(index) for index, column in enumerate(self.columns)]
        else:
            columns = [column._input() for column in self.columns]
        return {"mode": "construct", "component": {"kind": "table", "columns": columns, "rows": rows}}

    def _input(self, bridge: Bridge) -> dict[str, Any]:
        return super()._input(bridge) if self._custom or self._uses_projection else self._wire

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        if self._normalized is None:
            self._normalized = bridge.normalize("--normalize-component", self._wire).get("component")
        node = self._normalized
        if not isinstance(node, dict) or node.get("kind") != "table":
            raise AdapterError("Bridge.Protocol", "Expected a normalized table.")
        if not self._custom:
            return _TableNode(node, self._categories)
        rows = [
            [cell if shown is None else shown._node(bridge) for cell, shown in zip(row, presented)]
            for row, presented in zip(node["rows"], self._presented)
        ]
        return _TableNode({**node, "rows": rows}, self._categories)


def encode_table(table: Table, **options) -> str:
    """Encode captured table rows, retaining hidden fields and positional values."""
    if not isinstance(table, Table):
        raise TypeError("Expected a Table.")
    return encode_result([
        row if isinstance(row, (Mapping, tuple)) else selected
        for row, selected in zip(table.rows, table._selected)
    ], **options)


def _capture_row(row: object) -> object:
    if isinstance(row, Row):
        return row.values if row.fields is None else MappingProxyType(dict(row.fields))
    if isinstance(row, Mapping):
        if not all(isinstance(name, str) for name in row):
            raise TypeError("A named row requires string keys.")
        return MappingProxyType(dict(row))
    if isinstance(row, (list, tuple)):
        return tuple(row)
    return row


def _select(column: Column, row: object, row_index: int, column_index: int) -> object:
    try:
        return column._value(row)
    except Exception as error:
        raise ValueError(f"Cannot select row {row_index + 1}, column {column_index + 1} ({column.header!r}).") from error


def _present_cell(column: Column, value: object, row_index: int, column_index: int):
    if column.presentation is None:
        return value if isinstance(value, InlineContent) else None
    try:
        return _component(column.presentation(value), InlineContent)
    except Exception as error:
        raise ValueError(
            f"Cannot present row {row_index + 1}, column {column_index + 1} ({column.header!r})."
        ) from error


def _column_category(values: Iterable[object]) -> str:
    categories = {_value_category(value) for value in values if value is not None}
    return next(iter(categories), "other") if len(categories) <= 1 else "mixed"


def _value_category(value: object) -> str:
    if isinstance(value, bool):
        return "boolean"
    if isinstance(value, (int, float, Decimal, ByteSize, Percentage, TransferRate)):
        return "number"
    if isinstance(value, str):
        return "text"
    if isinstance(value, (date, time, Timestamp, CalendarDate, TimeOfDay)):
        return "date-time"
    if isinstance(value, (timedelta, Duration)):
        return "duration"
    return "other"


def _portable_cell(value: object, presented: Component | None):
    try:
        return portable(value)
    except TypeError:
        return None if presented is not None else _text(value)


class TreeNode:
    def __init__(
        self,
        data: Mapping[str, object],
        children: Iterable[TreeNode],
        presentation: Line | str,
        *,
        max_children: int | None = None,
        source: object = None,
    ) -> None:
        if not isinstance(data, Mapping) or not all(isinstance(key, str) for key in data):
            raise TypeError("Tree node data requires a mapping with string keys.")
        self.data = MappingProxyType(dict(data))
        self.children = tuple(children)
        if not all(isinstance(child, TreeNode) for child in self.children):
            raise TypeError("Tree children must be nodes.")
        if max_children is not None and (type(max_children) is not int or max_children < len(self.children)):
            raise ValueError("A tree node exceeds its child limit.")
        self.max_children = max_children
        self.source = source
        self.presentation = Line(presentation) if isinstance(presentation, str) else presentation
        if not isinstance(self.presentation, Line):
            raise TypeError("A tree node presentation must be a Line or string.")


class Tree(Component):
    def __init__(self, root: TreeNode) -> None:
        if not isinstance(root, TreeNode):
            raise TypeError("A tree requires one root TreeNode.")
        self.root = root
        seen: set[int] = set()
        self._snapshot = self._capture(root, seen)

    @classmethod
    def from_data(cls, root, *, data, children, presentation) -> Tree:
        seen: set[int] = set()
        scalar_ancestors: set[tuple[type, object]] = set()

        def adapt(source) -> TreeNode:
            scalar = (type(source), source) if isinstance(source, (str, bytes, int, float, type(None))) else None
            if scalar is not None:
                if scalar in scalar_ancestors:
                    raise ValueError("A tree cannot contain a recurring scalar ancestor.")
                scalar_ancestors.add(scalar)
            elif id(source) in seen:
                raise ValueError("A source node cannot occupy two positions or form a cycle.")
            else:
                seen.add(id(source))
                references.append(source)
            try:
                return TreeNode(data(source), [adapt(child) for child in children(source)], presentation(source), source=source)
            finally:
                if scalar is not None:
                    scalar_ancestors.remove(scalar)

        # Keep seen source objects alive so generated children cannot reuse their identity.
        references = []
        return cls(adapt(root))

    @staticmethod
    def _capture(node: TreeNode, seen: set[int]) -> tuple:
        if id(node) in seen:
            raise ValueError("A tree node cannot occupy two positions or form a cycle.")
        seen.add(id(node))
        data = MappingProxyType(dict(node.data))
        return node.presentation, data, tuple(Tree._capture(child, seen) for child in node.children)

    def _node(self, bridge: Bridge) -> dict[str, Any]:
        def describe(snapshot: tuple) -> dict[str, Any]:
            line, _, children = snapshot
            return {"line": line._node(bridge), "children": [describe(child) for child in children]}

        return {"kind": "tree", "root": describe(self._snapshot)}


def encode_tree(tree: Tree, **options) -> str:
    """Encode the captured node fields and ordered children of a Tree."""
    if not isinstance(tree, Tree):
        raise TypeError("Expected a Tree.")

    def data_for(snapshot):
        _, data, children = snapshot
        return {"data": data, "children": [data_for(child) for child in children]}

    return encode_result(data_for(tree._snapshot), **options)
