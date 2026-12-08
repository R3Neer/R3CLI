---
type: concept
---

# Nushell presentation adapter

## Responsibilities

The Nushell plugin owns the bridge connection and tracks its open session across commands. Nushell values represent component inputs and root handles. The bridge renders presentation on inherited stderr.

## Rules

Use the plugin apphost named nu_plugin_r3cli. The initial target is Nushell 0.117. The plugin launches the bridge next to its executable or uses the path specified by R3CLI_BRIDGE. DLL launches respect R3CLI_DOTNET. R3CLI_CONFIG optionally points to the host's TOML file.

The first r3cli show opens a session. Further Show, Update, Close and Remove calls reuse it. Closing a view freezes its group. The open session disables plugin idle collection until shutdown. The plugin closes the bridge when Nushell ends the plugin connection.

The registry used for a test launch can be selected explicitly with the Nushell command-line option --plugin-config. Registration commands affect the registry selected by that launch.

## Example

```nu
let view = ({kind: warning, body: {kind: text, text: 'Checking files'}} | r3cli show)
'Checks complete' | r3cli update $view | ignore
r3cli close $view
```

See [[docs/integration/adapter-session|Adapter session protocol]]. The plugin transport follows the [Nushell plugin protocol](https://www.nushell.sh/contributor-book/plugin_protocol_reference.html).
