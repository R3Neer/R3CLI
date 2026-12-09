---
type: index
---

# Integration

R3CLI has a shared C# backend and idiomatic language-facing adapters. Integration preserves the distinction between data, presentation and output lifetime.

## Contents

- [[docs/integration/build-baseline|Build baseline]] defines the pinned compiler and runtime baseline.
- [[docs/integration/local-artifacts|Local presentation artifacts]] describes build artifacts and local setup.
- [[docs/integration/output-destinations|Output destinations]] defines process-channel binding, supplied writers and destination verification.
- [[docs/integration/adapter-boundaries|Adapter boundaries]] defines responsibilities and scope for consuming components.
- [[docs/integration/structured-results|Structured results]] defines portable values, result metadata and the versioned JSON envelope.
- [[docs/integration/semantic-values|Semantic values]] defines C# value contracts, default presentation and native projections.
- [[docs/integration/component-input|Component input]] defines construction input and presentation replay.
- [[docs/integration/adapter-session|Adapter session protocol]] defines the bridge messages and Nushell's implicit session.
- [[docs/integration/adapter-references|Adapter component references]] defines companion documentation for each language.
- [[docs/integration/adapters/README|Language adapters]] links the language-facing guides.
- [[docs/integration/presentation-implementation|Presentation implementation and verification]] describes the available backend and facade contracts and the commands that exercise them.

## Reading guide

Read Adapter boundaries alongside the component whose values or callbacks an adapter exposes. Backend deployment is addressed in [[docs/questions/native-aot-or-jit|Native AOT or JIT]]. The [[docs/integration/adapter-session|session protocol]] defines the common bridge. Reusable adapter specializations remain a separate [[docs/questions/adapter-derivation|derivation decision]].
