from __future__ import annotations

from collections.abc import Iterable
from dataclasses import dataclass
from enum import StrEnum

from ._components import Component, Diagnostic, InlineContent, Symbol, View, _nodes, _require_string, _single_line
from ._data import _integer
from ._transport import Bridge


class FrameSource:
    def _node(self) -> dict:
        raise NotImplementedError


@dataclass(frozen=True)
class TimedFrames(FrameSource):
    interval_ms: int = 100

    def __post_init__(self) -> None:
        if type(self.interval_ms) is not int or not 1 <= self.interval_ms <= 2**31 - 1:
            raise ValueError("Frame interval must be a positive 32-bit integer.")

    def _node(self) -> dict:
        return {"kind": "timed", "intervalMs": self.interval_ms}


@dataclass(frozen=True)
class SelectedFrame(FrameSource):
    index: int

    def __post_init__(self) -> None:
        if type(self.index) is not int or not 0 <= self.index <= 2**31 - 1:
            raise ValueError("Frame index must be a nonnegative 32-bit integer.")

    def _node(self) -> dict:
        return {"kind": "selected", "index": self.index}


class Spinner(InlineContent):
    def __init__(self, frames: Iterable[Symbol] | FrameSource | None = None, source: FrameSource | None = None) -> None:
        if isinstance(frames, FrameSource):
            if source is not None:
                raise TypeError("Spinner source was supplied twice.")
            source, frames = frames, None
        self.frames = None if frames is None else tuple(frames)
        self.source = TimedFrames() if source is None else source
        if not isinstance(self.source, (TimedFrames, SelectedFrame)):
            raise TypeError("Expected TimedFrames or SelectedFrame.")
        if self.frames is not None and (not self.frames or not all(isinstance(frame, Symbol) for frame in self.frames)):
            raise ValueError("A custom spinner needs a nonempty collection of Symbol frames.")
        if isinstance(self.source, SelectedFrame) and self.source.index >= (10 if self.frames is None else len(self.frames)):
            raise ValueError("The selected index must refer to an existing spinner frame.")

    def _node(self, bridge: Bridge) -> dict:
        node = {"kind": "spinner", "source": self.source._node()}
        if self.frames is not None:
            node["frames"] = [frame.value for frame in self.frames]
        return node


class TaskState(StrEnum):
    PENDING = "pending"
    RUNNING = "running"
    SUCCEEDED = "succeeded"
    FAILED = "failed"
    CANCELLED = "cancelled"


@dataclass(frozen=True)
class TaskProgress:
    completed: int
    total: int | None = None
    unit: str | None = None

    def __post_init__(self) -> None:
        _integer(self.completed, minimum=0)
        if self.total is not None and self.completed > _integer(self.total, minimum=0):
            raise ValueError("Completed count cannot exceed total.")
        if self.unit is not None and not _require_string(self.unit, "unit").strip():
            raise ValueError("A supplied unit must not be blank.")

    def _node(self) -> dict:
        node = {"completed": self.completed, "total": self.total}
        if self.unit is not None:
            node["unit"] = self.unit
        return node


class TaskDisplay(Component):
    _kind: str

    def __init__(self, title: str, detail: str | None = None, state: TaskState | str = TaskState.RUNNING,
                 spinner: Spinner | None = None, diagnostic: Diagnostic | None = None) -> None:
        self.title = _single_line(title, "title")
        self.detail = detail
        self.state = TaskState(state)
        self.spinner = spinner
        self.diagnostic = diagnostic

    def _node(self, bridge: Bridge) -> dict:
        node = {"kind": self._kind, "title": self.title, "state": self.state}
        if self.detail is not None:
            node["detail"] = self.detail
        if self.spinner is not None:
            node["spinner"] = self.spinner._node(bridge)
        if self.diagnostic is not None:
            node["diagnostic"] = self.diagnostic._node(bridge)
        return node


class ActivityDisplay(TaskDisplay):
    _kind = "activity-display"


class ProgressDisplay(TaskDisplay):
    _kind = "progress-display"

    def __init__(self, title: str, progress: TaskProgress, detail: str | None = None,
                 state: TaskState | str = TaskState.RUNNING, spinner: Spinner | None = None,
                 diagnostic: Diagnostic | None = None) -> None:
        super().__init__(title, detail, state, spinner, diagnostic)
        if not isinstance(progress, TaskProgress) or progress.total is None:
            raise ValueError("A progress display needs a known total.")
        self.progress = progress

    def _node(self, bridge: Bridge) -> dict:
        return {**super()._node(bridge), "progress": self.progress._node()}


class ProgressBar(Component):
    def __init__(self, completed: int, total: int) -> None:
        _integer(total, minimum=0)
        self.progress = TaskProgress(completed, total)

    def _node(self, bridge: Bridge) -> dict:
        return {"kind": "progress-bar", **self.progress._node()}


class StagesDisplay(Component):
    def __init__(self, title: str, *stages: TaskDisplay | Iterable[TaskDisplay]) -> None:
        if len(stages) == 1 and not isinstance(stages[0], TaskDisplay) and isinstance(stages[0], Iterable):
            stages = tuple(stages[0])
        if not all(isinstance(stage, (ActivityDisplay, ProgressDisplay)) for stage in stages):
            raise TypeError("Expected activity or progress displays as stages.")
        self.title = _single_line(title, "title")
        from ._session import TaskHandle

        self.stages = tuple(View(stage) for stage in stages)
        for stage in self.stages:
            stage._handle = TaskHandle()

    def stage_at(self, index: int):
        """Return the reserved handle for an ordered stage."""
        if not 0 <= index < len(self.stages):
            raise IndexError("Stage index is out of range.")
        return self.stages[index].handle

    def _node(self, bridge: Bridge) -> dict:
        return {"kind": "stages-display", "title": self.title, "stages": _nodes(self.stages, bridge)}
