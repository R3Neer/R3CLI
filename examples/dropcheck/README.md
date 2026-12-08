# Dropcheck

Dropcheck inspects and verifies an offline file delivery against a JSON manifest. It is an independent R3CLI consumer in C#, Python, PowerShell and Nushell. Each implementation owns its parsing, filesystem access and result model. All four use only R3CLI's packaged public APIs. They share this contract and test inputs. The command dispatch is local until R3CLI's Command System is available.

## Commands

| Command | Behavior |
|---|---|
| `inspect <manifest> [--format human\|data\|presentation]` | Reads the manifest and reports the declared delivery, without opening payload files. |
| `verify <manifest> [--format human\|data\|presentation] [--compact] [--pace-ms <0..1000>]` | Checks each declared file in order. Compact selects the standalone progress bar. Optional pacing lets someone watch progress on fast storage. |
| `help [inspect\|verify] [<section>...]` | Renders authored help. A command-less request shows app help. IDs in order are usage, subcommands, parameters, options, examples, io and notes. When IDs are supplied, include just those sections in page order. |
| `explain <code>` | Renders an authored diagnostic help page with a cause, action and example. |
| `--help` or `-h` | Alias for general help. Invoking without arguments also shows general help. |

Default format is human. Exit 0 on a valid inspection, a fully verified delivery or successful help. Exit 1 for a completed verification with at least one failing file. Exit 2 for invalid usage, an unreadable or invalid manifest, an unknown help section, or unknown diagnostic code. Emit diagnostics for input errors on stderr with empty stdout. In human mode use stderr for presentation, including help and live progress. In data and presentation modes emit one JSON document and a final newline on stdout, including exit 1 results. Render nothing live in those two modes. CLI syntax may have host-specific invocation prefixes, but the argument tokens above stay the same.

## Manifest and verification

Required fields are `title` (nonempty single line without C0/C1 controls or Unicode line and paragraph separators), `version` (SemVer), `createdAt` (RFC 3339 timestamp with offset), `deliveryDate` (ISO date), `cutoff` (ISO local time) and `files` (ordered nonempty array). Each file has `path`, `size` (nonnegative signed 64-bit byte count) and `sha256` (64 hex digits, case-insensitive). Extra fields are ignored. A path is relative to the manifest's directory, with slash-delimited nonempty segments. Reject ., .., backslashes, colons, rooted paths, case-insensitive duplicate paths, and declarations that use a file as an ancestor of another file. Verify only declared paths. Do not follow symlinks or junctions through the delivery tree. Broken or linked/unreadable paths are per-file failures, not permission to read elsewhere. Match files by their size and SHA-256. Stop on the first failure for each individual file, then continue with the remaining files. No writes to the delivery. Process one file at a time. Pacing is only for human verify, at most once per file.

File states and codes are `declared` (inspect), `verified`, `missing` (File.Missing), `mismatch` (File.SizeMismatch or File.HashMismatch), and `unreadable` (File.Unreadable, including rejected links). Use Dropcheck.InvalidArguments, Dropcheck.InvalidManifest and Dropcheck.UnknownDiagnostic for application usage errors. Human-facing default text is English.

## Structured result

Emit an R3CLI version 1 structured result. The common shape is below. Use the exact tagged representations defined by R3CLI, and validate/normalize through a public structured-result API. Emit an inline schema if useful, preserving the field names, tagged logical values and order.

- The envelope contains `version: 1` and `data`.
- The data record contains `operation` (inspect/verify), `kind` (inspection/verified/issues), `title`, `release` (semver), `createdAt` (timestamp), `deliveryDate` (calendar-date), `cutoff` (time-of-day), `totalSize` (bytesize of declared sizes) and `files` (array in input order).
- Each file record contains `path`, `size` (declared bytesize), `sha256` (declared digest as base64 encoded binary), `kind` (the file state) and `code` (null for declared/verified, otherwise its diagnostic code).
- Each semantic value is an object containing `$type` and `value`, such as `{"$type":"bytesize","value":2048}`. Portable values and file ordering are independent of terminal styling. Deterministic output excludes timings.
- Presentation mode exports the static final report as a version 1 component document with `component.kind` equal to `view`. Use the same report composition for human mode. Normalize or use the real adapter export, never synthesize the final presentation JSON.

