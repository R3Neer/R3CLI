---
type: question
---

# Starting an installed adapter

## Question

How should a consumer find and start the installed R3CLI components with minimal host-specific setup?

## Context

Dropcheck exercises a staged bundle. Python and PowerShell must locate the bridge and its runtime. A Nushell launch also loads the plugin and imports the presentation module. Once loaded, Nushell already opens the bridge session on the first show and reuses it across operations. The work concerns installation and resolution before that first call.

## Alternatives

- Keep explicit paths and consolidate the instructions for isolated and installed runs.
- Provide conventional bundle and runtime discovery with explicit paths available as overrides.
- Provide a host-specific setup entry point that installs or locates the adapter pieces together.

## Resolution criterion

Run an installed consumer from a clean environment with one documented setup path per host. Retain the ability to select an isolated bundle and, for Nushell, to use a temporary plugin registry.

## Affected documents

- [[docs/integration/local-artifacts]]
- [[docs/integration/adapters/README]]
- [[docs/integration/adapters/nushell/README]]
