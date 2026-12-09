---
type: question
---

# Starting an installed adapter

## Question

How should a consumer find and start the installed R3CLI components with minimal host-specific setup?

## Context

The [[docs/integration/local-artifacts|local artifact guide]] documents a staged bundle, explicit setup per host and a clean, offline verification procedure. Nushell loads the registered plugin and opens a session on the first show. The deployment decision here concerns the supported first-use experience for installed consumers, including how an installed adapter discovers the bridge, the compatible runtime and, for Nushell, the plugin and factory module.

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
