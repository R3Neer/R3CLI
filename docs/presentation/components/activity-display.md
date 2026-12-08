---
type: presentation-component
---

# ActivityDisplay

The ready-made indeterminate task display: state indicator, title and optional secondary detail.

## Usage

```csharp
var handle = new ActivityDisplay(
    "Resolving dependencies",
    detail: "Checking package metadata").Show();
// When actual work has finished:
handle.Update(new ActivityDisplay(
    "Resolving dependencies", state: TaskState.Succeeded));
handle.Close();
```

Constructing the description does not print. `Show` is the explicit output boundary; see [[docs/presentation/output/README|Output]].

## API contract

These are API extracts, not implementation bodies or a compiling source file.

```csharp
public sealed class ActivityDisplay : TaskDisplay
{
    public ActivityDisplay(string title, string? detail = null,
        TaskState state = TaskState.Running, Spinner? spinner = null,
        Diagnostic? diagnostic = null);
}
```

Language adapters are documented for [[docs/integration/adapters/python/components/activity-display|Python]], [[docs/integration/adapters/powershell/components/activity-display|PowerShell]], [[docs/integration/adapters/nushell/components/activity-display|Nushell]].

## Composition

Specializes TaskDisplay from [[docs/presentation/progress-model|Progress model]]. Reuses Spinner and Text/Subtext; an optional Diagnostic remains a structured explanation. Use this when no reliable total exists.

```mermaid
classDiagram
    IComponent <|.. TaskDisplay
    TaskDisplay <|-- ActivityDisplay
    TaskDisplay --> TaskState
    TaskDisplay --> Spinner
    TaskDisplay --> Diagnostic
```

## Behavior and validation

Title is required single-line text. Detail is optional secondary text. Only Running animates; omission of Spinner selects its default. State is explicit; a Diagnostic does not change it or trigger work.

## Presentation

The preview shows the semantic arrangement. Browser rendering is illustrative; it does not verify terminal cell measurement.

### Colour tokens

| Part | Token |
|---|---|
| Running indicator | `accent.foreground` |
| Success indicator | `success.symbol.foreground` |
| Failure indicator | `failure.symbol.foreground` |
| Title/body | `text.foreground` |
| Detail and pending structure | `subtext.foreground` |

### Layout

Keep the indicator and body aligned; wrap details without truncation. The whole task display requests one collapsed lower gap, not a gap after every internal line.

Shared wrapping, Unicode and control handling are defined in [[docs/presentation/text-and-layout|Text and layout]]. Automatic margins collapse by maximum; explicit [[docs/presentation/components/blank-line|BlankLine]] remains additional content.

## Preview

![[docs/assets/captures/activity-display.png]]

[Open interactive preview](../../assets/previews/activity-display.html)

### Preview source

```csharp
var handle = new ActivityDisplay(
    "Resolving dependencies",
    detail: "Checking package metadata").Show();
// When actual work has finished:
handle.Update(new ActivityDisplay(
    "Resolving dependencies", state: TaskState.Succeeded));
handle.Close();
```

## JSON representation

Schema definitions for [`activity-display`](../../schemas/presentation-component-v1.schema.json#/$defs/activity-display).

The `activity-display` kind carries `title` and `state`, with optional `detail`, explicit `spinner` and `diagnostic`. An omitted spinner selects the built-in default when running. The description retains application state and omits the current animation frame.

```csharp
string json = new ActivityDisplay(
    "Resolving dependencies", detail: "Checking package metadata").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "activity-display",
    "title": "Resolving dependencies",
    "state": "running",
    "detail": "Checking package metadata"
  }
}
```

## Live behavior

The capture shows the initial Show snapshot; the Update control corresponds to the explicit successful replacement in the source. Update by replacing the description, preserving the output handle. Stop animation on terminal states or Close/Remove. The component never schedules dependency resolution or chooses success itself.

## Structured data

Keep Title, Detail, State and Diagnostic separate. Activity reports an unknown total and must not derive a percentage from elapsed time.
