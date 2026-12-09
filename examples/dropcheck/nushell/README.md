# Dropcheck in Nushell

Dropcheck uses Nushell 0.117 and the packaged R3CLI Nushell module and plugin. See the [common contract](../README.md) for the manifest, commands and exit codes.

Set the bundle and source paths from a Nushell prompt. These examples launch a fresh process, load the packaged plugin by its absolute path and use a temporary registry path. Registration in a personal plugin registry is unnecessary.

```nu
let bundle = ('C:/path to/presentation bundle' | path expand)
let entry = ('examples/dropcheck/nushell/dropcheck.nu' | path expand)
let plugin = ($bundle | path join bin (if $nu.os-info.name == windows { 'nu_plugin_r3cli.exe' } else { 'nu_plugin_r3cli' }))
let temp = (mktemp --directory --tmpdir 'dropcheck-plugins.XXXXXXXX')
let registry = ($temp | path join plugins.msgpackz)

with-env {NU_LIB_DIRS: ($bundle | path join nushell r3cli)} {
    ^nu --no-config-file --plugin-config $registry --plugins $plugin $entry inspect 'Field report/manifest.json'
    ^nu --no-config-file --plugin-config $registry --plugins $plugin $entry verify 'Field report/manifest.json' --compact --pace-ms 100
    ^nu --no-config-file --plugin-config $registry --plugins $plugin $entry help verify usage examples
}
```

If .NET is installed outside PATH, set `R3CLI_DOTNET` to the dotnet executable for the child process. The plugin finds the bridge beside its apphost. For a human `inspect` or `verify`, Dropcheck reads `R3CLI_CONFIG` through the public output configuration API and opens a session with the selected preferences. It resolves relative paths from the working directory. An invalid or unreadable TOML reports `Dropcheck.InvalidArguments` on stderr and exits with status 2. JSON exports are independent of this preference.

The app reads and verifies the manifest in `domain.nu`. `terminal.nu` uses the public factories to build the report and its help pages. It publishes the current path, elapsed time, read rate and progress to a state observed by the live detail view. It finishes each stage through its task handle. The final count and outcome of the file check are published together, and the live detail view is removed before the report. Each tree node keeps the original named fields alongside its visible line. The app writes machine results through `r3cli to-json-result`, and its live progress snapshots use `r3cli task-progress`.

Use `--format data` for the validated structured result or `--format presentation` for the versioned report description. Both are machine-readable JSON on stdout. Human presentation goes to stderr by default. Set `DROPCHECK_HUMAN_OUTPUT=stdout` to use stdout for human inspection or verification. The Windows acceptance runner's `--terminal` option exercises stdout in ConPTY with stderr redirected, both for a successful delivery and for one with a missing file.
