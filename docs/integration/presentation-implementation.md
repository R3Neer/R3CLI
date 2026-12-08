---
type: concept
---

# Presentation implementation plan

## Responsibilities

Validate the path from the C# presentation API to terminal output and portable data before expanding the component catalogue and language adapters. The vertical slice uses a report with a table, a semantic byte size and a diagnostic on a separate channel.

## Rules

1. Build a C# library and a bridge executable with the pinned SDK. Construct a Warning and a Table through the public C# API. Preserve source values separately from captured cell presentation.
2. Run the same report as human output, a structured result and a presentation JSON document. Validate each JSON document against its existing versioned schema. Check the separation between stdout and stderr.
3. Exercise the versioned session protocol from an independent Python process. Verify opening, showing, updating, closing, removing, error responses and disconnect. Include construction input and presentation replay. Use append-only snapshots when in-place updates are unavailable.
4. Assign separate ownership to component construction, layout and output, portable data and adapters, and independent acceptance tests. Integrate small compiling changes and run the cross-process suite after each integration.

The first slice covers a small set of documented components and a single presentation destination per bridge session. Full component coverage, binding and animation, advanced layout, native adapter distribution and the deployment decision follow the slice. Command parsing, command registration and generated help are outside this implementation plan.


## Milestones

A milestone closes after its acceptance check passes and the baseline suite stays green. Work on one milestone at a time. Reviewers derive cases from the public contracts and exercise the compiled boundary. Component/layout, output/terminal and data/adapter changes have separate owners, with one integration owner for shared contracts.

| Milestone | Deliverable | Acceptance check |
|---|---|---|
| 0. Vertical slice | C# warning and table, byte size, three report modes and local session | Six independent tests against the bridge executable |
| 1. Static composition | Line, BlankLine, Field, TabLeader, Separator and View input and export | A composite round trip through the session, exact blank lines and rejection before output |
| 2. Text and messages | Styled text, tokens, named messages, alignment, wrapping and Unicode cell measurement | Fixed-width fixtures at several widths plus plain and colour-capable output |
| 3. Static blocks | Title, Section, Banner, LiteralBlock and Diagnostic | Nested section spacing and component JSON validated by schema |
| 4. Data views | Table layout completion, Tree construction, compact display and narrow fallbacks | Wide and narrow snapshots from the same source, with structured values preserved |
| 5a. Output preferences | TOML, built-in themes, token resolution and explicit preferences | Configured session cases with a temporary TOML file, ANSI capture, ASCII and alignment |
| 5b. Terminal capabilities | Destination evidence and actual width | Independent channel tests, live resize and unknown-width fallback |
| 6a. Mounted views | View identity, nested handles and lifecycle | Stable output tests for nested updates, preservation, removal and rejected placements |
| 6b. Editable terminal regions | Cursor ownership and safe repaint | PTY update, close/remove and loss-of-cursor-ownership scenarios |
| 6c. Background evidence | Automatic theme selection from host-supplied verified base background | Known RGB chooses a preset, unavailable evidence stays neutral, and no query consumes command input |
| 7a. Progress presentation | Spinner frames, ActivityDisplay, ProgressBar, ProgressDisplay and StagesDisplay | Boundary counts, selected frames, stable reference output and presentation JSON |
| 7b. Timed refresh | Session-owned monotonic refresh and frame cancellation | Deterministic clock tests and verified terminal refresh that stops on close |
| 7c. Bound content | State and Bind factories, subscriptions and automatic updates | Public-API tests for initial capture, replacement, update suppression and disposal |
| 8. Presentation help | Command and diagnostic help presentation using supplied definitions | Render and schema tests for supplied help, with section filtering and no generated command metadata |
| 9a. Semantic values | All documented typed values and their default presentation | Boundary values, exact representations and tagged or schema-directed decoding |
| 9b. Portable results | Structured-result codec, declared schemas and consistent table and tree source projections | Round-trip fixtures checked against schemas and preservation of original values |
| 10. Python and PowerShell | Language facades and one-shot results plus live session clients | Public API smoke tests in both runtimes, including redirected structured data |
| 11a. Nushell session | Plugin-owned bridge connection, implicit first use and process teardown | Real-shell calls sharing a root handle through a short plugin collection timeout |
| 11b. Nushell values | Component factories and native structured-result values | Real-shell pipelines filter and project table/tree data with exact semantic values |
| 12. Integration | Build/package validation, conformance matrix and a representative application example | Clean installation from build artifacts and end-to-end checks for all four language entry points |

The milestones implement the accepted presentation surface and its consumers. The Command System, adapter-side derivation and public release are separate work. The local baseline uses the pinned SDK and a framework-dependent .NET 11 bundle.

## Example

The same report exposes `demo.jar` and `2 KiB` in human and presentation output. Its structured result preserves `2048` under the logical type `bytesize`. The diagnostic remains on stderr in every report mode.

- [[docs/presentation/output/sessions-and-handles|Sessions and handles]]
- [[docs/integration/structured-results|Structured results]]
- [[docs/integration/adapter-session|Adapter session protocol]]

## Verification

Run the following from the repository root with the pinned SDK and Python with `jsonschema` installed.

```powershell
dotnet build src/R3Cli.Bridge/R3Cli.Bridge.csproj
python -B tests/test_presentation_vertical_slice.py --bridge src/R3Cli.Bridge/bin/Debug/net11.0/R3Cli.Bridge.dll -v
dotnet run --project tests/R3Cli.SessionContract/R3Cli.SessionContract.csproj
```

The black-box suite validates the four version 1 JSON schemas and drives the real bridge. Windows pseudoterminal cases use pywinpty to verify channel-specific width, external writes, repaints and cancellation of timed refreshes. The C# executable covers public construction, session ownership, bindings and structured data.

The [local artifact guide](local-artifacts.md) describes the staged runtime, package, wheel and shell modules. The bundle verifier checks manifests and uses the installed Python wheel, local C# package, imported PowerShell module and a temporary Nushell registry.

## Runtime scope

- C# supplies the presentation components, nested view ownership, State and Bind, authored Help, and source projections for Table and Tree. Application code supplies the Help sections. The command parser and automatic command help generation belong to the separate Command System.
- The bridge accepts Warning and Table construction requests and replays versioned presentation documents. Table construction supports the nine semantic types through inline row schemas or tagged values. Structured results use original values and validate inline or locally resolved schemas.
- Windows sessions can repaint a verified terminal region and refresh timed frames while they own it. Redirection and uncertain cursor ownership use stable snapshots. Unknown width uses 80 cells. A host can supply a verified base background RGB. Without one, automatic theme selection uses the neutral fallback.
- Python, PowerShell and Nushell expose component authoring and root handles through the version 1 bridge. Nushell opens its session on first Show. Native result mappings use exact representation fallbacks where a language or transport lacks the required type or precision. See [[docs/integration/adapters/README|Language adapters]] for the supported APIs and limits.
