# R3CLI

[![CI](https://github.com/R3Neer/R3CLI/actions/workflows/ci.yml/badge.svg)](https://github.com/R3Neer/R3CLI/actions/workflows/ci.yml)

R3CLI is a command-line presentation library for composing terminal output, updating live views and preserving typed data for other programs. C# is the primary API and calls the renderer directly. Python, PowerShell and Nushell expose language-specific presentation APIs backed by the same C# core.

```text
C# application                         Python / PowerShell / Nushell applications
    |                                                    |
    |                                             language adapters
    |                                                    |
    |                                             presentation bridge
    |                                                    |
    +-----------------------> R3Cli (C#) <---------------+
                                 |
                         terminal presentation
```

Applications own command routing, domain logic and persistence. R3CLI renders authored help and diagnostics and offers a separate structured-result format.

## Run Dropcheck

From the repository root, use the .NET SDK pinned in [global.json](global.json) and Python 3.11 or newer. The launcher builds the local bundle, prepares the selected consumer and runs against a sample delivery.

```text
python -B examples/dropcheck/acceptance/run.py --language csharp --demo
python -B examples/dropcheck/acceptance/run.py --language python --demo
```

The same launcher accepts `powershell` and `nushell`. Run `--language all` for the acceptance suites, or add `--terminal` to an acceptance run on Windows to exercise the terminal through ConPTY. The [Dropcheck guide](examples/dropcheck/README.md) lists the shell versions and the options for existing bundles or offline package feeds.

## C# quick start

Reference the `R3Cli` NuGet package from the [local presentation bundle](docs/integration/local-artifacts.md).

```csharp
using R3Cli;

using var output = Output.Use(StandardChannel.Stderr);
new Success("Delivery ready.").Show();
```

## Python quick start

Install the wheel and select the bridge DLL or executable from the same [local presentation bundle](docs/integration/local-artifacts.md). Set `R3CLI_BRIDGE` to that bridge before running this example.

```python
from r3_cli.presentation import Session, Success

with Session():
    Success("Delivery ready.").show()
```

See the [Python presentation reference](docs/integration/adapters/python/README.md) for views, task handles, bindings and structured results. The top-level `r3_cli` namespace contains standalone Python CLI helpers.

## Documentation

- [Reference index](docs/README.md) and [combined preview with C# source](docs/structure.md).
- [Presentation Components and output](docs/presentation/README.md).
- [TOML, semantic colour tokens and built-in themes](docs/configuration/README.md).
- [Language adapters and structured results](docs/integration/README.md).
- [Command System design](docs/command-system/README.md).

## Development

- `src/R3Cli/` contains the C# library.
- `src/R3Cli.Bridge/` contains the presentation bridge.
- `src/R3Cli.Nushell/` contains the native Nushell plugin.
- `src/r3_cli/presentation/` contains the Python presentation facade.
- `examples/dropcheck/` contains the four consumer implementations and their acceptance runner.
- `tests/` contains the core and adapter contract suites.

Use the [presentation implementation and verification guide](docs/integration/presentation-implementation.md) for build and test commands. Run `python -B scripts/validate-docs.py` to check the reference, schemas and preview links.

## Licence

MIT. See [LICENSE](LICENSE).
