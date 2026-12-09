"""C#-backed presentation API. The existing r3_cli CLI helpers remain separate."""

from ._collections import Column, Row, Table, Tree, TreeNode, encode_table, encode_tree
from ._components import (
    Activity, Alignment, Banner, BlankLine, ColoredActivity, ColoredFailure, ColoredInfo,
    ColoredSuccess, ColoredText, ColoredWarning, Command, Component, Diagnostic, DiagnosticLevel,
    Failure, Field, Info, Inline, InlineContent, Line, LiteralBlock, MessageBody, Section, Separator,
    Subtext, Success, Symbol, TabLeader, Text, Title, View, Warning,
)
from ._data import (
    BinaryData, ByteSize, CalendarDate, Duration, Percentage, SemanticVersion, TimeOfDay, Timestamp,
    TransferRate, decode_result, encode_result,
)
from ._help import (
    Alternatives, ArgumentName, ExamplesSection, Help, HelpBuilder, HelpSection, InputOutputSection,
    NotesSection, OptionName, Optional, OptionsSection, ParametersSection, Repeated,
    SubcommandsSection, SyntaxSequence, UsageSection,
)
from ._progress import (
    ActivityDisplay, FrameSource, ProgressBar, ProgressDisplay, SelectedFrame, Spinner, StagesDisplay,
    TaskDisplay, TaskProgress, TaskState, TimedFrames,
)
from ._bindings import State
from ._session import OutputConfiguration, PresentationHandle, Session, TaskHandle, ViewHandle
from ._transport import AdapterError

__all__ = [
    "Activity", "ActivityDisplay", "AdapterError", "Alignment", "Alternatives", "ArgumentName",
    "Banner", "BinaryData", "BlankLine", "ByteSize", "CalendarDate", "ColoredActivity",
    "ColoredFailure", "ColoredInfo", "ColoredSuccess", "ColoredText", "ColoredWarning",
    "Column", "Command", "Component", "Diagnostic", "DiagnosticLevel", "Duration",
    "ExamplesSection", "Failure", "Field", "FrameSource", "Help", "HelpBuilder", "HelpSection",
    "Info", "Inline", "InlineContent", "InputOutputSection", "Line", "LiteralBlock", "MessageBody",
    "NotesSection", "OptionName", "Optional", "OptionsSection", "OutputConfiguration", "ParametersSection", "Percentage",
    "ProgressBar", "ProgressDisplay", "Repeated", "Row", "Section", "SelectedFrame",
    "SemanticVersion", "Separator", "Session", "Spinner", "StagesDisplay", "SubcommandsSection",
    "Subtext", "Success", "Symbol", "SyntaxSequence", "TabLeader", "Table", "TaskDisplay",
    "TaskProgress", "TaskState", "Text", "TimeOfDay", "TimedFrames", "Timestamp", "Title",
    "PresentationHandle", "State", "TaskHandle", "TransferRate", "Tree", "TreeNode", "UsageSection", "View", "ViewHandle", "Warning",
    "decode_result", "encode_result", "encode_table", "encode_tree",
]
