# Dropcheck for Python

Use Python 3.11 or newer and a staged R3CLI bundle. The application imports the public `r3_cli.presentation` adapter and starts its bridge only for presentation and result validation.

## Install and run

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

Python's adapter updates root handles explicitly. The directory tree captures node fields through its public API. The presentation export carries the display hierarchy, while the separate structured result carries exact file data. The structured result is validated and projected through `decode_result` before writing its original portable envelope.

The [common acceptance runner](../README.md#acceptance) installs the wheel from a local wheelhouse and tests the command in isolation.
