# Dropcheck in C#

Use the .NET 11 SDK pinned by the repository. This executable restores the published-form R3CLI package from a local bundle and uses the public C# API.

From the repository root in PowerShell, set the bundle folder and a NuGet package feed or populated package cache. The feed supplies the R3CLI package's dependencies.

```powershell
$bundle = 'D:/path/to/presentation bundle'
$feed = 'D:/path/to/nuget-feed'
$project = 'examples/dropcheck/csharp/Dropcheck.csproj'

dotnet restore $project --source "$bundle/dotnet" --source $feed -p:NuGetAudit=false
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

The optional `R3CLI_CONFIG` environment variable selects a TOML file for human presentation. The data and presentation formats are deterministic result documents.

The delivery logic uses .NET request types, JSON and a streaming SHA-256 calculation. The presentation uses typed table cells, a source-projected tree, mounted child handles and a progress view bound to `State<T>`. The JSON report uses R3CLI's structured-result API with typed values.
