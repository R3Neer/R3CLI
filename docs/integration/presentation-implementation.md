---
type: concept
---

# Presentation implementation and verification

## Responsibilities

Build and exercise the shared C# renderer, its standard output destinations, the presentation bridge and the language facades. Use Dropcheck to verify that each consumer can build a report from its own domain data.

## Rules

- C# supplies the presentation components, nested views, task handles, state bindings, authored help and typed Table and Tree projections. The [[docs/command-system/README|Command System]] specifies command parsing and automatic help generation.
- Python uses the [[docs/integration/adapters/python/session-v2|v2 session]] for nested views, task completion, batched bindings and inherited stdout or stderr. PowerShell uses the same v2 transport for nested views, task completion, batched bindings and inherited stdout or stderr. Nushell uses the same v2 transport for nested views, task completion, batched bindings and inherited standard-channel output, with stdout available when Nushell negotiates a plugin local socket.
- Component construction and replay use [[docs/integration/component-input|Component input]]. Structured results use original values and validate inline or locally resolved schemas.
- Windows console sessions and Linux and macOS VT sessions can repaint while they own a terminal region. Redirection uses stable snapshots. The [[docs/presentation/architecture/mounted-views|mounted view reference]] defines clipped previews and final snapshots.
- The [[docs/integration/build-baseline|build baseline]] pins the SDK. The [[docs/integration/local-artifacts|local artifact guide]] covers staging, dependency feeds and verification of installed consumers.

## Example

Run from the repository root with the pinned SDK and Python. Windows terminal cases in the Dropcheck runner use ConPTY.

```text
python -B examples/dropcheck/acceptance/run.py --language csharp --terminal
python -B examples/dropcheck/acceptance/run.py --language python --terminal
```

For direct contract checks, build the bridge and pass its DLL to the Python test drivers. Install `jsonschema` for schema checks and `pywinpty` for Windows terminal cases.

```text
dotnet build src/R3Cli.Bridge/R3Cli.Bridge.csproj -c Release
dotnet run --project tests/R3Cli.SessionContract/R3Cli.SessionContract.csproj -c Release
python -B tests/test_presentation_vertical_slice.py --bridge src/R3Cli.Bridge/bin/Release/net11.0/R3Cli.Bridge.dll -v
python -B tests/test_presentation_adapters.py --bridge src/R3Cli.Bridge/bin/Release/net11.0/R3Cli.Bridge.dll -v
python -B scripts/validate-docs.py
```
