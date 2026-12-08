---
type: concept
---

# Local presentation artifacts

## Responsibilities

Build and exercise the C# backend and the Python, PowerShell and Nushell adapters from one local artifact directory.

## Rules

Run the staging command from a repository checkout using its pinned SDK. It requires Python with pip and creates a framework-dependent bundle for the host that builds it. Consumer machines need the compatible .NET 11 runtime to run the bridge. Set DOTNET_ROOT or R3CLI_DOTNET when the runtime is outside the standard location. The manifest lists the staged files and their SHA-256 digests.

| Directory | Contents |
|---|---|
| bin | R3Cli.Bridge, nu_plugin_r3cli and their runtime dependencies |
| dotnet | Local R3Cli NuGet package for a C# project |
| python | Python wheel for the r3_cli package and its presentation subpackage |
| powershell | R3CLI.Presentation module |
| nushell | Presentation factory module for the Nushell plugin |

The Python wheel declares its dependencies normally. Install it into an environment intended for the application. Import the PowerShell manifest from the bundle. Register the Nushell plugin in a registry selected by the application, then import the factory module. The plugin finds a bridge DLL staged beside it. Python and PowerShell can receive that same DLL or the apphost through their session options.

The package versions come from their project metadata. The staging command writes files locally and makes no release or registry upload. Command routing and generated command help belong to the separate Command System.

## Example

```text
python -B scripts/stage_presentation.py --destination "./dist/presentation"
```

Open the bundled Bridge DLL with the .NET runtime and use --demo-report for a smoke test. The human report shows demo.jar and 2 KiB. With --demo-report --json, its data retains the original byte count 2048. The demonstration diagnostic is emitted on stderr.

For adapter setup and examples, see [[docs/integration/adapters/README|Language adapters]] and [[docs/integration/build-baseline|Build baseline]].

## Using the bundle

1. For C#, add the bundle's dotnet directory as a package source and reference R3Cli. Keep the sources for the package's dependencies available.
2. For Python, install the wheel from the python directory in the application's environment. Import r3_cli.presentation and pass the path to bin/R3Cli.Bridge.dll to Session.
3. For PowerShell, import powershell/R3CLI.Presentation/R3CLI.Presentation.psd1. Open a session with Start-R3CliSession -BridgePath pointing to bin/R3Cli.Bridge.dll.
4. For Nushell, register the bin/nu_plugin_r3cli apphost in a registry for the application. Load the plugin before importing nushell/r3cli/presentation.nu.

## Verification

Run the verifier from the checkout with a local directory containing Python dependency wheels and a local NuGet dependency source.

```text
python -B tests/verify_presentation_bundle.py ./dist/presentation --wheelhouse ./python-wheels --nuget-source ./nuget-feed
```

The verifier creates a temporary installation outside the checkout. It checks the bundle hashes, restores a C# program using the staged package, installs the wheel and its dependencies without network access, and imports the staged PowerShell and Nushell modules. Nushell tests use a temporary plugin registry.
