# Presentation measurements

Run from the checkout root, with the pinned SDK. All workloads are local, Release, JIT, warm process. Exclude startup and network time. On Unix:

```sh
export DOTNET_TieredCompilation=0
dotnet build -c Release tests/R3Cli.Benchmarks
for workload in sessions layout configuration; do
    dotnet run --no-build -c Release --project tests/R3Cli.Benchmarks -- "$workload"
done
```

For the baseline, export `Directory.Build.props`, `src/R3Cli` and `docs/configuration/built-in-themes.json` from `6abedf9` to an isolated directory. Copy this benchmark project and the current global.json there. Add the same R3Cli.Benchmarks friend declaration to the exported AssemblyInfo.cs so the harness can measure preparation independently of I/O. Run the same commands in that directory.

## Results and decisions

The samples directory records both runs on Linux x64, SDK 11.0.101 and runtime 11.0.1. The updated production source is `20d1849` with the benchmark friend declaration. Other builds shared the CPU. Use the raw timings as observations, not performance thresholds. Allocations cover the calling thread. Rows and text fingerprints agree across the layout corpus.

| Workload | Operations per batch | Baseline bytes/op | Updated bytes/op |
|---|---:|---:|---:|
| Text.Show to a null writer | 1,000 | 257,031 | 5,903 |
| Update one progress view | 1,000 | 16,122 | 11,585 |
| ASCII paragraph | 2,400 | 254,920 | 133,856 |
| Mixed graphemes | 2,400 | 138,840 | 100,080 |
| Styled line | 8,000 | 24,080 | 17,272 |
| 40-row table, 80 cells | 180 | 1,145,936 | 690,472 |
| 40-row table, 20 cells | 180 | 1,680,328 | 925,216 |
| Escapes and literal block | 6,000 | 41,488 | 25,000 |
| Small TOML file | 16,000 | 20,443 | 17,354 |
| Full TOML file | 16,000 | 75,542 | 64,033 |
| Select theme from ten backgrounds | 60,000 | 4,043 | 19 |

Session samples follow one warm-up. For layout, omit trial 0 from the five measured batches. For configuration, omit the first of six batches for each input. File loads use the warm filesystem cache. Values above are medians, rounded to whole bytes.

- A binding index avoids re-walking all prior unbound responses. The session data also covers 100 and 500 operations to expose growth.
- Layout reuses measured widths and handles printable ASCII in runs while preserving grapheme boundaries at style transitions. A global text cache would retain arbitrary user strings across sessions.
- Theme candidates store catalogue-derived luminance and colour coordinates. Configuration files still reload on demand.
- The terminal probe's traffic case updates the last view 100 times below ten fixed rows. On a 40 × 24 PTY with NO_COLOR, rewriting all rows consumed 20,077 bytes, skipping an unchanged prefix consumed 2,907 and explicit CRLF for raw terminal modes raised this to 3,121. The regression test checks the final screen and that the first heading was emitted once. A general cell diff would have to account for wide graphemes, backgrounds and style resets. The prefix comparison avoids that state.

## Timed previews

Run the following on Linux with the release apphost. For the comparison copy the benchmark harness into a checkout of `7974945`, before the frame optimization.

```sh
dotnet build tests/R3Cli.Benchmarks -c Release
python tests/R3Cli.Benchmarks/animation.py tests/R3Cli.Benchmarks/bin/Release/net11.0/R3Cli.Benchmarks
```

The consumer shows a two-frame activity above fixed text in an 80 × 24 PTY with no colour. Each sample starts a new process. The measurement window starts when the first fixed text arrives and ends roughly 750 ms later, before closing the view. CPU seconds come from the child's Linux process counters and include JIT compilation. Samples include scheduling noise and other builds.

| Fixed rows | Median frames before / after | Median VT bytes before / after | Median CPU seconds before / after |
|---|---:|---:|---:|
| 24 | 24 / 24 | 24,504 / 720 | 0.18 / 0.27 |
| 5,000 | 6 / 24 | 6,126 / 720 | 0.71 / 0.24 |

The smaller case used more CPU in this run. The improvement there is in bytes per updated frame, from 1,021 to 30. A fixed-height region can keep unchanged trailing rows. Once a full placement has validated every component, timer ticks need only lay out the visible rows plus one overflow row. The committed view and the full final response remain intact. Timed projection still visits all components. A persistent layout cache would introduce invalidation and retention costs for ordinary small workloads.
