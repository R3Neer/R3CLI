---
type: question
---

# Writing structured results from shell adapters

## Question

What should a PowerShell or Nushell consumer call to emit a validated result directly from host values?

## Context

C# uses `ResultJson.Encode` and Python uses `encode_result` to validate and write portable results. The shell facades validate and project result envelopes. Shell consumers such as Dropcheck still author some tagged values and envelopes explicitly.

## Alternatives

- Document result authoring with explicit envelopes and the existing validation entry points.
- Offer an encode operation that takes host values and writes a validated result document.
- Support an explicit schema for collections that benefit from declaring shared semantic types once.

## Resolution criterion

Emit the same size, checksum and version from each shell through its public API. The C# and Python encoders provide reference results. The consumer expresses the logical types and the output preserves exact values and fits the existing result contract.

## Affected documents

- [[docs/integration/structured-results]]
- [[docs/integration/semantic-values]]
- [[docs/integration/adapters/README]]
