---
type: concept
---

# Output configuration in Nushell

## Responsibilities

An application captures its presentation preferences in Nushell and supplies them when opening the rendering session. The C# backend validates the shared [[docs/configuration/toml|TOML configuration]].

## API contract

```text
r3cli output-configuration [--path <string> | --from-environment] [--terminal-background <string>] -> record
r3cli start-session [--configuration <record>] [--output <string> | --output-file <string>] -> nothing
r3cli stop-session -> nothing
```

## Rules

Omit the path options for default preferences. `--from-environment` reads `R3CLI_CONFIG` from the calling Nushell environment. Unset or blank values select the defaults. Relative configuration paths resolve against the caller's current directory. The background hint accepts `#RRGGBB` and guides automatic theme selection when no theme is explicitly configured.

Opening the session validates the TOML and reports an error for an invalid or unreadable file. Supply `stdout` or `stderr` to choose an inherited channel. Use `--output-file` with an absolute path to create a new file, optionally using `path expand` in Nushell. An implicit session opened by `r3cli show` uses default preferences.

The plugin holds one presentation session at a time. Stop it to release the destination and invalidate its view handles. A failed open leaves the plugin ready to open another session. Native state handles remain available until released or until the plugin shuts down. Structured results and presentation JSON exports work independently of the session preferences.

## Example

```nu
use ./nushell/r3cli/presentation.nu *

let preferences = (r3cli output-configuration --terminal-background '#1e1e2e')
r3cli start-session --configuration $preferences
r3cli line 'Report ready.' | r3cli show | ignore
r3cli stop-session
```
