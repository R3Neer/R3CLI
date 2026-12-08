---
type: concept
---

# Text and layout

All Presentation Components share a terminal-cell layout policy. The human presentation never rewrites the original domain values.

## Responsibilities

Define shared human-presentation behavior for logical line breaks, graphemes, terminal-cell widths, controls and spacing. Component documents specialize these rules; adapters retain original data separately.

## Rules

### Text contract

| Content | Explicit line breaks |
|---|---|
| Text, Subtext, ColoredText, LiteralBlock | Allowed |
| Table cells | Allowed through supported inline content |
| Line | Preserves ordered inline content, including permitted breaks |
| Title, headers, labels, codes, Command, Field values | Rejected; one logical line |
| Symbol | Rejected; stricter printable-pattern validation |

Logical line breaks and physical wrapping are different. A single-line label may wrap when the terminal is narrow. LF and CRLF are equivalent presentation breaks; preserve stored content and explicit internal empty lines. Empty Text does not itself force an empty block line. BlankLine is block-only and cannot be passed to Line.

### Unicode and controls

Reject malformed Unicode. Segment extended grapheme clusters and measure terminal cells, never UTF-16 length. Do not split graphemes or destroy legitimate emoji/joiner sequences.

Text, Subtext, ColoredText and LiteralBlock never interpret embedded ANSI. Unsupported controls and bidi controls render as visible escapes, such as \\u001B. Admitted line breaks keep their layout function. LiteralBlock tabs expand to four-cell stops relative to its content origin; outside it a tab is visible as \\t. Structural single-line fields and Symbol reject controls. There is no raw-terminal escape hatch.

Cell width depends on a supported terminal profile, and valid Unicode is not a guarantee that every font draws connected or identically sized glyphs. Real-terminal verification is required at implementation time.

### Theme and background scope

Colours resolve through [[docs/configuration/built-in-themes|Built-in themes]] and explicit token overrides. General backgrounds are preserved unless output.background explicitly requests a theme fill over the owned region. A theme's reference background is selection metadata, not a mandatory painted surface. LiteralBlock owns its local rectangle. Colour-disabled and structured output receive no coloured fills or background queries. Automatic detection uses the terminal's reported base RGB, not a screenshot or transparency-composited pixel average.

### Wrapping and narrow output

Apply automatic wrapping at the available cell width. Prefer natural break opportunities and move the next whole span up to the next natural break to a new row when it fits there. Style boundaries do not create break opportunities. If a soft break uses a run of ordinary spaces between pieces of text, consume the first U+0020 and preserve the remaining spaces at the start of the continuation. Preserve explicit line breaks, intentional indentation and literal block content according to their own rules. Generated padding follows its owner.

Reduce generated decoration, indentation and padding at narrow widths. Release a prefix preference if its protected beginning cannot fit in a full row. If a span still exceeds a full row, cut between complete graphemes. A delimiter moves whole to a new row if it fits there and can fold at grapheme boundaries if it is itself too wide. A grapheme wider than a full row gets a visible escaped representation that can itself wrap. Avoid silent truncation and implicit ellipses.

### Prefixes and delimiters

The owner of a prefix, body and optional suffix declares its structure through the internal affix contract. Prefer to keep a prefix with the beginning of the body's first span up to a natural break. Respect explicit breaks even inside a group. For short syntax pieces that prefer a whole placement, try the remainder of the current row and then a full fresh row. If neither fits, compose the body normally. Place the suffix in the space left by the completed body or on the next row. Earlier cuts stay fixed. Nested groups use the same rules in the same flow, so closing delimiters may land on separate rows.

For a specimen with opening and closing angle brackets, at four cells `<abc>` becomes `<abc` followed by `>`. At three cells `<a bc>` becomes `<a` followed by `bc>`. At two cells it becomes `<a`, `bc`, `>`. These examples illustrate the generic affix rules.

### Width fallbacks

