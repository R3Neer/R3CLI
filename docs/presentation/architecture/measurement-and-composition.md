---
type: concept
---

# Measurement and composition

The renderer converts captured component descriptions into physical rows for one preparation pass. Block layout assigns local widths before wrapping and determines the spacing between rows.

## Responsibilities

| Owner | Responsibility |
|---|---|
| `ComponentDescription` | Carries the captured text, semantic roles and component relationships |
| `PresentationRenderer` | Resolves styles, measures blocks, composes rows and applies alignment and margins |
| `StaticLineLayout` | Measures graphemes, repeat patterns and permitted breaks in terminal cells |
| `PreparedOutput` | Carries the resulting styled rows and the width used to compose them |

## Rules

The renderer reads component descriptions to build styled glyphs. Message indicators and help syntax supply their own prefix and delimiter geometry during rendering. Preferred spans keep short groups together when space permits. Styled gaps, explicit line breaks and inherited message-body colours are resolved before row emission.

`StaticLineLayout.Text` enumerates complete text elements from the styled fragments, including elements that cross a style boundary. It uses Spectre's `Segment.CellCount()` to measure terminal cells. A grapheme wider than the full line uses a visible escaped representation. The same cell measure informs block widths, padding and wrapping. Alignment is applied as rows are composed. See [[docs/presentation/text-and-layout|Text and layout]] for the observable wrapping rules.

Tables assign column widths before wrapping the cells. Trees select the available branch layout and preserve source traversal order. Vertical composition collapses automatic margins at each boundary; `BlankLine` contributes an explicit row. See [[docs/presentation/components/table|Table]] and [[docs/presentation/components/tree|Tree]].

## Class diagram

```mermaid
classDiagram
    PresentationRenderer ..> ComponentDescription : reads
    PresentationRenderer ..> StaticLineLayout : wraps
    StaticLineLayout ..> Glyph : measures
    Glyph --> Style
    PresentationRenderer ..> PreparedOutput : prepares
    PreparedOutput o-- Segment : styled rows
```

## Example

At eight cells, a warning with the body `Build failed` wraps its second word to the continuation indent. The indicator keeps the warning style and the body keeps its text style.

```text
! Build
  failed
```
