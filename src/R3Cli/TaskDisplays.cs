using System.Collections.Immutable;

namespace R3Cli;

public enum TaskState { Pending, Running, Succeeded, Failed, Cancelled }

public readonly record struct TaskProgress
{
    public TaskProgress(long completed, long? total = null, string? unit = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(completed);
        if (total < 0)
            throw new ArgumentOutOfRangeException(nameof(total));
        if (completed > total)
            throw new ArgumentOutOfRangeException(nameof(completed), "The completed count cannot exceed the total.");

        if (unit is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(unit);
            TextValidation.RequireUnicode(unit);
        }

        Completed = completed;
        Total = total;
        Unit = unit;
    }

    public long Completed { get; }
    public long? Total { get; }
    public string? Unit { get; }

    internal PortableValue.Record DescribeKnownTotal()
    {
        long total = Total ?? throw new InvalidOperationException("The progress total is unknown.");
        var fields = ImmutableDictionary<string, PortableValue>.Empty
            .Add("completed", new PortableValue.Integer(Completed))
            .Add("total", new PortableValue.Integer(total));
        return new PortableValue.Record(Unit is null ? fields : fields.Add("unit", new PortableValue.Text(Unit)));
    }
}

public abstract class TaskDisplay : IComponent
{
    protected TaskDisplay(string title, string? detail, TaskState state, Spinner? spinner, Diagnostic? diagnostic)
    {
        ArgumentNullException.ThrowIfNull(title);
        ContentCapture.RequireSingleLine(title, nameof(title));
        if (detail is not null)
            TextValidation.RequireUnicode(detail);
        if (!Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state));

        Title = title;
        Detail = detail;
        State = state;
        Spinner = spinner;
        Diagnostic = diagnostic;
    }

    public string Title { get; }
    public string? Detail { get; }
    public TaskState State { get; }
    public Spinner? Spinner { get; }
    public Diagnostic? Diagnostic { get; }

    public abstract ComponentDescription ToDescription();

    private protected ComponentDescription DescribeTask(string kind, PortableValue.Record? progress = null)
    {
        List<(string Key, PortableValue Value)> fields =
        [
            ("title", new PortableValue.Text(Title)),
            ("state", new PortableValue.Text(State.ToString().ToLowerInvariant()))
        ];
        if (Detail is not null)
            fields.Add(("detail", new PortableValue.Text(Detail)));
        if (Spinner is not null)
            fields.Add(("spinner", Description.AsRecord(Spinner.ToDescription())));
        if (Diagnostic is not null)
            fields.Add(("diagnostic", Description.AsRecord(Diagnostic.ToDescription())));
        if (progress is not null)
            fields.Add(("progress", progress));
        return Description.Create(kind, [.. fields]);
    }
}

public sealed class ActivityDisplay(string title, string? detail = null,
    TaskState state = TaskState.Running, Spinner? spinner = null, Diagnostic? diagnostic = null)
    : TaskDisplay(title, detail, state, spinner, diagnostic)
{
    public override ComponentDescription ToDescription() => DescribeTask("activity-display");
}

public sealed class ProgressBar(long completed, long total) : IComponent
{
    private readonly TaskProgress _progress = new(completed, total);

    public ComponentDescription ToDescription() => new("progress-bar", _progress.DescribeKnownTotal());
}

public sealed class ProgressDisplay(string title, TaskProgress progress,
    string? detail = null, TaskState state = TaskState.Running, Spinner? spinner = null, Diagnostic? diagnostic = null)
    : TaskDisplay(title, detail, state, spinner, diagnostic)
{
    public TaskProgress Progress { get; } = progress.Total is not null
        ? progress : throw new ArgumentException("A progress display requires a known total.", nameof(progress));

    public override ComponentDescription ToDescription() => DescribeTask("progress-display", Progress.DescribeKnownTotal());
}

public sealed class StagesDisplay : IComponent
{
    private readonly ImmutableArray<View> _stages;

    public StagesDisplay(string title, params IEnumerable<TaskDisplay> stages)
    {
        ArgumentNullException.ThrowIfNull(title);
        ContentCapture.RequireSingleLine(title, nameof(title));
        ArgumentNullException.ThrowIfNull(stages);

        Title = title;
        _stages = [.. stages.Select(stage => new View(stage
            ?? throw new ArgumentException("A stage cannot be null.", nameof(stages))))];
    }

    public string Title { get; }
    public IReadOnlyList<View> Stages => _stages;

    public ComponentDescription ToDescription() => DescribeWithStages(ContentCapture.Describe(_stages));

    internal ComponentDescription DescribeWithStages(PortableValue.Sequence stages) =>
        Description.Create("stages-display", ("title", new PortableValue.Text(Title)), ("stages", stages));
}
