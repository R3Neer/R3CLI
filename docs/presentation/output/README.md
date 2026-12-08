---
type: index
---

# Output

Output is the public boundary between Presentation Components and a destination selected as a standard process channel or supplied as a .NET TextWriter. Construction does not print. Output owns placement and delegates rendering to an internal session using Spectre.Console.

## Contents

- [[docs/presentation/output/sessions-and-handles|Sessions and handles]] owns the facade contract, default-context selection, scope disposal and ViewHandle lifetime.
- [[docs/presentation/output/capabilities|Capabilities and stable output]] owns destination detection, preferences and noninteractive behavior.
- [[docs/presentation/component-json|Component JSON representation]] defines the scope-free composition export.
- [[docs/presentation/architecture/bound-content|State and bound content]] defines state-driven updates and subscription lifetime.
- [[docs/presentation/architecture/presentation-context|Presentation context]] defines session settings, dimensions per pass and effective rewrite and animation permissions.
- [[docs/presentation/architecture/spectre-console|Spectre.Console integration]] owns the rendering dependency and the boundary of delegation.

## Reading guide

Start with Sessions and handles before using Show or live regions. Read Capabilities before routing human output to stdout, stderr, a file or a custom writer. Component examples assume an enclosing host-established scope unless they create one explicitly. The command executor or adapter establishes that scope for normal application usage; the presentation API also works without the Command System.

Use StandardChannel.Stdout or StandardChannel.Stderr to select the actual process stream. Pass a TextWriter such as StreamWriter or StringWriter for an explicitly supplied stable destination. The caller retains ownership of a supplied writer. See [[docs/integration/output-destinations|Output destinations]] for routing and verification. See [[docs/presentation/architecture/README|Presentation architecture]] for the internal design order.
