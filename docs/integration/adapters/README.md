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
- [[docs/integration/adapters/python/session-v2|Python session v2]]
- [[docs/integration/adapter-session|PowerShell and Nushell session v1]]
- [[docs/integration/adapter-references|Component references]]
- [[docs/integration/structured-results|Structured results]]
- [[docs/integration/local-artifacts|Local presentation artifacts]]

## Reading guide

Adapters send presentation requests to the shared renderer and produce structured results separately. PowerShell and Nushell use the v1 bridge, with messages on subprocess stdin and stdout and human output on stderr. Python uses v2, with messages on an authenticated local connection and either inherited standard channel available for human output.
