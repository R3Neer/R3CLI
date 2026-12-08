"""Common wire inputs used by the acceptance cases."""

from pathlib import Path


def _warning(message):
    return {
        "mode": "construct",
        "component": {"kind": "warning", "body": {"kind": "text", "text": message}},
    }


def _table(field="name"):
    return {
        "mode": "construct",
        "component": {
            "kind": "table",
            "columns": [{"header": "File", "field": field}, {"header": "Size", "field": "size"}],
            "rowSchema": {"fields": {"size": {"type": "bytesize"}}},
            "rows": [{"name": "demo.jar", "size": 2048}],
        },
    }


def _description(component):
    return {"mode": "description", "document": {"version": 1, "component": component}}


def _line(text):
    return {"kind": "line", "items": [{"kind": "text", "text": text}]}


def _field_with_leader(label, text, width):
    return {
        "kind": "field",
        "label": label,
        "text": text,
        "separator": {"kind": "tab-leader", "width": width, "symbol": "."},
    }


def _colored_text(text, mode, **selection):
    return {"kind": "colored-text", "text": text, "colour": {"mode": mode, **selection}}


def _section(title, *children, count=None):
    section = {"kind": "section", "title": title, "children": list(children)}
    if count is not None:
        section["count"] = count
    return section


def _configuration_file(directory, content, name="presentation settings.toml"):
    path = Path(directory) / name
    path.write_text(content, encoding="utf-8")
    return path


def _loading_spinner(frames, kind, **settings):
    return {"kind": "spinner", "frames": frames, "source": {"kind": kind, **settings}}


def _spinner_line(label, spinner):
    return {
        "kind": "line",
        "items": [
            {"kind": "text", "text": label + ": "},
            spinner,
            {"kind": "text", "text": " end"},
        ],
    }
