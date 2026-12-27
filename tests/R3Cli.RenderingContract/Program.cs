using R3Cli;
using R3Cli.Rendering;
using R3Cli.Sessions;

CheckOverrides();
CheckRegions();
CheckFrames();
LayoutCases.Run();
CheckBindingIndex();
Console.WriteLine("Rendering contracts passed");

static void CheckOverrides()
{
    var file = Path.GetTempFileName();
    try
    {
        File.WriteAllText(file, """
            [output]
            colour = "never"
            characters = "unicode"
            motion = "never"
            auto-activity-after-ms = false
            [tokens]
            custom = "#abcdef"
            """);
        var original = OutputConfiguration.Load(file).WithTerminalBackground("#FFFFFF");
        var changed = original.WithOverrides("always", ascii: true);
        Check(changed.Colour == "always" && changed.Characters == "ascii", "Adapter flags ignored.");
        Check(original.Colour == "never" && original.Characters == "unicode", "Adapter mutated original policy.");
        Check(changed.AutoActivityAfterMs is null && changed.Motion == "never"
            && changed.ThemeBackground == original.ThemeBackground && changed.GetToken("custom") == "#ABCDEF",
            "Unrelated configuration lost.");
    }
    finally { File.Delete(file); }
}

static void CheckRegions()
{
    var writes = new List<int>();
    void Write(PreparedOutput output) => writes.Add(output.Rows.Length);
    var first = new TerminalRepaint(() => new ProbeRegion());
    var second = new TerminalRepaint(() => new ProbeRegion());
    var small = new PreparedOutput([[]], 40);
    var large = new PreparedOutput([[], [], []], 40);

    Check(!first.WriteAndOwn(large, Write), "A static oversized response must be emitted intact.");
    Check(first.WriteAndOwn(large, Write, true) && first.HasPreview, "Expected clipped preview.");
    Check(first.TryWriteFinal(large, Write) && !first.IsOwned, "Final output must release ownership.");
    Check(first.WriteAndOwn(small, Write), "Expected new region.");
    Check(second.WriteAndOwn(small, Write) && !first.TryReplace(small, Write), "Lost region was reused.");
    first.Relinquish();
    Check(second.IsOwned, "Stale owner released a newer region.");
    first.WriteStable(new PreparedOutput([], 40), Write);
    Check(!first.WriteAndOwn(new PreparedOutput([], 40), Write) && second.IsOwned, "A no-op revoked the current writer.");
    first.WriteStable(small, _ => { });
    Check(!second.IsOwned, "A stable write must invalidate a shared region.");
    Check(first.WriteAndOwn(small, Write), "Expected new region after stable output.");
    try
    {
        first.TryReplace(small, _ => throw new IOException("test"));
        throw new Exception("Write failure was swallowed.");
    }
    catch (IOException)
    {
        Check(!first.IsOwned, "Partial write retained ownership.");
    }
    Check(writes.SequenceEqual([3, 2, 3, 1, 1, 1]), "Unexpected extra or missing response.");
}

static void CheckBindingIndex()
{
    using var scope = Output.Use(TextWriter.Null);
    var binding = Text.Bind(new State<string>("a"), value => value);
    var child = new View(binding, binding);
    var root = Output.Show(child, binding);
    var session = scope.Session;
    Check(session.ActiveBindings().Length == 2, "Deduplicate within a view, not across owners.");
    child.Handle.Update("plain");
    Check(session.ActiveBindings().Single().Owner == root, "Replacement retained a stale binding.");
    child.Handle.Update(binding);
    root.Update(child);
    Check(session.ActiveBindings().Single().Owner == child.Handle, "Retained child lost its binding.");
    root.Close();
    Check(session.ActiveBindings().Length == 0, "Frozen ancestors must suppress nested bindings.");
    root.Remove();
    Check(session.ActiveBindings().Length == 0, "Removal left a dangling owner.");
}

static void CheckFrames()
{
    var clock = new TestClock();
    var timed = new TimedPresentation(clock);
    var spinner = new Spinner([new Symbol("X"), new Symbol("Y")], new TimedFrames(100)).ToDescription();
    var handle = new ViewHandle();
    var start = timed.BeginPass();
    start.Project(handle, spinner, true);
    Check(!start.Changed && start.Delay == TimeSpan.FromMilliseconds(100), "Incorrect initial frame.");
    start.Commit();
    clock.Now = 105;
    var change = timed.BeginPass();
    change.Project(handle, spinner, true);
    Check(change.Changed && change.Delay == TimeSpan.FromMilliseconds(95), "Frame clock drifted.");
    var retry = timed.BeginPass();
    retry.Project(handle, spinner, true);
    Check(retry.Changed, "Uncommitted pass consumed an update.");
    retry.Commit();
    var frozen = timed.BeginPass();
    frozen.Project(handle, spinner, false);
    Check(!frozen.Changed && frozen.Delay is null, "Frozen handle scheduled a tick.");
    timed.Reset();
    change.Commit();
    var restart = timed.BeginPass();
    restart.Project(handle, spinner, true);
    Check(!restart.Changed && restart.Delay == TimeSpan.FromMilliseconds(100), "Stale pass survived reset.");
}

static void Check(bool success, string message)
{
    if (!success)
        throw new Exception(message);
}

sealed class TestClock : TimeProvider
{
    internal long Now { get; set; }
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => Now;
}

sealed class ProbeRegion : TerminalRegion
{
    internal override int Capacity => 2;
    internal override bool CanRewrite => true;
    internal override bool TryWrite(PreparedOutput visible, Action<PreparedOutput> emit, bool final)
    {
        emit(visible);
        return true;
    }
}
