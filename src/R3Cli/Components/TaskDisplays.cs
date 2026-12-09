using System.Collections.Immutable;

namespace R3Cli;

/// <summary>Identifies the lifecycle state shown by a task display.</summary>
public enum TaskState
{
    /// <summary>The task has not started.</summary>
    Pending,

    /// <summary>The task is in progress.</summary>
    Running,

    /// <summary>The task finished successfully.</summary>
    Succeeded,

    /// <summary>The task finished with a failure.</summary>
    Failed,

    /// <summary>The task was cancelled.</summary>
    Cancelled
}

/// <summary>Describes completed work and an optional expected total.</summary>
public readonly record struct TaskProgress
{
    /// <summary>Creates a count of completed work with an optional total and unit label.</summary>
    /// <param name="completed">The amount of work already completed.</param>
    /// <param name="total">The expected amount of work.</param>
    /// <param name="unit">An optional label for the counted units.</param>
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

    /// <summary>Gets the non-negative amount of completed work.</summary>
    public long Completed { get; }

    /// <summary>Gets the total amount of work, if known.</summary>
    public long? Total { get; }

    /// <summary>Gets the label used for the counted units, if one was supplied.</summary>
    public string? Unit { get; }

    /// <summary>Captures the completed count, known total and optional unit for a determinate task.</summary>
    internal PortableValue.Record DescribeKnownTotal()
    {
        long total = Total ?? throw new InvalidOperationException("The progress total is unknown.");
        var fields = ImmutableDictionary<string, PortableValue>.Empty
            .Add("completed", new PortableValue.Integer(Completed))
            .Add("total", new PortableValue.Integer(total));
        return new PortableValue.Record(Unit is null ? fields : fields.Add("unit", new PortableValue.Text(Unit)));
    }
}

/// <summary>Provides a title and lifecycle state for the task display variants.</summary>
public abstract class TaskDisplay : IComponent
{
    /// <summary>Captures task metadata and validates the title, detail and lifecycle state.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="detail">Additional short text to display beneath or beside the title.</param>
    /// <param name="state">The lifecycle state to display.</param>
    /// <param name="spinner">An optional alternate spinner for an active task.</param>
    /// <param name="diagnostic">An optional diagnostic to display with the task.</param>
    private protected TaskDisplay(string title, string? detail, TaskState state, Spinner? spinner, Diagnostic? diagnostic)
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

    /// <summary>Gets the primary task label.</summary>
    public string Title { get; }

    /// <summary>Gets an optional secondary label.</summary>
    public string? Detail { get; }

    /// <summary>Gets the state controlling the task marker and spinner.</summary>
    public TaskState State { get; }

    /// <summary>Gets the optional spinner for a running task.</summary>
    public Spinner? Spinner { get; }

    /// <summary>Gets the optional diagnostic attached to the task.</summary>
    public Diagnostic? Diagnostic { get; }

    /// <inheritdoc />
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

/// <summary>Presents an indeterminate task with an activity marker or spinner.</summary>
/// <param name="title">The text displayed as a heading.</param>
/// <param name="detail">Optional supporting text displayed with the task.</param>
/// <param name="state">The lifecycle state to display.</param>
/// <param name="spinner">An optional alternate spinner for an active task.</param>
/// <param name="diagnostic">An optional diagnostic to display with the task.</param>
public sealed class ActivityDisplay(string title, string? detail = null,
    TaskState state = TaskState.Running, Spinner? spinner = null, Diagnostic? diagnostic = null)
    : TaskDisplay(title, detail, state, spinner, diagnostic)
{
    /// <inheritdoc />
    public override ComponentDescription ToDescription() => DescribeTask("activity-display");
}

/// <summary>Draws a compact, determinate indicator from a completed count and known total.</summary>
/// <param name="completed">The amount of work already completed.</param>
/// <param name="total">The expected amount of work.</param>
public sealed class ProgressBar(long completed, long total) : IComponent
{
    private readonly TaskProgress _progress = new(completed, total);

    /// <inheritdoc />
    public ComponentDescription ToDescription() => new("progress-bar", _progress.DescribeKnownTotal());
}

/// <summary>Presents a determinate task with status, detail and progress against a known total.</summary>
/// <param name="title">The text displayed as a heading.</param>
/// <param name="progress">The completed count, known total and optional unit.</param>
/// <param name="detail">Optional supporting text displayed with the task.</param>
/// <param name="state">The lifecycle state to display.</param>
/// <param name="spinner">An optional alternate spinner for an active task.</param>
/// <param name="diagnostic">An optional diagnostic to display with the task.</param>
public sealed class ProgressDisplay(string title, TaskProgress progress,
    string? detail = null, TaskState state = TaskState.Running, Spinner? spinner = null, Diagnostic? diagnostic = null)
    : TaskDisplay(title, detail, state, spinner, diagnostic)
{
    /// <summary>Gets the captured progress with a known total.</summary>
    public TaskProgress Progress { get; } = progress.Total is not null
        ? progress : throw new ArgumentException("A progress display requires a known total.", nameof(progress));

    /// <inheritdoc />
    public override ComponentDescription ToDescription() => DescribeTask("progress-display", Progress.DescribeKnownTotal());
}

/// <summary>Presents an ordered set of tasks with an independently updatable view for each stage.</summary>
public sealed class StagesDisplay : IComponent
{
    private readonly ImmutableArray<View> _stages;
    private readonly ImmutableArray<TaskHandle> _tasks;

    /// <summary>Creates a staged presentation from a title and the task displays in order.</summary>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="stages">The task displays to capture in stage order.</param>
    public StagesDisplay(string title, params IEnumerable<TaskDisplay> stages)
    {
        ArgumentNullException.ThrowIfNull(title);
        ContentCapture.RequireSingleLine(title, nameof(title));
        ArgumentNullException.ThrowIfNull(stages);

        Title = title;
        _stages = [.. stages.Select(stage => new View(stage
            ?? throw new ArgumentException("A stage cannot be null.", nameof(stages))))];
        _tasks = [.. _stages.Select(stage => new TaskHandle(stage.Handle))];
    }

    /// <summary>Gets the title displayed above the stages.</summary>
    public string Title { get; }

    /// <summary>Gets the stage views whose handles become active when this component is mounted.</summary>
    public IReadOnlyList<View> Stages => _stages;

    /// <summary>Gets the typed handle for an existing stage. Mount the group before operating on the handle.</summary>
    /// <param name="index">The zero-based index of the stage.</param>
    /// <returns>The handle for that stage's mounted task.</returns>
    public TaskHandle StageAt(int index) => _tasks[index];

    /// <inheritdoc />
    public ComponentDescription ToDescription() => DescribeWithStages(ContentCapture.Describe(_stages));

    /// <summary>Captures the staged display using the supplied stage snapshots.</summary>
    internal ComponentDescription DescribeWithStages(PortableValue.Sequence stages) =>
        Description.Create("stages-display", ("title", new PortableValue.Text(Title)), ("stages", stages));
}
