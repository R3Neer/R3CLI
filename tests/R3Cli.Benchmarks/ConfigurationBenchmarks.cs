using System.Diagnostics;
using R3Cli;

internal static class ConfigurationBenchmarks
{
    internal static void Run()
    {
        foreach (var name in new[] { "minimal", "full" })
        {
            string file = Path.Combine(AppContext.BaseDirectory, $"{name}.toml");
            Console.WriteLine(name);
            Measure(16000, _ => OutputConfiguration.Load(file).GetToken("warning.symbol.foreground")?.Length ?? 0);
        }

        Console.WriteLine("select");
        Measure(60000, CreateThemeJob());
    }

    private static void Measure(int iterations, Func<int, int> job)
    {
        int checksum = 0;
        for (var round = 0; round < 6; round++)
        {
            GC.Collect();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (var index = 0; index < iterations; index++)
                checksum += job(index);
            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            Console.WriteLine($"{elapsed.TotalMilliseconds,9:F3} ms  {(GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)iterations,9:F1} B/op  {checksum}");
        }
    }

    private static Func<int, int> CreateThemeJob()
    {
        string[] backgrounds = ["#1e1e2e", "#eff1f5", "#000000", "#FFFFFF", "#1a1b26", "#002b36", "#4d5053", "#777777", "#d0d5d9", "#ff6000"];
        var configuration = OutputConfiguration.Default;
        return index => configuration.WithTerminalBackground(backgrounds[index % backgrounds.Length]).GetToken("text.foreground")?.Length ?? 0;
    }
}
