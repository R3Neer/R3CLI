using System.Diagnostics;
using R3Cli;
using R3Cli.Rendering;

internal static class LayoutBenchmarks
{
    internal static void Run()
    {
        string ascii = string.Join(' ', Enumerable.Repeat("Package validation completed successfully", 16));
        string unicode = string.Join(' ', Enumerable.Repeat("Package 確認しました 🧑‍💻 e\u0301 🇺🇸 ✈️", 16));
        var inline = new Line("Installed: ", new ColoredText("demo", "#E1D2C3"), " ← ", new Subtext("metadata"), new TabLeader(42, new Symbol(".")), "12 files");
        var table = new Table(new[] { "Package", "Result", "Version", "Description" },
            Enumerable.Range(0, 40).Select(i => new Row($"pack-{i}", i % 2 == 0 ? inline : new Line("Ready ", new Subtext("✓")), $"{i + 1}.42", i % 2 == 0 ? "Package validation completed successfully" : "Package 確認しました 🧑‍💻 e\u0301 🇺🇸 ✈️")));
        var multiline = new View(new Text("Literal row: a\tb\r\nNext row \u001b[31mred\n\nLast row"), new LiteralBlock("progress\tstatus\r\n🧑‍💻 \tdone\n\nEsc\u001b[0m"));
        var fixtures = new (string Name, IComponent Component, int Width, int N)[]
        {
            ("ascii", new Text(ascii), 80, 2400),
            ("unicode", new Text(unicode), 80, 2400),
            ("inline", inline, 80, 8000),
            ("table-80", table, 80, 180),
            ("table-20", table, 20, 180),
            ("escapes", multiline, 80, 6000),
        };
        Console.WriteLine("case,operations,sample,elapsed_ms,allocated_bytes,rows,fingerprint");
        foreach (var fixture in fixtures)
        {
            var renderer = new PresentationRenderer(TextWriter.Null, null, fixture.Width);
            ComponentDescription[] description = [fixture.Component.ToDescription()];
            int fingerprint = Fingerprint(renderer.Prepare(description, false));
            for (int i = 0; i < fixture.N / 3; i++)
                renderer.Prepare(description, false);

            for (int trial = 0; trial < 5; trial++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
                var stopwatch = Stopwatch.StartNew();
                int rows = 0;
                for (int i = 0; i < fixture.N; i++)
                    rows += renderer.Prepare(description, false).Rows.Length;
                stopwatch.Stop();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
                Console.WriteLine($"{fixture.Name},{fixture.N},{trial},{stopwatch.Elapsed.TotalMilliseconds:F3},{bytes},{rows},{fingerprint}");
            }
        }

        static int Fingerprint(PreparedOutput prepared)
        {
            int result = 0;
            foreach (var row in prepared.Rows)
            {
                foreach (var segment in row)
                    foreach (char character in segment.Text)
                        result = unchecked(result * 31 + character);
                result = unchecked(result * 31 + '\n');
            }
            return result;
        }
    }
}
