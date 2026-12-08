---
type: concept
---

# Nushell presentation adapter

## Responsibilities

The Nushell plugin owns the bridge connection and tracks its open session across commands. Nushell values represent component inputs and root handles. The bridge renders presentation on inherited stderr.

## Rules

Use the plugin apphost named nu_plugin_r3cli. The initial target is Nushell 0.117. The plugin launches the bridge next to its executable or uses the path specified by R3CLI_BRIDGE. DLL launches respect R3CLI_DOTNET. R3CLI_CONFIG optionally points to the host's TOML file.

The first r3cli show opens a session. Further Show, Update, Close and Remove calls reuse it. Closing a view freezes its group. The open session disables plugin idle collection until shutdown. The plugin closes the bridge when Nushell ends the plugin connection.

After loading the plugin, import nushell/r3cli/presentation.nu for native component factories. A factory returns a composable record. Use r3cli to-json to export a presentation document. Use r3cli from-json-result to validate JSON and produce Nushell data for pipelines. A local --schemas record can resolve known schema identifiers.

Filesizes, durations, dates with supported precision and binary values use native Nushell types. Decimal ratios and rates remain exact text. Semantic versions cross the plugin boundary as exact text and can be converted in Nushell with into semver. A native semver custom value must be converted to a string before passing it to the plugin.

The registry used for a test launch can be selected explicitly with the Nushell command-line option --plugin-config. Registration commands affect the registry selected by that launch.

## Example

```nu
use ./nushell/r3cli/presentation.nu *
let view = (r3cli warning 'Checking files' | r3cli show)
'Checks complete' | r3cli update $view | ignore
r3cli close $view
```

See [[docs/integration/adapter-session|Adapter session protocol]]. The plugin transport follows the [Nushell plugin protocol](https://www.nushell.sh/contributor-book/plugin_protocol_reference.html).
