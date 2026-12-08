---
type: concept
---

# Static rendering

Static rendering emits the physical rows that R3CLI has already laid out. One render pass uses the same dimensions, styles and character choices from composition through emission.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Line composer and block layout | Supply rows in order with final cell positions, widths, literal text and resolved fragment styles |
| Static renderer | Emit each row once, preserving its cell positions and explicit blank rows |
| Output session | Supply the selected writer, its effective capabilities and the Spectre console associated with that destination |
| Spectre.Console | Encode supported styles for styled output |
| Structured output | Deliver native data through its separate output path |

## Rules

Use one internal top-level Spectre `IRenderable` for the styled path. Project finalized rows to literal `Segment` values and explicit line breaks. Report the occupied width from the composed rows and use the same pass dimensions at the Spectre boundary. Each row, including a blank row, ends with one line break. Zero rows emit nothing.

Derive gap spaces from the measured cell positions and widths. Preserve explicit spaces, including styled spaces in a LiteralBlock. Plain gap spaces use the default style. Emit no automatic padding after the content. The renderer consumes the cell widths it receives and leaves the component layout, wrapping and Unicode fallback to the preceding stages.

When the effective output policy selects plain text, emit the same row text and gaps directly to the selected `TextWriter` and use its line ending. This keeps styled fragments out of Spectre's legacy backend, which can mutate process console colours even when its destination is a different writer. The session selects each standard channel independently. The renderer does not dispose the writer.

Use Spectre's high-level styled write operation as the selected route. Spectre's public `AnsiWriter` is a verified alternative for styled emission if a future package or host fails the same checks. Keep ANSI style encoding inside Spectre. Region identity, cursor operations, redraw and refresh are owned by later phases.

## Example

A composed row contains a warning indicator at cell 0 and `Build` at cell 2. A second row contains `failed` at cell 2. A styled render emits the indicator with its warning style and fills the intervening positions with unstyled spaces. The plain writer emits the same two lines.

```text
! Build
  failed
```

## Verification

The isolated probe ran on Windows with .NET SDK 11.0.100-rc.2.26504.105 and Spectre.Console 0.57.2. It supplied precomposed rows directly at the rendering boundary.

| Case | Observed result |
|---|---|
| Styled high-level write and public AnsiWriter | Exact fixture text after removing style sequences. Both preserved the full-width row, leading and trailing spaces, literal brackets, the CJK character, the combining sequence and the joined emoji. |
| Blank rows and zero rows | Both styled paths and the plain path emitted one line break per blank row. Zero rows emitted nothing. |
| Style bounds | Both styled paths reset the foreground after the tagged text and the background at the end of the styled padding. |
| Exact-width terminal row | The high-level styled path wrote an 80-cell row followed by one short row in a Windows pseudoterminal. The cursor advanced exactly two rows and returned to column zero. |
| Plain writers | A file and a StringWriter received exact plain text. The StringWriter honoured its configured line ending, and the caller could continue using the file writer after rendering. |
| Independent standard channels | Under a Windows pseudoterminal, a redirected stdout or stderr received only its own plain marker while the other channel remained styled. With both redirected, both received plain output. |

This verifies the static emission paths. Cell measurement across fonts, native adapter transport, and drawing into editable regions remain separate integration checks.

## References

- [Spectre.Console rendering model](https://spectreconsole.net/console/explanation/understanding-rendering-model/)
- [Legacy console backend in 0.57.2](https://github.com/spectreconsole/spectre.console/blob/0.57.2/src/Spectre.Console/Internal/Backends/Legacy/LegacyConsoleBackend.cs)
- [AnsiWriter in 0.57.2](https://github.com/spectreconsole/spectre.console/blob/0.57.2/src/Spectre.Console.Ansi/AnsiWriter.cs)
