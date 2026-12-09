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
| `TerminalRepaint` | Verify Windows console geometry, cursor position and owned cells before editing |

## Rules

The session uses its `OutputConfiguration` for the lifetime of the scope. A new scope can load different preferences. `OutputConfiguration.WithTerminalBackground` lets the host supply the terminal's default RGB for theme resolution. Without that information, themes follow the fallback in [[docs/configuration/built-in-themes|Built-in themes]].

`PresentationRenderer.Prepare` reads the width once. An unknown width uses 80 cells; zero produces no rows. The resulting `PreparedOutput` contains the rows and the width used to compose them. The renderer resolves token styles, local overrides, table alignment and the optional region background while preparing those rows. The terminal layer checks the current viewport separately before writing a replacement.

Each standard channel is evaluated independently. A borrowed `TextWriter` uses stable output. An attached Windows terminal can repaint if R3CLI can verify ownership of the affected region. `motion = auto` suppresses timed refresh in CI; `motion = never` selects stable output. Explicit updates can still repaint a verified region when timed refresh is suppressed by CI. See [[docs/presentation/output/capabilities|Capabilities and stable output]].

## Class diagram

```mermaid
classDiagram
    OutputDestination ..> OutputSession : creates
    OutputSession --> OutputConfiguration : session preferences
    OutputSession --> PresentationRenderer
    OutputSession --> TerminalRepaint : eligible Windows channel
    PresentationRenderer ..> PreparedOutput : prepares
    TerminalRepaint ..> PreparedOutput : replaces owned rows
```

## Example

A session opened on stderr can keep an editable region even when stdout is redirected. A later update prepares its rows at the current stderr width. If the terminal no longer matches the ownership proof, the update uses stable output. A `StringWriter` follows the same component layout at the reference width without cursor operations.
