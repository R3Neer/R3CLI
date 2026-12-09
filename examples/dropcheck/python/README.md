# Dropcheck for Python

Use Python 3.11 or newer and the repository's pinned .NET SDK for the launcher. The application imports the public `r3_cli.presentation` adapter. A staged bundle supplies the wheel and bridge for a manual run.

## Run from the repository

```text
python -B examples/dropcheck/acceptance/run.py --language python --demo
python -B examples/dropcheck/acceptance/run.py --language python --terminal
```

The first command opens the interactive demo. On Windows, the second includes the terminal acceptance check.

## Run with a staged bundle

From the repository root in PowerShell, set `$bundle` to the root of your staged package and `$deliveries` to a new directory for the fixtures. Install the wheel into the Python environment you use for the example.

```powershell
$wheel = Get-ChildItem (Join-Path $bundle 'python') -Filter 'r3_cli-*.whl'
python -m pip install $wheel.FullName
$env:R3CLI_BRIDGE = Join-Path $bundle 'bin/R3Cli.Bridge.dll'
$env:R3CLI_DOTNET = (Get-Command dotnet).Source
python -B examples/dropcheck/acceptance/fixtures.py $deliveries
python -B examples/dropcheck/python/dropcheck.py inspect (Join-Path $deliveries 'valid/manifest.json')
python -B examples/dropcheck/python/dropcheck.py verify (Join-Path $deliveries 'paced/manifest.json') --pace-ms 140
python -B examples/dropcheck/python/dropcheck.py verify (Join-Path $deliveries 'issues/manifest.json') --format data
python -B examples/dropcheck/python/dropcheck.py help verify options examples
```

The human report is written to stderr. Data and presentation modes put a single JSON document on stdout. Set `R3CLI_CONFIG` to supply a custom R3CLI output configuration.

## Structure

`delivery.py` owns manifest validation and filesystem checks. `presentation.py` builds reports, progress, help and tagged structured results. `dropcheck.py` owns command dispatch and exit status.

Dropcheck mounts the verification stages once. The file-check stage publishes the final count and outcome together through its `TaskHandle`. The current-file view has its own handle. A `View.bind` updates the bar, percentage, elapsed time and read rate together when the application assigns its latest progress to `State.value`. The directory tree captures node fields through its public API. The presentation export carries the display hierarchy, while the separate structured result carries exact file data. The application passes native and semantic values to `encode_result`, which validates and writes the portable envelope. It uses `OutputConfiguration.from_environment()` to select the optional TOML. If the manifest cannot be read, Dropcheck marks the read stage as failed and shows the diagnostic.

The [common acceptance runner](../README.md#acceptance) installs the wheel from a local wheelhouse and tests the command in isolation.
