---
type: concept
---

# State and bound content

State holds an application value. A binding declares how a mounted component follows that value through the same session coordination as explicit updates.

## Responsibilities

| Owner | Responsibility |
|---|---|
| State | Hold the current typed value and publish assignments |
| Bound component | Capture the ordinary component for the current state and expose invalidation |
| Output session | Own each placement's current capture, refresh and subscription lifetime |
| Adapter | Observe state where it lives and send the resulting update to the C# session |

## Rules

Assign to State.Value to publish a change. For mutable contents, publish by assigning the updated value. Constructing a binding creates a reusable description. Mounting it starts the placement subscription.

Mounting captures the current state for the initial snapshot. The session subscribes after committing the placement, then checks the captured version so an assignment during mounting still queues a refresh. The subscription queues invalidation through the session. The session serializes that work with Update, Close, Remove and repaints. It reads the live placement again before applying an invalidation and uses one captured result for measurement and drawing. Multiple pending state changes can use the latest captured value. Close freezes the last visible representation and releases the subscription. Remove, disposal and replacement of bound content release the affected subscription. Queued work for a detached or closed placement has no effect.

Bindings reuse the existing presentation semantics of their snapshots. Text bindings produce an IMessageBody and keep the selected text role. A bound Field keeps its label and separator. View.Bind encloses a bound item in an ordinary View with a reserved handle. Its builder can replace a complete Table, Tree or progress display. The outer handle survives those replacements. Source values stay with the program that owns them.

Component JSON exports a bound item's current presentation snapshot. Export does not subscribe or transfer state, callbacks or handles. Python owns its state and callbacks, and sends a batch of rendered slot values through `bind-update`. A slot is scoped to its mounted view. See [[docs/integration/adapters/python/session-v2|Python session v2]].

## API contract

These signature extracts describe the internal placement mechanism and the public state holder. The public factories are specified in the [[docs/presentation/components/text|Text and ColoredText]], [[docs/presentation/components/subtext|Subtext]], [[docs/presentation/components/field|Field]] and [[docs/presentation/components/view|View]] references.

```csharp
public sealed class State<T>
{
    public State(T value);
    public T Value { get; set; }
}

internal interface IBoundComponent : IComponent
{
    long Version { get; }
    IComponent CaptureCurrent();
    IDisposable Subscribe(Action invalidate);
}
```

CaptureCurrent returns ordinary component content valid at its insertion site. A captured message body remains inline. Subscribe returns the lifetime token the session owns for that placement.

## Class diagram

```mermaid
classDiagram
    class IBoundComponent { <<interface>> }
    OutputSession ..> IBoundComponent : captures and subscribes
    IBoundComponent ..> IComponent : produces content
    IBoundComponent ..> State : uses source
    IBoundComponent ..> IDisposable : subscription lifetime
    View o-- IBoundComponent : bound item when created by Bind
    View --> ViewHandle
```

## Example

```csharp
using var scope = Output.Use(StandardChannel.Stderr);
State<int> files = new(12);

var summary = Field.Bind("Files", files);
var progress = View.Bind(files, count =>
    new ProgressDisplay("Checking files", new TaskProgress(count, 40)));

Output.Show(summary, progress);

files.Value = 25;
progress.Handle.Close();
files.Value = 30;
```

Assignments queue C# refreshes. The field can reach 30, and the closed progress view keeps whichever snapshot was committed when Close ran. Close does not wait for a queued assignment to paint.
