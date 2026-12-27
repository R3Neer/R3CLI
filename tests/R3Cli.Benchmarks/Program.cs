using System.Diagnostics;
using System.Runtime.InteropServices;
using R3Cli;

Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}");
if (args is ["layout"])
{
    LayoutBenchmarks.Run();
    return;
}
if (args is ["configuration"])
{
    ConfigurationBenchmarks.Run();
    return;
}
Console.WriteLine("case,operations,sample,elapsed_ms,allocated_bytes");
foreach (int count in new[] { 100, 500, 1000 })
{
    Measure("show", count, () =>
    {
        using var output = Output.Use(TextWriter.Null);
        for (int i = 0; i < count; i++)
            new Text("Checking a file").Show();
    });
    Measure("update", count, () =>
    {
        using var output = Output.Use(TextWriter.Null);
        var task = new ActivityDisplay("Checking").Show();
        for (int i = 0; i < count; i++)
            task.Update(new ProgressDisplay("Checking", new(i, count)));
        task.Succeed();
    });
}

static void Measure(string name, int count, Action run)
{
    run();
    for (int sample = 1; sample <= 5; sample++)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        run();
        var elapsed = Stopwatch.GetElapsedTime(start);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine(FormattableString.Invariant($"{name},{count},{sample},{elapsed.TotalMilliseconds:F3},{bytes}"));
    }
}
