from __future__ import annotations

from copy import copy
from typing import Callable

from ._components import Component, InlineContent, Section, _component, _items, _nodes, _require_string
from ._transport import Bridge


class _Name(InlineContent):
    _kind: str

    def __init__(self, name: str) -> None:
        if not _require_string(name, "name") or any(char.isspace() or char in "<>[]|" for char in name):
            raise ValueError("Supply a name without whitespace or generated delimiters.")
        if self._kind == "option-name" and name.startswith("-"):
            raise ValueError("Option names omit their leading dashes.")
        self.name = name

    def _node(self, bridge: Bridge) -> dict:
        return {"kind": self._kind, "name": self.name}


class OptionName(_Name):
    _kind = "option-name"


class ArgumentName(_Name):
    _kind = "argument-name"


class _InlineItems(InlineContent):
    _kind: str
    _minimum: int

    def __init__(self, *items) -> None:
        self.items = _items(items, InlineContent)
        if len(self.items) < self._minimum:
            raise ValueError(f"Expected at least {self._minimum} inline items.")

    def _node(self, bridge: Bridge) -> dict:
        return {"kind": self._kind, "items": _nodes(self.items, bridge)}


class SyntaxSequence(_InlineItems):
    _kind, _minimum = "syntax-sequence", 1


class Alternatives(_InlineItems):
    _kind, _minimum = "alternatives", 2


class _InlineItem(InlineContent):
    _kind: str

    def __init__(self, item: InlineContent | str) -> None:
        self.item = _component(item, InlineContent)

    def _node(self, bridge: Bridge) -> dict:
        return {"kind": self._kind, "item": self.item._node(bridge)}


class Optional(_InlineItem):
    _kind = "optional"


class Repeated(_InlineItem):
    _kind = "repeated"


class HelpSection(Section):
    def __init__(self, id: str, title: str, *children, count: int | None = None) -> None:
        self.id = _section_id(id)
        super().__init__(title, *children, count=count)

    def _node(self, bridge: Bridge) -> dict:
        return {**super()._node(bridge), "kind": "help-section", "id": self.id}


class _StandardSection(HelpSection):
    _id: str
    _title: str

    def __init__(self, *children, count: int | None = None) -> None:
        super().__init__(self._id, self._title, *children, count=count)


class UsageSection(_StandardSection):
    _id, _title = "usage", "Usage"


class SubcommandsSection(_StandardSection):
    _id, _title = "subcommands", "Subcommands"


class ParametersSection(_StandardSection):
    _id, _title = "parameters", "Parameters"


class OptionsSection(_StandardSection):
    _id, _title = "options", "Options"


class ExamplesSection(_StandardSection):
    _id, _title = "examples", "Examples"


class InputOutputSection(_StandardSection):
    _id, _title = "io", "Input/output"


class NotesSection(_StandardSection):
    _id, _title = "notes", "Notes"


_STANDARD = {
    cls._id: cls for cls in (UsageSection, SubcommandsSection, ParametersSection, OptionsSection,
                            ExamplesSection, InputOutputSection, NotesSection)
}


class Help(Component):
    def __init__(self, description: str, *sections) -> None:
        self.description = _require_string(description, "description")
        self.sections = _items(sections, HelpSection)
        names = {section.id for section in self.sections}
        if len(names) != len(self.sections):
            raise ValueError("Duplicate help section ID.")
        self._all_sections = self.sections
        self._show_description = True

    def select_sections(self, *ids: str) -> Help:
        selected = {_section_id(id) for id in ids}
        names = {section.id for section in self._all_sections}
        if unknown := selected - names:
            raise ValueError(f"Unknown help sections {', '.join(sorted(unknown))}; available: {', '.join(sorted(names))}.")
        page = copy(self)
        page._show_description = not selected
        page.sections = tuple(section for section in page._all_sections if not selected or section.id in selected)
        return page

    def configure(self, configure: Callable[[HelpBuilder], None]) -> Help:
        builder = HelpBuilder(self._all_sections)
        configure(builder)
        page = Help(self.description, builder._freeze())
        return page if self._show_description else page.select_sections(*(section.id for section in self.sections))

    def _node(self, bridge: Bridge) -> dict:
        node = {"kind": "help", "sections": _nodes(self.sections, bridge)}
        if self._show_description and self.description:
            node["description"] = self.description
        return node


class HelpBuilder:
    def __init__(self, sections) -> None:
        self._sections = list(sections)
        self._tails: dict[str, str] = {}
        self._frozen = False

    def add_content(self, section_id: str, *content) -> None:
        self._check()
        section_id = _section_id(section_id)
        index = self._find(section_id)
        if index is None and section_id not in _STANDARD:
            raise ValueError(f"Unknown help section {section_id!r}.")
        content = _items(content, Component)
        if not content:
            return
        if index is not None:
            section = copy(self._sections[index])
            section.children = (*section.children, *content)
            self._sections[index] = section
            return
        order = tuple(_STANDARD)
        rank = order.index(section_id)
        index = next(
            (index for index, section in enumerate(self._sections)
             if section.id in _STANDARD and order.index(section.id) > rank),
            len(self._sections),
        )
        self._sections.insert(index, _STANDARD[section_id](content))

    def add_section(self, section: HelpSection, *, after: str | None = None) -> None:
        self._check()
        if not isinstance(section, HelpSection):
            raise TypeError("Expected a help section.")
        if self._find(section.id) is not None:
            raise ValueError(f"Duplicate help section {section.id!r}.")
        if after is None:
            self._sections.append(section)
            return
        anchor = _section_id(after)
        if self._find(anchor) is None:
            raise ValueError(f"Unknown help section {anchor!r}.")
        while anchor in self._tails:
            anchor = self._tails[anchor]
        self._sections.insert(self._find(anchor) + 1, section)
        self._tails[after] = section.id

    def _find(self, identifier: str) -> int | None:
        return next((index for index, section in enumerate(self._sections) if section.id == identifier), None)

    def _check(self) -> None:
        if self._frozen:
            raise RuntimeError("The help page has already been frozen.")

    def _freeze(self) -> tuple[HelpSection, ...]:
        self._check()
        self._frozen = True
        return tuple(self._sections)


def _section_id(identifier: str) -> str:
    if not _require_string(identifier, "id").strip() or any(ord(char) < 32 or ord(char) in range(127, 160) for char in identifier):
        raise ValueError("A help section ID requires nonblank single-line text.")
    return identifier
