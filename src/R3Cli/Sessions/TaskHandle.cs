using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Updates and completes a task in its mounted view.</summary>
public sealed class TaskHandle : IPresentationHandle
{
    private readonly ViewHandle _view;

    /// <summary>Creates a typed handle for the existing view reserved for a task.</summary>
    internal TaskHandle(ViewHandle view) => _view = view;

    /// <summary>Replaces the task display while preserving its mounted identity.</summary>
    public void Update(TaskDisplay display)
    {
        ArgumentNullException.ThrowIfNull(display);
        Session.UpdateTask(_view, display);
    }

    /// <summary>Shows the succeeded marker and freezes the task at its last reported progress.</summary>
    public void Succeed() => Session.FinishTask(_view, TaskState.Succeeded, null);

    /// <summary>Shows the succeeded marker and final counts as one update.</summary>
    /// <param name="progress">The final counts with a known total.</param>
    public void Succeed(TaskProgress progress) => Session.FinishTask(_view, TaskState.Succeeded, null, progress);

    /// <summary>Shows the failed marker and freezes the task with its latest progress and optional diagnostic.</summary>
    /// <param name="diagnostic">The replacement diagnostic, or null to retain the current one.</param>
    public void Fail(Diagnostic? diagnostic = null) => Session.FinishTask(_view, TaskState.Failed, diagnostic);

    /// <summary>Shows the failed marker and final counts as one update.</summary>
    /// <param name="progress">The final counts with a known total.</param>
    /// <param name="diagnostic">The replacement diagnostic, or null to retain the current one.</param>
    public void Fail(TaskProgress progress, Diagnostic? diagnostic = null) =>
        Session.FinishTask(_view, TaskState.Failed, diagnostic, progress);

    /// <summary>Shows the cancelled marker and freezes the task at its last reported progress.</summary>
    public void Cancel() => Session.FinishTask(_view, TaskState.Cancelled, null);

    /// <summary>Shows the cancelled marker and final counts as one update.</summary>
    /// <param name="progress">The final counts with a known total.</param>
    public void Cancel(TaskProgress progress) => Session.FinishTask(_view, TaskState.Cancelled, null, progress);

    /// <inheritdoc />
    public void Close() => _view.Close();

    /// <inheritdoc />
    public void Remove() => _view.Remove();

    private OutputSession Session =>
        _view.Owner ?? throw new InvalidOperationException("The view has not been mounted.");
}
