---
type: question
---

# State binding in Nushell

## Question

How should Nushell authors publish application state so mounted presentation components refresh through the v2 session?

## Context

The Python and PowerShell adapters own their public state and callback APIs. Both send rendered updates to the bridge. Nushell uses explicit updates to root and mounted handles over the [[docs/integration/adapters/python/session-v2|v2 session protocol]]. The same protocol defines the binding lifetime for a future Nushell state API.

## Alternatives

- Keep explicit updates and document a progress loop using the Nushell facade.
- Offer an adapter-managed state value and an explicit assignment command. Nushell authors provide native closures that produce components.
- Support selected declarative bindings whose inputs and lifetime are owned by the plugin.

## Resolution criterion

Choose the public state and callback model. Verify that a mounted progress view refreshes when its state is published and stops refreshing on close or removal. Check that the implicit session can reuse the same binding across Nushell commands.

## Affected documents

- [[docs/integration/adapters/nushell/README|Nushell adapter]]
- [[docs/integration/adapters/nushell/components/view|View in Nushell]]
- [[docs/integration/adapters/python/session-v2|Session protocol v2]]
