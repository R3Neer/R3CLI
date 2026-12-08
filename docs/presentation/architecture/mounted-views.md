---
type: concept
---

# Mounted views and safe repaint

An output session retains the current content and identity of each mounted view. Terminal coordination determines which physical rows the session can safely repaint. A handle stays associated with its originating session throughout its placement lifetime.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Output session | Owns the ordered roots and handle index, applies placement changes and serializes its operations |
| Mounted view | Holds the current ordered contents and closed state of one group |
| Terminal coordination | Serializes cursor operations across sessions on the same physical terminal and tracks the editable region |
| Layout and static rendering | Compose at the current pass dimensions and emit the resulting rows |

## Rules

### Placement and identity

Each Show creates a root and returns its handle. An explicit View inside the shown content mounts as a child using the handle it reserved. Ordinary components remain ordered items. A mounted view has one parent at most and one placement lifetime. Reject cycles and duplicate placements before changing the tree or writing output.

A session indexes mounted handles by identity. The session owns subscriptions and the current snapshot of [[docs/presentation/architecture/bound-content|bound content]] for each placement. The index and ordered trees refer to the same mounted objects. Update replaces a group's ordered items and returns its existing handle. An explicitly retained child View reuses its mounted object and current contents. Dropping a child invalidates that child and its descendants. Position and height come from layout for each pass.

### Closing and removing

Close freezes the group's current content and stops its animation. Its descendants are within the frozen group. The group remains in the layout while its representation is owned. A preceding group may grow and push it down, or a new width may wrap its frozen content differently. A sibling outside the closed group can still receive updates.

Remove invalidates the group and its descendants. It can erase a closed group's representation while those rows remain owned and editable. In stable output, removing a group leaves its already emitted text in the history. See [[docs/presentation/output/sessions-and-handles|Sessions and handles]] for the public lifecycle.

### Repaint and loss of ownership

Coordinate one editable region per physical terminal. Sessions sharing that terminal, including stdout and stderr when they reach the same surface, serialize their writes and repaint operations through the same coordination. Begin with a repaint of the full owned region. Capture the current dimensions, compose the ordered contents and verify that the previous representation can be located and overwritten safely and that the replacement fits. Limit cursor operations and erasure to the owned region. Preserve unrelated screen contents and scrollback.

If the old region cannot be located or safely overwritten, or the new representation does not fit, relinquish the region. This includes a resize that makes previously owned rows unsafe to address. Retain the logical groups and send subsequent meaningful updates for still-active handles through stable append-only output. Suppress automatic frame writes on that path. A later Show can start a fresh editable region when ownership and dimensions permit. Earlier output stays in place. The same stable path applies when the destination never supports in-place updates.

## API contract

These internal extracts add the placement members of OutputSession. See [[docs/presentation/architecture/presentation-context|Presentation context]] for the session's capability and context members.

```csharp
using System.Collections.Immutable;

internal sealed class OutputSession
{
    internal IReadOnlyList<MountedView> Roots { get; }
    internal MountedView GetMountedView(ViewHandle handle);
}

internal sealed class MountedView
{
    internal ViewHandle Handle { get; }
    internal ImmutableArray<ViewItem> Items { get; private set; }
    internal bool IsClosed { get; private set; }
}

internal abstract record ViewItem
{
    internal sealed record Component(IComponent Value) : ViewItem;
    internal sealed record ChildView(MountedView Value) : ViewItem;
}
```

## Class diagram

```mermaid
classDiagram
    OutputScope --> OutputSession : owns lifetime
    OutputSession *-- "0..*" MountedView : ordered roots
    OutputSession ..> ViewHandle : indexes by identity
    MountedView --> ViewHandle
    MountedView *-- "0..*" ViewItem : ordered contents
    ViewItem <|-- Component
    ViewItem <|-- ChildView
    Component --> IComponent
    ChildView --> MountedView
```

## Example

```csharp
using var scope = Output.Use(StandardChannel.Stderr);
var summary = new View(new Field("Files", 12));
var notice = new View(new Warning("Two files skipped"));
var report = Output.Show(new Title("Project report"), summary, notice);

notice.Handle.Close();
summary.Handle.Update(
    new Field("Files", 25),
    new Field("Folders", 3));
```

The current report contains an extra field. On an editable terminal the closed notice moves down with the layout and keeps its message. If a resize makes the old region unsafe to repaint, the previously emitted report stays in place and meaningful updates to the active summary append through stable output.
