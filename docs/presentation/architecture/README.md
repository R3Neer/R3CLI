---
type: index
---

# Presentation architecture

Component construction captures the authored data. The output session mounts those descriptions and coordinates refresh. The renderer measures the current snapshot and writes it through the selected destination.

## Contents

- [[docs/presentation/architecture/model-and-construction|Model and construction]] covers validation and captured data.
- [[docs/presentation/architecture/presentation-context|Presentation context]] covers session settings, pass dimensions and terminal ownership.
- [[docs/presentation/architecture/measurement-and-composition|Measurement and composition]] covers inline wrapping and block geometry.
- [[docs/presentation/architecture/static-rendering|Static rendering]] covers styled and plain row emission.
- [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]] covers placement identity, group lifetime and editable terminal rows.
- [[docs/presentation/architecture/motion-and-refresh|Motion and refresh]] covers frame selection and scheduling.
- [[docs/presentation/architecture/bound-content|State and bound content]] covers state-driven snapshots and subscriptions.
- [[docs/presentation/architecture/spectre-console|Spectre.Console integration]] describes the renderer and detection dependency.

## Reading guide

Read [[docs/presentation/composition|Composition]] for the public authoring model and [[docs/presentation/output/README|Output]] for sessions and handles. Follow the architecture pages from construction to drawing when tracing a render pass. [[docs/integration/presentation-implementation|Presentation implementation and verification]] lists the runtime checks. The [[docs/command-system/README|Command System]] specifies how command metadata and execution will use the presentation layer.
