---
type: concept
---

# Nushell presentation adapter

## Responsibilities

The Nushell plugin holds one v2 bridge session across commands. Nushell values represent component inputs and view handles. The bridge renders presentation on the inherited standard channel chosen when the session opens.

## Rules

Use the plugin apphost named nu_plugin_r3cli. The initial target is Nushell 0.117. The plugin launches the bridge next to its executable or uses the path specified by R3CLI_BRIDGE. DLL launches respect R3CLI_DOTNET. R3CLI_CONFIG optionally points to the host's TOML file.

The first `r3cli show` opens the session. Pass `--output stdout` on that call to choose stdout, or omit it to use stderr. The destination stays fixed for the session. Show, Update, Close and Remove reuse the connection. Closing a view freezes its group. The plugin disables idle collection while the session is open and closes the bridge when Nushell ends the plugin connection.

The plugin advertises `LocalSocket` during the Nushell handshake. The shell can then move the plugin's own protocol to a Windows named pipe or Unix-domain socket, leaving stdout available for the bridge to inherit. If Nushell falls back to stdio mode, stderr remains available and an explicit stdout request reports an error. Stdout here is a process output channel. Pipeline values such as a view handle or structured result still travel through the Nushell plugin protocol.

After loading the plugin, import `nushell/r3cli/presentation.nu` for native component factories. A factory returns a composable record. `r3cli to-json` exports the visual component. Pipe native values into `r3cli to-json-result` to author a structured result, or pipe a captured Table or Tree into `r3cli to-json-table-result` or `r3cli to-json-tree-result` to export its original data. Each writer accepts an inline `--schema`. Supply `--schema-id` together with the inline schema to validate locally and emit its identifier. `r3cli from-json-result` validates and decodes that document. Its `--schemas` record maps known identifiers to definitions.

Filesizes, durations, dates with supported precision and binary values use native Nushell types. Decimal ratios and rates remain exact text. Semantic versions can be converted in Nushell with `into semver`. Convert a native semver custom value to a string before passing it to the plugin. Use `r3cli semantic-value` to supply an explicit semantic type or `r3cli from-json-result --preserve-types` to keep tagged values when decoding. The exact two-field record with keys `$type` and `value` denotes a tag. To send ordinary data with those exact keys, wrap it in a `record` tag.

The registry used for a test launch can be selected explicitly with the Nushell command-line option --plugin-config. Registration commands affect the registry selected by that launch.

## Example

```nu
use ./nushell/r3cli/presentation.nu *
let view = (r3cli warning 'Checking files' | r3cli show)
'Checks complete' | r3cli update $view | ignore
r3cli close $view

{files: 2, size: 4kib} | r3cli to-json-result | r3cli from-json-result
```

See [[docs/integration/adapters/python/session-v2|Shared session protocol v2]]. The plugin transport follows the [Nushell plugin protocol](https://www.nushell.sh/contributor-book/plugin_protocol_reference.html).

Read [[docs/integration/adapters/nushell/bindings|State bindings]] for the supported projections and assignment lifecycle. A `r3cli show --task` handle or a mounted stage handle supports `r3cli finish-task`, which publishes the final state and freezes the task in the same operation.

## Component references

- [[docs/integration/adapters/nushell/components/activity-display|Activity Display]]
- [[docs/integration/adapters/nushell/components/activity|Activity]]
- [[docs/integration/adapters/nushell/components/banner|Banner]]
- [[docs/integration/adapters/nushell/components/blank-line|BlankLine]]
- [[docs/integration/adapters/nushell/components/command|Command]]
- [[docs/integration/adapters/nushell/components/diagnostic|Diagnostic]]
- [[docs/integration/adapters/nushell/components/failure|Failure]]
- [[docs/integration/adapters/nushell/components/field|Field]]
- [[docs/integration/adapters/nushell/components/help|Help]]
- [[docs/integration/adapters/nushell/components/info|Info]]
- [[docs/integration/adapters/nushell/components/line|Line]]
- [[docs/integration/adapters/nushell/components/literal-block|LiteralBlock]]
- [[docs/integration/adapters/nushell/components/progress-bar|Progress Bar]]
- [[docs/integration/adapters/nushell/components/progress-display|Progress Display]]
- [[docs/integration/adapters/nushell/components/section|Section]]
- [[docs/integration/adapters/nushell/components/separator|Separator]]
- [[docs/integration/adapters/nushell/components/spinner|Spinner]]
- [[docs/integration/adapters/nushell/components/stages-display|Stages Display]]
- [[docs/integration/adapters/nushell/components/subtext|Subtext]]
- [[docs/integration/adapters/nushell/components/success|Success]]
- [[docs/integration/adapters/nushell/components/symbol|Symbol]]
- [[docs/integration/adapters/nushell/components/tab-leader|TabLeader]]
- [[docs/integration/adapters/nushell/components/table|Table]]
- [[docs/integration/adapters/nushell/components/text|Text and ColoredText]]
- [[docs/integration/adapters/nushell/components/title|Title]]
- [[docs/integration/adapters/nushell/components/tree|Tree]]
- [[docs/integration/adapters/nushell/components/view|View]]
- [[docs/integration/adapters/nushell/components/warning|Warning]]
