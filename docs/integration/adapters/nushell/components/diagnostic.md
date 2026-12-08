---
type: concept
---

# Diagnostic in Nushell

Present a coded condition with optional context and recovery. See [[docs/presentation/components/diagnostic|Diagnostic in C#]] for the shared behavior and JSON representation.

## Responsibilities

`r3cli diagnostic` captures a level, code, message and optional detail and recovery inputs.

## API contract

```text
r3cli diagnostic <level: string> <code: string> <message: string> [--details <string>] [--recovery <any>] -> record
```

## Rules

Levels are `info`, `success`, `warning` and `error`. Recovery accepts a string or an inline component such as Command. The code names the condition and can be used by the calling application. Showing a diagnostic leaves exit status to that application.

## Example

Load the plugin and import the factories as shown in the [[docs/integration/adapters/nushell/README|Nushell adapter guide]].

```nu
let recovery = (r3cli command 'tool config set root ./workspace')
let view = (r3cli diagnostic error Project.RootNotFound 'The workspace does not exist' --details 'Check the project configuration.' --recovery $recovery | r3cli show)
r3cli close $view
```

The output includes the condition identifier, the extra detail and the recovery invocation.
