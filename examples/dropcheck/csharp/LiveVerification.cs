using R3Cli;

namespace Dropcheck;

internal sealed class LiveVerification
{
    private readonly State<ProgressSnapshot> _progress = new(new(0, 0, TimeSpan.Zero));
    private readonly View _currentFile = new("Waiting for files.");
    private readonly StagesDisplay _stages;
    private readonly ViewHandle _summary;
    private readonly TaskHandle _readManifest;
    private readonly TaskHandle _checkFiles;
    private readonly TaskHandle _summarize;
    private View? _live;

    internal LiveVerification()
    {
        _stages = new StagesDisplay("Verification",
            new ActivityDisplay("Read manifest", spinner: new Spinner(new TimedFrames())),
            new ActivityDisplay("Check files", state: TaskState.Pending),
            new ActivityDisplay("Summarize", state: TaskState.Pending));

        new View(new Activity("Starting verification."), new ColoredActivity("Local delivery check.")).Show().Close();
        _summary = _stages.Show();
        _readManifest = _stages.StageAt(0);
        _checkFiles = _stages.StageAt(1);
        _summarize = _stages.StageAt(2);
    }

    internal void Start(int total, bool compact)
    {
        _readManifest.Succeed();
        _checkFiles.Update(new ActivityDisplay("Check files"));

        var progress = View.Bind(_progress, frame => CreateProgress(frame, total, compact));
        _live = new View(_currentFile, progress);
        _live.Show();
    }

    internal void FailManifest() => _readManifest.Fail();

    internal void Current(string path) => _currentFile.Handle.Update(new Field("Current file", path, ReportPresentation.Leader));

    internal void Completed(int completed, long bytesRead, TimeSpan elapsed) =>
        _progress.Value = new ProgressSnapshot(completed, bytesRead, elapsed);

    internal void Finish(int total, bool hasIssues)
    {
        _live?.Handle.Remove();
        var finalProgress = new TaskProgress(total, total, "files");
        if (hasIssues)
            _checkFiles.Fail(finalProgress);
        else
            _checkFiles.Succeed(finalProgress);
        _summarize.Succeed();
        // Also publish the grouped outcome on append-only destinations.
        _summary.Update(_stages);
        _summary.Close();
    }

    private static View CreateProgress(ProgressSnapshot frame, int total, bool compact)
    {
        IComponent indicator = compact ? new ProgressBar(frame.Completed, total)
            : new ProgressDisplay("Verify delivery", new TaskProgress(frame.Completed, total, "files"));

        var progress = new Percentage((decimal)frame.Completed / total);
        var duration = new Duration(frame.Elapsed.Ticks * 100);
        IComponent rate = frame is { BytesRead: > 0, Elapsed.Ticks: > 0 }
            ? new Field("Read rate", new TransferRate(frame.BytesRead * (decimal)TimeSpan.TicksPerSecond / frame.Elapsed.Ticks))
            : new Field("Read rate", "Waiting for file data");

        return new View(indicator, new Field("Completion", progress), new Field("Elapsed", duration), rate);
    }

    private sealed record ProgressSnapshot(int Completed, long BytesRead, TimeSpan Elapsed);
}
