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
4. After the independent acceptance tests pass, assign separate ownership to component construction and layout, output lifetime and terminal behavior, portable data and adapters, and acceptance tests. Integrate small compiling changes and run the cross-process suite after each integration.

The first slice covers a small set of documented components and a single presentation destination per bridge session. Full component coverage, binding and animation, advanced layout, native adapter distribution and the deployment decision follow the slice. Command parsing, command registration and generated help are outside this implementation plan.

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
```

The six black-box cases cover the three report modes, live NDJSON requests and replies, invalid input without partial output, and disconnect with an open view. The runner validates messages and reports against the four version 1 schemas. An interactive run in a Windows pseudoterminal also displays the header rule, data row and diagnostic.

The bridge exercises a subset of the schemas. It constructs Warning and Table and replays text, subtext, Warning, Success and simple tables. Updates write stable snapshots and keep the original handle. The first slice keeps cursor positioning disabled, including on an interactive terminal. Browser previews and the component references describe the full design. The demo supplies a fixed structured result schema and projects real source values from its table.
