---
type: concept
---

# Output configuration in Nushell

## Responsibilities

An application captures its presentation preferences in Nushell and supplies them when opening the rendering session. The C# backend validates the shared [[docs/configuration/toml|TOML configuration]].

## API contract

```text
r3cli output-configuration [--path <string> | --from-environment] [--terminal-background <string>] -> record
r3cli start-session [--configuration <record>] [--output <string> | --output-file <string>] -> record
r3cli stop-session [session: record] -> nothing
```

## Rules

Omit the path options for default preferences. `--from-environment` reads `R3CLI_CONFIG` from the calling Nushell environment. Unset or blank values select the defaults. Relative configuration paths resolve against the caller's current directory. The background hint accepts `#RRGGBB` and guides automatic theme selection when no theme is explicitly configured.

Opening the session validates the TOML and reports an error for an invalid or unreadable file. Supply `stdout` or `stderr` to choose an inherited channel. Use `--output-file` with an absolute path to create a new file, optionally using `path expand` in Nushell. An implicit session opened by `r3cli show` uses default preferences.

Each successful start returns a session handle and makes it the default for subsequent Show and mounted-view commands. Pass their `--session` flag to select an earlier session explicitly. Update, Close, Remove and Finish Task use the session carried by their view handle.

Stop a specific session by passing its handle as an argument or through the pipeline. Omitting the handle stops the current session. Stopping a session releases its destination and invalidates only its view handles. The most recently opened session that remains live becomes the default when the current one stops. A failed open preserves active sessions and their selection. Use distinct destinations for views that need independent repainting.

Native state handles remain available until released or until the plugin shuts down. Structured results and presentation JSON exports work independently of the session preferences.

## Example

```nu
use ./nushell/r3cli/presentation.nu *

let preferences = (r3cli output-configuration --terminal-background '#1e1e2e')
let terminal = (r3cli start-session --configuration $preferences)
let report = ('Checking files' | r3cli show)
let scratch = (mktemp --directory --tmpdir 'r3cli-report.XXXXXXXX')
let capture = (r3cli start-session --output-file ($scratch | path join 'report.txt'))
'Captured separately' | r3cli show --session $capture | ignore
'Checked files' | r3cli update $report | ignore
r3cli stop-session $capture
'Report ready.' | r3cli update $report | ignore
r3cli stop-session $terminal
```
