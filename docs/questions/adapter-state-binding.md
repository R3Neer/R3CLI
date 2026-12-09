---
type: question
---

# State binding in language adapters

## Question

Which binding facade should PowerShell and Nushell expose when they adopt the new session model?

## Context

Dropcheck C# binds a progress view to a State value. The [[docs/integration/adapters/python/session-v2|Python v2 specification]] defines how local callbacks publish rendered values to remote binding slots. Use that lifetime and rendering contract when evaluating the host-language facades.

## Alternatives

- Keep explicit updates for adapters and document idiomatic progress loops.
- Offer an observable value owned by each adapter and refresh the root handle when it changes.
- Consider child handles separately if updating a complete root imposes a measurable cost.

## Resolution criterion

Select the public behavior for each host and verify a retained progress view refreshes on assignment and stops refreshing on close or removal.

## Affected documents

- [[docs/presentation/components/view]]
- [[docs/integration/adapter-boundaries]]
- [[docs/integration/adapter-session]]
