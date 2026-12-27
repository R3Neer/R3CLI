using System.Diagnostics;
using System.Runtime.InteropServices;
using R3Cli;

if (args is ["animate", var rows])
{
    using var session = Output.Use(StandardChannel.Stderr);
    var spinner = new Spinner([new Symbol("X"), new Symbol("Y")], new TimedFrames(32));
    var data = new IComponent[] { new ActivityDisplay("Working", spinner: spinner) }
        .Concat(Enumerable.Range(1, int.Parse(rows)).Select(i => (IComponent)new Text($"Stable text row {i} with trailing content")));
    Output.Show(data);
    Console.ReadLine();
    return;
}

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
