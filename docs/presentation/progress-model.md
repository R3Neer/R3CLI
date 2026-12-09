---
type: concept
---

# Progress model

Counts, task state and presentation are separate. Presentation never starts work or infers successful execution.

## Responsibilities

Describe counts and explicit task state for the ready-made activity displays. Output owns animation and lifetime; the application owns execution, cancellation and completion decisions.

## API contract

```csharp
public enum TaskState
{
    Pending, Running, Succeeded, Failed, Cancelled
}

public readonly record struct TaskProgress
{
    public TaskProgress(long completed, long? total = null, string? unit = null);
    public long Completed { get; }
    public long? Total { get; }
    public string? Unit { get; }
}

public abstract class TaskDisplay : IComponent
{
    private protected TaskDisplay(string title, string? detail,
        TaskState state, Spinner? spinner, Diagnostic? diagnostic);
    public string Title { get; }
    public string? Detail { get; }
    public TaskState State { get; }
    public Spinner? Spinner { get; }
    public Diagnostic? Diagnostic { get; }
}

public sealed class TaskHandle : IPresentationHandle
{
    public void Update(TaskDisplay display);
    public void Succeed();
    public void Succeed(TaskProgress progress);
    public void Fail(Diagnostic? diagnostic = null);
    public void Fail(TaskProgress progress, Diagnostic? diagnostic = null);
    public void Cancel();
    public void Cancel(TaskProgress progress);
    public void Close();
    public void Remove();
}
```

Use the built-in `ActivityDisplay` or `ProgressDisplay` when supplying a `TaskDisplay`. Applications can wrap and compose those components through `IComponent`.

## Class diagram

```mermaid
classDiagram
    IComponent <|.. TaskDisplay
    TaskDisplay <|-- ActivityDisplay
    TaskDisplay <|-- ProgressDisplay
    TaskDisplay --> TaskState
    TaskDisplay --> Spinner
    TaskDisplay --> Diagnostic
    ProgressDisplay --> TaskProgress
    StagesDisplay o-- View
    StagesDisplay ..> TaskHandle : StageAt
    View --> TaskDisplay
    IPresentationHandle <|.. TaskHandle
    TaskHandle --> ViewHandle
```

## Rules

TaskProgress is an immutable readonly record struct with generated value equality. Its explicit constructor validates Completed, Total and Unit together; get-only properties expose no init path for invalid with-expressions. Counts are nonnegative. Completed cannot exceed a known Total; null means unknown total. Zero/zero represents an empty workload at 100 percent, without implying success. default(TaskProgress) is valid unknown progress. A unit is absent when null; an explicit blank unit is invalid. Replacement counts may decrease and are not silently clamped.

Only Running animates. ActivityDisplay needs no total; ProgressDisplay requires a known one. Reaching the total, assigning a Diagnostic or closing the view does not change State. StagesDisplay does not schedule steps or weight them equally.

Call `Show()` on a TaskDisplay to mount it and get a TaskHandle, or get an existing stage with `StagesDisplay.StageAt(index)`. The typed handle updates the display in the same mounted view. A stage shares its state with the corresponding general view handle. If that view is replaced with other content, the typed handle cannot update or complete it.

`Succeed()`, `Fail()` and `Cancel()` replace the spinner with the final marker and close the view in the same session operation. Completion keeps the latest title, detail and progress, including a partial count. Supply final counts with a known total to update the count and marker together. This can complete an activity as a determinate task in one call. `Fail(diagnostic)` replaces the current diagnostic when one is provided. If the destination rejects a write, the session keeps the previous task state so the caller can retry. `Close()` freezes the current presentation, including its current spinner frame if the task is still running. `Remove()` uses the ordinary [[docs/presentation/output/sessions-and-handles|view lifetime rules]].

## Example

```csharp
var progress = new TaskProgress(25, 40, "files");
var display = new ProgressDisplay("Downloading files", progress);
var handle = display.Show();
handle.Update(new ProgressDisplay("Downloading files",
    new TaskProgress(40, 40, "files")));
handle.Succeed();
```

Automatic feedback belongs to [[docs/command-system/automatic-activity|Command activity]], not to these data constructors. Stable output is an [[docs/presentation/output/README|output strategy]], not a fourth task state.
