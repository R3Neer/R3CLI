---
type: concept
---

# Presentation context

Each render pass uses one snapshot of the effective settings and available dimensions. Measurement and rendering consume the same snapshot. The output session controls placement, cursor operations and automatic refresh.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Output facade | Creates a scoped session with Output.Use and routes Show to the active session |
| ViewHandle | Identifies the originating session for Update, Close and Remove |
| Output session | Borrows the writer, combines Spectre detection with R3CLI preferences, resolves settings and captures dimensions for each pass |
| Renderer | Measures and draws components using the same presentation context throughout a pass |

The component model supplies the content captured during construction. The session owns the writer reference, console integration, region ownership, handles and animation scheduling. See [[docs/presentation/output/sessions-and-handles|Sessions and handles]] for the public output boundary.

## Rules

### Session settings and pass dimensions

Snapshot the applicable configuration when Output.Use opens the scope. A new scope can adopt changes. Resolve the theme and token styles for the session. If automatic selection needs a terminal background query, defer that query to preparation for the first write. Attempt it only with coordinated input ownership and a bounded wait. Use the documented fallback when a safe query is unavailable. Reuse the resolved settings, including the theme, for the lifetime of the scope. See [[docs/configuration/built-in-themes|Built-in themes]].

Capture dimensions at the beginning of each pass. Width is effective available width in terminal cells. Unknown width falls back to 80. A known width of zero skips content rendering. Negative dimensions are invalid. A null height means no applicable height is known. A resize is reflected in the next pass.

The settings store effective styles for the standard and configured custom tokens. An absent RegionBackground preserves the terminal background. LiteralBlock keeps its separate local background rule. Colour suppression applies to token styles and explicit RGB choices independently of Unicode and cursor capabilities. Resolve an inherited ColoredText style at its placement using the symbol style or the ordinary text foreground as applicable. Shared settings stay immutable.

TextAlignment stores the configured alignment for standalone text and Line. A local With override is resolved before composition. See [[docs/presentation/architecture/measurement-and-composition|Measurement and composition]].

TableAlignment stores concrete defaults for headers and for original-value categories. Explicit column alignment and the interpretation of Auto follow [[docs/presentation/components/table|Table]] and [[docs/configuration/toml|TOML configuration]].

### Output permissions

CanUpdateInPlace and Animate are effective session properties. CanUpdateInPlace uses evidence for the actual destination, supported cursor operations, the selected output policy and ownership of the affected region. Spectre provides capability evidence. R3CLI must confirm ownership before rewriting, including when stdout and stderr share a physical terminal. When safe rewriting is unavailable, meaningful updates use stable output.

Animate requires CanUpdateInPlace. Under motion = auto, noninteractive output defaults to stable behavior. Motion = always can request animation on an editable destination with a safely owned region. Motion = never selects stable output. An explicit Update can rewrite a region when CanUpdateInPlace permits it even if Animate is false. Start automatic refresh only when Animate permits it and animating content is active. The renderer draws the supplied frame for that pass. See [[docs/presentation/output/capabilities|Capabilities and stable output]].

## API contract

These internal declarations specify responsibilities and omit implementation bodies. Style is supplied by Spectre.Console. Alignment is the existing R3CLI table enum.

```csharp
using System.Collections.Immutable;
using Spectre.Console;

internal sealed record PresentationSettings(
    ImmutableDictionary<string, Style> Tokens,
    Style? RegionBackground,
    bool UseUnicode,
    bool MultilineSpacing,
    Alignment TextAlignment,
    TableAlignment TableAlignment);

internal readonly record struct PresentationContext(
    PresentationSettings Settings,
    int Width,
    int? Height);

internal readonly record struct TableAlignment(
    Alignment Headers,
    Alignment Number,
    Alignment Text,
    Alignment Boolean,
    Alignment DateTime,
    Alignment Duration,
    Alignment Other,
    Alignment Mixed);

internal sealed class OutputSession
{
    internal bool CanUpdateInPlace { get; }
    internal bool Animate { get; }

    internal PresentationContext CapturePresentationContext();
}
```

The session member list covers only the presentation context boundary. Records group the data for a pass. Their generated equality does not determine whether to redraw.

## Class diagram

```mermaid
classDiagram
    Output ..> OutputScope : Use
    OutputScope --> OutputSession : owns lifetime
    OutputSession --> TextWriter : borrows
    ViewHandle --> OutputSession : originating session
    OutputSession --> PresentationSettings : retains
    OutputSession ..> PresentationContext : captures per pass
    PresentationContext --> PresentationSettings : shares
    PresentationSettings --> TableAlignment : table defaults
    PresentationSettings --> Style : Spectre styles
    OutputSession ..> Renderer : requests rendering
    Renderer ..> PresentationContext : measures and draws
    Renderer ..> IComponent : reads
```

Renderer denotes the rendering responsibility. See [[docs/presentation/architecture/static-rendering|Static rendering]] for row emission and [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]] for region ownership.

## Example

```csharp
using var scope = Output.Use(StandardChannel.Stderr);

var table = new Table(
    ["File", "Bytes"],
    new Row("archive.zip", 2048L));

var handle = Output.Show(table, new ActivityDisplay("Checking metadata"));

// When the caller finishes checking:
handle.Update(table, new Success("Metadata checked"));
handle.Close();
```

A first pass can measure and draw the table at 100 cells. After a resize, the next pass can use 72 cells with the same resolved settings. On a terminal with an owned editable region, the explicit update replaces the display in place. With stderr redirected to a file, the session appends the meaningful update without emitting automatic frames.