A known zero width emits no presentation. An unknown width uses a reference of 80 cells.

| Component | Width fallback |
|---|---|
| Messages | Wrap continuations under the body where possible |
| Section | Reduce indentation |
| Separator | Emit only whole fitting graphemes |
| LiteralBlock | Reduce padding, then wrap its interior |
| Table | Wrap cells; use labelled vertical records when column minimums do not fit |
| Tree | Compact indentation/connectors; use linear traversal when branch plus content cannot fit |

Table minimum column width is min(natural width, 8 cells); include intercolumn gaps in the fit check. A fallback changes human layout, never row values or hierarchy.

### Spacing

Automatic outer spacing adds one empty line before and after a complete multiline human response when multiline-spacing is enabled. It does not apply independently to every child or update. It never decorates structured values.

| Complete block | Lower margin before following content |
|---|---|
| LiteralBlock, Table, Tree, Diagnostic, Banner, Section, whole progress group | One empty line |
| Text, Subtext, ColoredText, Command, Line, Field, ordinary/coloured messages | None |
| Title, Separator | None independently; enclosing composition decides |
| Tree nodes and individual stages | None inside the group |

Section and HelpSection request one empty line before every subsection heading, even when that subsection is the first child after the parent heading and rule. Keep each heading adjacent to its own rule. After a complete section or subsection, separate the next block by one empty line.

Adjacent and nested automatic requests collapse by maximum, not addition. A subsection lower gap and the next subsection upper gap share one empty line; a parent and its final subsection share the same lower gap. Materialize a lower margin only at a boundary with following content. Coordinate complete-response spacing with those requests. BlankLine is explicit additional content. View updates do not accumulate margins. Stable output does not surround every progress event with blanks.

### Continuous rules and branches

Section root with nested sections uses ═; level two and a flat root use ─; level three and deeper use -. Standalone Separator defaults to ─. No empty line separates a title from its rule. Banner independently defaults to =.

Tree uses one consistent light box-drawing family: │, ─, ├ and └. Each normal level occupies four cells; retain ancestor continuations on wrapped node lines. Unicode/ASCII selection changes characters without changing the underlying structure.

## Text alignment

A standalone Text, Subtext, or ColoredText and a complete Line use `presentation.text.alignment`, which defaults to `left`. A local `With(Alignment.Center)` or other valid choice takes precedence. An inline child participates in its containing flow and the container governs alignment. Left, center, right and justify are valid for text. Tables resolve their own independent alignment rules.

Apply alignment after cutting. Justification distributes extra cells between eligible word gaps on intermediate rows created by automatic wrapping. Keep the final row of each logical line left-aligned. Rows without eligible gaps stay left-aligned. Exclude literal spacing, structural indentation and TabLeader fill from justification.

## Alignment padding

[[docs/presentation/components/tab-leader|TabLeader]] measures the complete preceding logical prefix in cells, excluding structural indentation. It fills to a target using spaces or whole fitting pattern graphemes, then fills leftover cells with spaces. Reaching or exceeding the target adds at least one ordinary space. Padding, including trailing spaces, is retained; only Separator uses generated-rule trailing-space trimming. A TabLeader can be inline inside Line or supplied as the separator of Field.

## Configuration boundary

[[docs/configuration/toml|TOML]] owns text alignment defaults, colour, character and motion preferences, and complete-response spacing. There are no per-component margin, indentation, bar-width, padding or frame-cadence settings in the initial schema.

## Example

```csharp
Output.Show(
    new Line("Name: ", new Subtext("demo")),
    new BlankLine(),
    new LiteralBlock("Name    Status\ndemo    ready"));
```

The first argument joins two inline pieces. The shared contracts and row positions are specified in [[docs/presentation/architecture/measurement-and-composition|Measurement and composition]]. BlankLine is a separate block, never an item in Line. The literal block retains its explicit line break, shares one background rectangle and requests a lower margin only if later content follows.
