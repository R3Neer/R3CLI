---
type: question
---

# Writing structured results from Nushell

## Question

What should a Nushell consumer call to emit a validated result directly from host values?

## Context

C#, Python and PowerShell provide public result encoders. Nushell validates and projects result envelopes. The Nushell Dropcheck consumer authors the envelope and tagged values explicitly.

## Alternatives

- Document result authoring with explicit envelopes and the existing validation entry points.
- Offer an encode operation that takes host values and writes a validated result document.
- Support an explicit schema for collections that benefit from declaring shared semantic types once.

## Resolution criterion

Emit the same size, checksum and version from Nushell through its public API. The other language encoders provide reference results. The consumer expresses the logical types and the output preserves exact values and fits the existing result contract.

## Affected documents

- [[docs/integration/structured-results]]
- [[docs/integration/semantic-values]]
- [[docs/integration/adapters/README]]
