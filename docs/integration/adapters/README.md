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
- [[docs/integration/adapter-session|Session protocol]]
- [[docs/integration/adapter-references|Component references]]
- [[docs/integration/structured-results|Structured results]]
- [[docs/integration/local-artifacts|Local presentation artifacts]]

## Reading guide

Use the session protocol for human presentation and Structured results for programmatic output. The bridge keeps protocol and result JSON on stdout and human output on stderr.
