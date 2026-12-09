---
type: question
---

# Reusable inline composition

## Question

Should R3CLI expose an `Inline` component for grouping pieces that must remain usable in an inline position?

## Context

`Line` composes inline content into a block that controls its alignment. Tables, inline flows and syntax components can also need several inline pieces in a single position. A host collection works when the receiving API already accepts several items.

## Alternatives

- Use the existing variadic constructors and collection overloads. A caller can reuse a sequence whenever the receiving API accepts one.
- Add an `Inline` component with an ordered sequence of pieces. Consumers can reuse the result in any position that accepts general inline content.

## Recommendation

Add `Inline` as a sealed component with the following proposed C# contract.

```csharp
public sealed class Inline : IInlineContent
{
    public Inline(params IEnumerable<InlineInput> items);
    public Inline(IEnumerable<IInlineContent> items);
    public IReadOnlyList<IInlineContent> Items { get; }
    public ComponentDescription ToDescription();
}
```

```csharp
var file = new Inline("demo.jar ", new Subtext("(from cache)"));

new Line("Selected: ", file).Show();

var table = new Table(new[] { "File" }, new Row(file));
table.Show();
```

The constructor captures the sequence in order. Strings become `Text`. Reject null inputs, default union values and block components. Accept an empty group as zero inline content. A group can contain other groups. It adds zero spacing of its own.

An `Inline` group participates in the surrounding line or cell. Each piece keeps its own styling, bindings and layout rules. The group introduces zero margin, owns zero colour tokens and supplies no independent alignment or keep-together policy. The surrounding flow calculates width and wrapping across the group. In particular, a tab leader uses the same preceding width it would see if the pieces were passed directly to the surrounding flow.

The proposed presentation description has kind `inline` and an ordered `items` array of inline descriptions. The array can recursively contain `inline` items. Exports capture current binding values. A mounted group uses the containing view's binding lifetime. Host APIs would use the native constructors and naming conventions already used for `Line`.

Keep the narrower `IMessageBody` contract for symbol messages. Extending it to composite bodies requires deciding which inline children can inherit the symbol colour and participate in its wrap rules.

## Resolution criterion

Accept the component name, construction contract and treatment of message bodies. Check that the accepted design covers nested groups, use in cells, wrapping through group boundaries, binding refresh and presentation export. Add the canonical component page and versioned schema definition when the contract is accepted.

## Affected documents

- [[docs/presentation/components/line|Line]]
- [[docs/presentation/components/table|Table]]
- [[docs/presentation/components/warning|Warning]]
- [[docs/presentation/text-and-layout|Text and layout]]
- [[docs/presentation/component-json|Component JSON representation]]
- [[docs/structure|Presentation structure]]