## Presentation and coverage

| Where | Required components or capabilities |
|---|---|
| Report heading and summary | Banner, Title, Line, Text, Subtext, ColoredText, Field, TabLeader, Symbol, Separator, BlankLine, Section and nested View/Section. Default heading is the delivery title. Put size, release and delivery metadata in the report. |
| File report | A nonempty Table with File, Size and Status columns in manifest order. Preserve source fields where the adapter supports it. A Tree shows the same paths grouped by directory, in first-appearance order, with exactly one delivery root. Use folder/file labels and source fields. |
| Verify status | Show StagesDisplay with Read manifest, Check files, Summarize. Use an ActivityDisplay and Spinner for scan/startup. Use ProgressDisplay normally and ProgressBar in compact mode. Show/update a temporary current-file view, remove it when finished, update and close the stage summary. Render a final summary using the same report as presentation mode. Rate, duration and completion ratio are meaningful progress metrics when available. |
| Outcome and recovery | Standard Info, Activity, Warning, Success and Failure and their Colored variants where available. Use Warning for missing entries, Failure for fatal problems and Diagnostic for file/input codes. A LiteralBlock shows a safe example of a manifest entry or command output. |
| Help | Authored Help with Usage, Subcommands, Parameters, Options, Examples, Input and output, Notes. Use Command and the supported syntax pieces for argument, option, optional, repeated, alternatives and sequence. Identify diagnostics by stable IDs. Do not add a banner to a help page. |
| Session and adaptation | Show, Update, Close and Remove in each language. C# also exercises State/Bind and directly mounted nested views. Python, PowerShell and Nushell use explicit root updates and the public factories. Exercise native data projection and JSON export through each adapter. R3CLI owns colors, themes, wrapping, terminal capability checks and repaint. |

Interactive and redirected runs may differ in number of progress frames. A redirected run must finish and keep its final human outcome. The common acceptance cases cover a valid delivery, a delivery with mismatch/missing files, bad usage/manifest, and a multi-file delivery with an observable verification phase. External shell or package setup is described alongside each implementation. No production R3CLI source changes are necessary for the consumer.


## Adapter boundaries

The C# application binds its visible progress to application state and updates child handles inside a mounted group. The adapter applications compose the same report and update the roots exposed by their sessions. Their public tree constructors may carry labels and hierarchy only. The structured result retains the same original values in all four languages.

## Run the examples

Stage a local R3CLI bundle with `python -B scripts/stage_presentation.py --destination <bundle>`. Install the packaged dependency as described by each example.

- [C#](csharp/README.md)
- [Python](python/README.md)
- [PowerShell](powershell/README.md)
- [Nushell](nushell/README.md)

Create a set of sample deliveries with `python -B examples/dropcheck/acceptance/fixtures.py <new-directory>`. The generated `valid`, `issues` and `paced` directories each contain `manifest.json`. For example, try `verify <new-directory>/paced/manifest.json --pace-ms 140` in a terminal.

## Acceptance

The acceptance runner requires Python and `jsonschema`. It installs or launches each consumer from the staged package, creates isolated deliveries and checks the public CLI. Choose one language per invocation. Pass `--dotnet`, `--pwsh` or `--nu` to use executables outside PATH. Use `--terminal` with `pywinpty` on Windows to include the ConPTY check.

```text
python -B examples/dropcheck/acceptance/run.py --language csharp --bundle <bundle> --nuget-source <feed>
python -B examples/dropcheck/acceptance/run.py --language python --bundle <bundle> --wheelhouse <wheelhouse>
python -B examples/dropcheck/acceptance/run.py --language powershell --bundle <bundle>
python -B examples/dropcheck/acceptance/run.py --language nushell --bundle <bundle>
```
