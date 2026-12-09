---
type: presentation-component
---

# StagesDisplay

An ordered task group with independently addressable stages, shown through one output call.

## Usage

```csharp
var stages = new StagesDisplay("Updating project",
    new ActivityDisplay("Resolve dependencies"),
    new ActivityDisplay("Download files", state: TaskState.Pending),
    new ActivityDisplay("Validate project", state: TaskState.Pending));
stages.Show();
stages.StageAt(0).Succeed();
```

Constructing the description does not print. `Show` is the explicit output boundary; see [[docs/presentation/output/README|Output]].

## API contract

These are API extracts, not implementation bodies or a compiling source file.

```csharp
public sealed class StagesDisplay : IComponent
{
    public StagesDisplay(string title, params IEnumerable<TaskDisplay> stages);
    public string Title { get; }
    public IReadOnlyList<View> Stages { get; }
    public TaskHandle StageAt(int index);
}
```

Language adapters are documented for [[docs/integration/adapters/python/components/stages-display|Python]], [[docs/integration/adapters/powershell/components/stages-display|PowerShell]], [[docs/integration/adapters/nushell/components/stages-display|Nushell]].

## Composition

Composes a Section and one explicit child View per supplied TaskDisplay. `StageAt` returns the typed handle for an existing stage using its zero-based index. It shares the mounted identity of `Stages[index].Handle`, and its operations are available once the group is mounted. It accepts ActivityDisplay and ProgressDisplay through TaskDisplay.

```mermaid
classDiagram
    IComponent <|.. StagesDisplay
    StagesDisplay ..> Section
    StagesDisplay o-- "0..*" View : stages
    StagesDisplay ..> TaskHandle : StageAt
    TaskHandle --> ViewHandle
    View --> ViewHandle
    View o-- TaskDisplay
    TaskDisplay <|-- ActivityDisplay
    TaskDisplay <|-- ProgressDisplay
```

## Behavior and validation

Snapshot stage order and reject null entries. Title follows Section heading rules. Internally owned Views give each instance one placement lifetime. It never runs stages, infers dependencies or computes an equal-weight global percentage.

## Presentation

The preview shows the semantic arrangement. Browser rendering is illustrative; it does not verify terminal cell measurement.

### Colour tokens

| Part | Token |
|---|---|
| Heading | `title.foreground` |
| Rules and secondary detail | `subtext.foreground` |
| Stages | `Their task tokens` |

### Layout

Keep stages compact inside the group; request one lower gap after the complete group. Apply Section depth rules and shared narrow layout without adding margins between every stage.

Shared wrapping, Unicode and control handling are defined in [[docs/presentation/text-and-layout|Text and layout]]. Automatic margins collapse by maximum; explicit [[docs/presentation/components/blank-line|BlankLine]] remains additional content.

## Preview

![[docs/assets/captures/stages-display.png]]

[Open interactive preview](../../assets/previews/stages-display.html)

### Preview source

```csharp
var stages = new StagesDisplay("Updating project",
    new ActivityDisplay("Resolve dependencies"),
    new ActivityDisplay("Download files", state: TaskState.Pending),
    new ActivityDisplay("Validate project", state: TaskState.Pending));
stages.Show();
stages.StageAt(0).Succeed();
```

## JSON representation

Schema definitions for [`stages-display`](../../schemas/presentation-component-v1.schema.json#/$defs/stages-display).

The `stages-display` kind carries `title` and ordered `stages`, expressed as the stage View descriptions. Export preserves their initial content and explicit task states. Mounted stage updates and handles belong to the session.

```csharp
string json = new StagesDisplay("Updating project",
    new ActivityDisplay("Resolve dependencies"),
    new ActivityDisplay("Download files", state: TaskState.Pending)).ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "stages-display",
    "title": "Updating project",
    "stages": [
      {
        "kind": "view",
        "children": [
          {
            "kind": "activity-display",
            "title": "Resolve dependencies",
            "state": "running"
          }
        ]
      },
      {
        "kind": "view",
        "children": [
          {
            "kind": "activity-display",
            "title": "Download files",
            "state": "pending"
          }
        ]
      }
    ]
  }
}
```

## Live behavior

Show once, then use `StageAt(index)` to update or complete a stage through its `TaskHandle`. Completion can include final counts. A parent removal invalidates child handles. Retained identical child Views preserve identity during parent updates. Close freezes presentation; operation cancellation and success are application responsibilities.
