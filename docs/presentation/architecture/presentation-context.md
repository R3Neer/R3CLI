---
type: concept
---

# Presentation context

An output scope establishes the destination and preferences for its session. Each preparation pass captures the available width and produces rows that the session can emit or repaint.

## Responsibilities

| Owner | Responsibility |
|---|---|
| `Output` and `OutputDestination` | Select the standard channel or borrowed writer and create the session |
| `OutputSession` | Own view placement, coordinate refresh and choose stable emission or repaint |
| `PresentationRenderer` | Apply the configuration, measure content at the captured width and prepare rows |
| `TerminalRepaint` | Serialize writes, release conflicting regions and schedule one refresh at a time |
| `WindowsRegion` | Verify the console geometry, cursor position and previously written cells before editing |
| `AnsiRegion` | Check the selected Unix terminal dimensions and rewrite changed rows relative to the cursor |

## Rules

The session uses its `OutputConfiguration` for the lifetime of the scope. A new scope can load different preferences. `OutputConfiguration.WithTerminalBackground` lets the host supply the terminal's default RGB for theme resolution. Without that information, themes follow the fallback in [[docs/configuration/built-in-themes|Built-in themes]].

`PresentationRenderer.Prepare` reads the width once. An unknown width uses 80 cells; zero produces no rows. The resulting `PreparedOutput` contains the rows and the width used to compose them. The renderer resolves token styles, local overrides, table alignment and the optional region background while preparing those rows. The terminal layer checks the current viewport separately before writing a replacement.

Each standard channel has its own capability checks. A redirected channel or borrowed `TextWriter` uses stable output. The session coordinates its writes with other standard-channel sessions in the same process. Windows checks the console buffer before replacing a region. Linux and macOS use relative VT movement on a measurable ANSI terminal. Start on a fresh line and keep the terminal exclusive until the view closes. See [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]] for the limits of VT ownership.

In CI, `motion = "auto"` suppresses timed refresh. An explicit update can still replace a verified Windows region. Unix uses stable output by default in CI. On all platforms `motion = "always"` requests animation where supported and `motion = "never"` selects [[docs/presentation/output/capabilities|stable output]].

## Class diagram

```mermaid
classDiagram
    OutputDestination ..> OutputSession : creates
    OutputSession --> OutputConfiguration : session preferences
    OutputSession --> PresentationRenderer
    OutputSession --> TerminalRepaint : coordinates standard channels
    TerminalRepaint --> TerminalRegion : opens when eligible
    TerminalRegion <|-- WindowsRegion
    TerminalRegion <|-- AnsiRegion
    PresentationRenderer ..> PreparedOutput : prepares
    TerminalRepaint ..> PreparedOutput : replaces owned rows
```

## Example

A session opened on stderr can keep an editable region even when stdout is redirected. A later update prepares its rows at the current stderr width. If the terminal no longer matches the ownership proof, the update uses stable output. A `StringWriter` follows the same component layout at the reference width without cursor operations.
