---
type: concept
---

# Static rendering

Static rendering emits the physical rows that R3CLI has already laid out. One render pass uses the same dimensions, styles and character choices from composition through emission.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Composition | Supplies rows in order, including resolved styles and space segments |
| Static renderer | Emit each row once, preserving its cell positions and explicit blank rows |
| Output session | Supply the selected writer, its effective capabilities and the Spectre console associated with that destination |
| Spectre.Console | Encode supported styles for styled output |
| Structured output | Deliver native data through its separate output path |

## Rules

Use one internal top-level Spectre `IRenderable` for the styled path. Project finalized rows to literal `Segment` values and explicit line breaks. Report the occupied width from the composed rows and use the same pass dimensions at the Spectre boundary. Each row, including a blank row, ends with one line break. Zero rows emit nothing.

The prepared segments include gap spaces and explicit spaces, including styled padding in a LiteralBlock. Default-style gaps preserve their positions in either emission path. The emission step does not wrap or pad rows again.

When the effective output policy selects plain text, emit the same row text and gaps directly to the selected `TextWriter` and use its line ending. This keeps styled fragments out of Spectre's legacy backend, which can mutate process console colours even when its destination is a different writer. The session selects each standard channel independently. The renderer does not dispose the writer.

Spectre encodes the styled rows. [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]] owns region identity, cursor operations, redraw and refresh.

## Example

A composed row contains a warning indicator at cell 0 and `Build` at cell 2. A second row contains `failed` at cell 2. A styled render emits the indicator with its warning style and fills the intervening positions with unstyled spaces. The plain writer emits the same two lines.

```text
! Build
  failed
```

## Verification

The static emission checks exercise precomposed rows at the rendering boundary.

| Case | Observed result |
|---|---|
| Styled emission | Exact fixture text after removing style sequences. The styled path preserved the full-width row, leading and trailing spaces, literal brackets, the CJK character, the combining sequence and the joined emoji. |
| Blank rows and zero rows | The styled and plain paths emitted one line break per blank row. Zero rows emitted nothing. |
| Style bounds | Both styled paths reset the foreground after the tagged text and the background at the end of the styled padding. |
| Exact-width terminal row | The high-level styled path wrote an 80-cell row followed by one short row in a Windows pseudoterminal. The cursor advanced exactly two rows and returned to column zero. |
| Plain writers | A file and a StringWriter received exact plain text. The StringWriter honoured its configured line ending, and the caller could continue using the file writer after rendering. |
| Independent standard channels | Under a Windows pseudoterminal, a redirected stdout or stderr received only its own plain marker while the other channel remained styled. With both redirected, both received plain output. |

The [[docs/integration/presentation-implementation|verification guide]] covers native transport and editable regions.

## References

- [Spectre.Console rendering model](https://spectreconsole.net/console/explanation/understanding-rendering-model/)
- [Legacy console backend in 0.57.2](https://github.com/spectreconsole/spectre.console/blob/0.57.2/src/Spectre.Console/Internal/Backends/Legacy/LegacyConsoleBackend.cs)
