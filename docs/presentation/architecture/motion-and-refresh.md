---
type: concept
---

# Motion and refresh

A mounted animation selects a frame from elapsed time or from consumer state. Automatic refresh brings a temporal frame into the editable region through the same session coordination as explicit updates.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Frame source | Defines the cadence or supplies an explicit frame index |
| Mounted animation | Retains the start timestamp for its placement and selects a frame from the pass timestamp |
| Region coordination | Schedules the next wake-up for active animations and serializes repaint with session operations |
| Renderer | Draws the frame chosen for the current pass |

## Rules

### Frame selection

Start temporal time when the placement is first shown. Keep its start timestamp when an update retains its mounted view and animation. Use .NET `TimeProvider` for monotonic timestamps and scheduling. Capture one timestamp for the whole region pass and use it to calculate each temporal frame as the elapsed whole intervals modulo the frame count. A late refresh selects the current frame and skips missed frames. The original start timestamp keeps the cadence independent of render delays.

`SelectedFrame` receives its index through explicit consumer state. It schedules no temporal wake-up. Constructing a component starts no clock.

### Scheduling

Keep at most one pending automatic wake-up per editable physical region. Schedule it for the earliest upcoming frame boundary among the eligible timed animations in that region. When it runs, process all due changes in one pass. Recalculate the next deadline after an explicit update or refresh. Cancel the wake-up when there are no eligible timed animations. Eligibility requires an active mounted placement, effective `Animate` permission and safe region ownership. The same coordination applies when multiple sessions share a terminal.

### Serialization and stopping

A timer requests refresh. Session and terminal coordination recheck current content, lifecycle and ownership before writing. A pending refresh uses the latest committed view content when it runs. Closing a group freezes its last visible frame, including its animated descendants. Removing a group or disposing its session invalidates queued work for those placements. Refreshes can continue for other eligible groups.

When safe repaint becomes unavailable, cancel the pending region wake-up and ignore any stale requests for that region. A temporal frame produces no append-only event. Subsequent meaningful consumer changes follow [[docs/presentation/output/capabilities|stable output]]. Explicit updates can still repaint when `CanUpdateInPlace` permits it with `Animate` disabled. See [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]] for the ownership boundary.

## Example

Two four-frame spinners start together with intervals of 100 ms and 150 ms.

| Elapsed time | 100 ms frame | 150 ms frame |
|---|---:|---:|
| 0 ms | 0 | 0 |
| 100 ms | 1 | 0 |
| 150 ms | 1 | 1 |
| 300 ms | 3 | 2 |

At 300 ms both change in the same repaint. If the region was busy and the first refresh runs at 350 ms, it draws frames 3 and 2 once. If either spinner closed before that refresh, its last visible frame stays frozen.

## Verification

During implementation, use a controllable time provider to verify first frame, elapsed-time selection, skipped frames, retained placements, independent cadences and shared repaint. Exercise a queued refresh across Update, Close, Remove, session disposal and region loss. Check that the stable output path retains meaningful updates without emitting timed frames.

## References

- [.NET TimeProvider](https://learn.microsoft.com/en-us/dotnet/standard/datetime/timeprovider-overview)
- [Rich spinner frame selection](https://rich.readthedocs.io/en/stable/_modules/rich/spinner.html)
- [Rich live refresh coordination](https://rich.readthedocs.io/en/stable/_modules/rich/live.html)
