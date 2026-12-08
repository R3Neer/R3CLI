---
type: concept
---

# Measurement and composition

Line composition turns captured inline content into physical rows for one presentation pass. Block layout assigns local widths and places the resulting rows. Drawing consumes the positions and styles that composition produced.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Component description | Supplies content and semantic relationships such as a message indicator or syntax delimiter |
| Block layout | Allocates width, resolves effective alignment, requests continuation indentation and places rows |
| Line composer | Measures cells, chooses breaks, resolves inline padding and places styled text fragments |
| Renderer | Draws the composed rows in their given positions |

## API contract

These internal extracts describe the contract. `Style` is from Spectre.Console.

```csharp
using System.Collections.Immutable;
using Spectre.Console;

internal interface IAffixedContent
{
    InlineAffix Prefix { get; }
    IInlineContent Body { get; }
    InlineAffix? Suffix => null;
    bool PreferWhole => false;
}

internal readonly record struct InlineAffix(
    Symbol Symbol,
    Symbol? AsciiAlternative = null,
    string? ForegroundToken = null,
    bool SpaceAfter = false);

internal union LineContent(IReadOnlyList<IInlineContent>, IAffixedContent);

internal readonly record struct LineFragment(
    int Column, int CellWidth, string Text, Style Style);

internal readonly record struct ComposedLine(
    int UsedWidth, ImmutableArray<LineFragment> Fragments);

internal static class LineComposer
{
    internal static ImmutableArray<ComposedLine> Compose(
        LineContent content,
        PresentationContext context,
        int availableWidth,
        Alignment alignment,
        int continuationIndent = 0);

    internal static int MeasureNaturalWidth(
        LineContent content,
        PresentationContext context);
}
```

## Class diagram

```mermaid
classDiagram
    class IInlineContent { <<interface>> }
    class IAffixedContent { <<internal interface>> }
    class LineContent { <<internal union>> }
    IComponent <|-- IInlineContent
    IComponent <|.. SymbolTextBase
    IAffixedContent <|.. SymbolTextBase
    SymbolTextBase <|-- Warning
    Warning <|-- ColoredWarning
    IInlineContent <|.. ArgumentName
    IAffixedContent <|.. ArgumentName
    IInlineContent <|.. Optional
    IAffixedContent <|.. Optional
    IAffixedContent --> InlineAffix
    IAffixedContent --> IInlineContent : Body
    LineContent ..> IInlineContent : list case
    LineContent ..> IAffixedContent : affixed case
    LineComposer ..> LineContent
    LineComposer ..> PresentationContext
    LineComposer ..> ComposedLine
    ComposedLine *-- LineFragment
```

## Rules

### Inputs and traversal

`Line` supplies its existing list of inline pieces. A message block supplies its `IAffixedContent` description. `SymbolTextBase` provides that description for its family from the existing indicator and `Body`. Concrete messages own their indicators, ASCII alternatives and tokens. `ArgumentName` and `Optional` provide their own syntax and implement both interfaces. `IAffixedContent` and `IInlineContent` are independent. Standard messages remain block-only.

The union distinguishes a list from a single affixed piece. While walking a list or a nested body, check `IAffixedContent` on each piece and compose it through that interface when present. Its body references the component's existing content. One traversal tracks the current column across nested pieces. The compositor uses the `PresentationContext` to resolve characters and styles, including symbol-colour inheritance at the placement of a `ColoredText` body.

### Measurement and rows

`MeasureNaturalWidth` returns the widest logical row measured in cells. It honours explicit breaks and counts affixes and inline padding. It measures from the local origin before automatic wrapping, continuation indentation or alignment padding. Tables use it to allocate columns before calling `Compose` with the assigned widths. Both operations use the same terminal-cell measurement policy, with [Wcwidth for .NET](https://github.com/spectreconsole/wcwidth) as the chosen candidate. Verify its grapheme and emoji widths in target terminals during implementation.

`availableWidth` is the width of the local area. A known zero produces zero rows. The caller supplies concrete alignment and the preferred continuation indentation. The compositor may reduce generated indentation where the width requires it. Alignment applies after the cuts. See [[docs/presentation/text-and-layout|Text and layout]] for automatic wrapping, whitespace, affix placement and narrow-width rules.

`Column` is zero-based relative to the local area. `CellWidth` is the measured width of the fragment; `UsedWidth` is the final occupied column plus one, including preceding gaps. Contiguous text with the same resolved style can share a fragment. Preserve meaningful spaces in the laid-out result. A required empty row has an empty fragment list and zero used width. Row count gives the height. The renderer uses the same rows, columns and widths without choosing cuts again.

### Block composition

Tables allocate their columns using the policy in [[docs/presentation/components/table|Table]]. Trees choose full, compact or linear placement and supply continuation geometry as specified in [[docs/presentation/components/tree|Tree]]. Vertical composition places blocks in order and collapses automatic requests by maximum at each boundary. An explicit `BlankLine` contributes its own row. These block decisions supply inputs to line composition and place its output.

## Example

A `Warning` with the body `Build failed` uses eight cells and a preferred continuation indentation of two. The first row contains `!` at column 0 and `Build` at column 2 and uses seven cells. The second row contains `failed` at column 2 and uses eight cells. `!` has the resolved warning style and the body retains its text style.

```text
! Build
  failed
```
