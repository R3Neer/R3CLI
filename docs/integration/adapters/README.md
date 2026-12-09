---
type: index
---

# Language adapters

The C# API is available directly to .NET consumers. The other language APIs send versioned presentation inputs to the C# backend and project structured results into native values.

## Contents

- [[docs/integration/adapters/python/README|Python]]
- [[docs/integration/adapters/powershell/README|PowerShell]]
- [[docs/integration/adapters/nushell/README|Nushell]]

- [[docs/integration/adapter-boundaries|Adapter boundaries]]
- [[docs/integration/adapters/python/session-v2|Shared session protocol v2]]
- [[docs/integration/adapter-references|Component references]]
- [[docs/integration/structured-results|Structured results]]
- [[docs/integration/local-artifacts|Local presentation artifacts]]

## Reading guide

Adapters send presentation requests to the shared renderer and produce structured results separately. Python, PowerShell and Nushell use the v2 bridge over an authenticated local connection. The Nushell plugin negotiates a separate local socket with the shell to make inherited stdout available for human output.
