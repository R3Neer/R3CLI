---
type: index
---

# Presentation architecture

The presentation backend fulfills the accepted component and output contracts independently of the Command System. This folder owns internal responsibilities and dependency choices; component reference pages own public authoring contracts. These documents specify design, not implemented runtime behavior.

## Contents

- [[docs/presentation/architecture/model-and-construction|Model and construction]] defines the accepted phase 1 capture model and internal contracts.
- [[docs/presentation/architecture/presentation-context|Presentation context]] defines the accepted phase 2 contracts for session settings, dimensions per pass and effective output permissions.
- [[docs/presentation/architecture/measurement-and-composition|Measurement and composition]] defines the accepted phase 3 line composer and block layout boundaries.
- [[docs/presentation/architecture/static-rendering|Static rendering]] defines how finalized rows are emitted to styled and plain destinations.
- [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]] defines placement identity, group lifetime and ownership of editable terminal rows.
- [[docs/presentation/architecture/motion-and-refresh|Motion and refresh]] defines elapsed-time frame selection, shared scheduling and cancellation.
- [[docs/presentation/architecture/bound-content|State and bound content]] defines state-driven snapshots and subscription lifetime.
- [[docs/presentation/architecture/spectre-console|Spectre.Console integration]] defines the accepted rendering/detection dependency and delegation limits.
- [[docs/presentation/output/README|Output]] defines the public boundary, session lifetime, capabilities and handles.
- [[docs/presentation/composition|Composition]] defines the current description model and original-value retention.
- [[docs/presentation/text-and-layout|Text and layout]] defines the shared observable layout guarantees.

## Reading guide

Design in the following order. These are responsibility boundaries to examine, not a declaration of seven new classes or an already completed internal architecture.

| Step | Design responsibility | Evidence to use |
|---|---|---|
| 1 | [[docs/presentation/architecture/model-and-construction|Component construction, data capture and validation]] | Closed design: node-owned captures, CapturedTable and shared normalization; no runtime implementation |
| 2 | [[docs/presentation/architecture/presentation-context|Presentation context]] | Closed design. Settings are fixed for the session, dimensions are captured for each pass and the session controls rewriting and animation. |
| 3 | [[docs/presentation/architecture/measurement-and-composition|Measurement and composition]] | Closed design. Physical rows, affixes, alignment and adaptive block geometry. |
| 4 | [[docs/presentation/architecture/static-rendering|Static rendering]] | Closed design. One Spectre renderable for styled output and a direct TextWriter path for plain output, verified in isolation. |
| 5 | [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]] | Closed design. Session-owned view trees, one coordinated editable region per physical terminal and stable output after ownership loss. |
| 6 | [[docs/presentation/architecture/motion-and-refresh|Motion and refresh]] | Closed design. Monotonic frame selection, one pending wake-up per editable region and serialized refresh. |
| 7 | [[docs/integration/README|Integration]] | Closed design. Output destinations, portable results, semantic values, component input, the adapter session protocol and facade reference structure are defined. |

For each boundary, identify logical responsibilities, define observable contracts and exercise complete scenarios before choosing internal classes. Integration starts with structured stdout and human stderr. Verify independent redirection, preservation of native values across adapter boundaries and stable human output to a file.

Develop the Command System after these presentation boundaries: help, diagnostics and automatic command activity consume presentation without becoming its renderer. Deployment and reusable adapter derivation decisions remain in [[docs/questions/README|Questions]].
