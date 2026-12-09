# Dropcheck in C#

Use the .NET 11 SDK pinned by the repository. From the repository root, `python -B examples/dropcheck/acceptance/run.py --language csharp --demo` builds the local bundle and runs the example. See the [common acceptance runner](../README.md#acceptance) for its test options.

## Run with a staged bundle

This executable restores the R3CLI package from a local bundle and uses the public C# API.

From the repository root in PowerShell, set the bundle folder and a feed containing the NuGet dependencies. Use a fresh cache when rebuilding bundles with the same version. The dependency feed should contain only the dependencies, since the current R3Cli package comes from the bundle.

```powershell
$bundle = 'D:/path/to/presentation bundle'
$feed = 'D:/path/to/nuget-feed'
$project = 'examples/dropcheck/csharp/Dropcheck.csproj'
$cache = Join-Path ([IO.Path]::GetTempPath()) "dropcheck-nuget-$([guid]::NewGuid())"

dotnet restore $project --packages $cache --source "$bundle/dotnet" --source $feed -p:NuGetAudit=false
dotnet build $project --no-restore -c Release
```

Generate sample deliveries in a new temporary directory. Invoke the built executable through dotnet to keep its stdout and exit code directly available to scripts.

```powershell
$fixtures = Join-Path ([IO.Path]::GetTempPath()) "dropcheck-$([guid]::NewGuid())"
python -B examples/dropcheck/acceptance/fixtures.py $fixtures
$app = 'examples/dropcheck/csharp/bin/Release/net11.0/Dropcheck.dll'

dotnet $app inspect "$fixtures/valid/manifest.json" --format data
dotnet $app verify "$fixtures/paced/manifest.json" --pace-ms 180
dotnet $app verify "$fixtures/issues/manifest.json" --compact
dotnet $app help verify options examples
dotnet $app explain File.HashMismatch
```

For human presentation, Dropcheck uses `OutputConfiguration.FromEnvironment()` to load the optional TOML selected by `R3CLI_CONFIG`. If loading fails, Dropcheck reports the error using the default presentation preferences. The data and presentation formats are deterministic documents. Redirected stdout writes them as UTF-8.

The delivery logic uses .NET request types, JSON and a streaming SHA-256 calculation. The presentation uses typed table cells, a source-projected tree, typed stage handles and a progress view bound to `State<T>`. The file-check stage publishes the final count and outcome together through `TaskHandle`. The data mode uses `ResultJson.Encode` to emit the R3CLI portable format with typed values. The R3CLI output scope owns the console rendering used by the human mode.
