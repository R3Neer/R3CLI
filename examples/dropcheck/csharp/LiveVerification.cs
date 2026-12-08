using R3Cli;

namespace Dropcheck;

internal sealed class LiveVerification
{
    private readonly State<ProgressSnapshot> _progress = new(new(0, 0, TimeSpan.Zero));
    private readonly View _currentFile = new("Waiting for files.");
    private readonly StagesDisplay _stages;
    private readonly ViewHandle _summary;
    private View? _live;

    internal LiveVerification()
    {
        _stages = new StagesDisplay("Verification",
            new ActivityDisplay("Read manifest", spinner: new Spinner(new TimedFrames())),
            new ActivityDisplay("Check files", state: TaskState.Pending),
            new ActivityDisplay("Summarize", state: TaskState.Pending));

        new View(new Activity("Starting verification."), new ColoredActivity("Local delivery check.")).Show().Close();
        _summary = _stages.Show();
    }

    internal void Start(int total, bool compact)
    {
        _stages.Stages[0].Handle.Update(new ActivityDisplay("Read manifest", state: TaskState.Succeeded));
        _stages.Stages[1].Handle.Update(new ActivityDisplay("Check files"));

        var progress = View.Bind(_progress, frame => CreateProgress(frame, total, compact));
        _live = new View(_currentFile, progress);
        _live.Show();
    }

    internal void Current(string path) => _currentFile.Handle.Update(new Field("Current file", path, ReportPresentation.Leader));

    internal void Completed(int completed, long bytesRead, TimeSpan elapsed) =>
        _progress.Value = new ProgressSnapshot(completed, bytesRead, elapsed);

    internal void Finish(int total, bool hasIssues)
    {
        _live?.Handle.Remove();
        _stages.Stages[1].Handle.Update(new ProgressDisplay("Check files", new TaskProgress(total, total, "files"),
            state: hasIssues ? TaskState.Failed : TaskState.Succeeded));
        _stages.Stages[2].Handle.Update(new ActivityDisplay("Summarize", state: TaskState.Succeeded));
        _summary.Update(new IComponent[] { _stages });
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
