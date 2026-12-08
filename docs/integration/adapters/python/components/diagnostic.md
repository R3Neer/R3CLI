---
type: concept
---

# Diagnostic in Python

Display a diagnostic with a stable code and optional recovery. See [[docs/presentation/components/diagnostic|Diagnostic]] for the C# contract and versioned JSON definition.

## Responsibilities

Present a stable code and optional detail or recovery with the selected severity.

## API contract

```text
Diagnostic(level, code, message, details=None, recovery=None)
DiagnosticLevel: info, success, warning, error
```

## Rules

The level is a DiagnosticLevel or its string value. Recovery accepts a string or another inline component. The component shows the diagnostic; command routing and automatic exception conversion are outside this adapter.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Command, Diagnostic, Session

with Session():
    Diagnostic('error', 'Project.RootNotFound', 'Project root is missing.',
               recovery=Command('modpack project list')).show()
```

The output includes the diagnostic code and the suggested command.
