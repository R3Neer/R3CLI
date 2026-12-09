using R3Cli;

internal static partial class ContractCases
{
    internal static void TaskCompletionReplacesSpinnerAndKeepsProgress()
    {
        using var writer = new TaskWriter();
        using var output = Output.Use(writer);
        var spinner = new Spinner([new Symbol("@")]);
        TaskHandle task = new ActivityDisplay("Checking", spinner: spinner).Show();
        Contains(writer.ToString(), "@ Checking");
        task.Update(new ProgressDisplay("Checking", new(7, 10, "files"),
            detail: "Keep this detail.", spinner: spinner));

        writer.Refuse = true;
        bool failed = false;
        try
        {
            task.Succeed();
        }
        catch (IOException)
        {
            failed = true;
        }
        Check(failed, "Finalization must report a failed write.");
        writer.Refuse = false;
        int offset = writer.GetStringBuilder().Length;
        task.Succeed();

        var final = writer.ToString()[offset..];
        Contains(final, "✓ Checking 7/10 files");
        Contains(final, "Keep this detail.");
        Excludes(final, "@");
        Reject(() => task.Fail(), "A completed task cannot be completed again.");
        Reject(() => task.Update(new ActivityDisplay("Too late")), "A completed task is closed.");
        IPresentationHandle presentation = task;
        presentation.Remove();
        Check(writer.ToString()[offset..] == final, "Removing a task preserves text already written to a log.");

        task = new ActivityDisplay("Checking failed delivery", detail: "Keep the title and detail.", spinner: spinner).Show();
        offset = writer.GetStringBuilder().Length;
        Reject(() => task.Fail(new TaskProgress(7)), "Final counts require a known total.");
        Check(writer.GetStringBuilder().Length == offset, "Invalid final counts must leave the display unchanged.");
        task.Fail(new TaskProgress(8, 10, "files"), new Diagnostic(DiagnosticLevel.Error, "File.Invalid", "Missing file."));
        var failedFinal = writer.ToString()[offset..];
        Contains(failedFinal, "\u00d7 Checking failed delivery 8/10 files");
        Contains(failedFinal, "Keep the title and detail.");
        Contains(failedFinal, "Missing file.");
        Excludes(failedFinal, "@");
    }

    internal static void TaskStagesShareTheirMountedLifetimeAndFinalState()
    {
        using var writer = new StringWriter();
        using var output = Output.Use(writer);
        var spinner = new Spinner([new Symbol("@")]);
        var stages = new StagesDisplay("Stages",
            new ActivityDisplay("Read", spinner: spinner),
            new ActivityDisplay("Check", spinner: spinner));
        var read = stages.StageAt(0);
        Reject(() => read.Fail(), "A reserved stage cannot complete before it is mounted.");

        var root = stages.Show();
        var check = stages.StageAt(1);
        read.Fail(new Diagnostic(DiagnosticLevel.Error, "File.Invalid", "Invalid manifest."));
        check.Cancel();
        var offset = writer.GetStringBuilder().Length;
        root.Update(stages);
        var snapshot = writer.ToString()[offset..];
        Contains(snapshot, "× Read");
        Contains(snapshot, "Invalid manifest.");
        Contains(snapshot, "– Check");
        Excludes(snapshot, "@");

        IPresentationHandle presentation = root;
        presentation.Close();
        presentation.Remove();
        Reject(() => check.Update(new ActivityDisplay("Too late")), "Removing the group invalidates its task handles.");
    }

    private sealed class TaskWriter : StringWriter
    {
        internal bool Refuse { get; set; }

        public override void WriteLine(string? value)
        {
            if (Refuse)
                throw new IOException("The fixture refuses writes.");
            base.WriteLine(value);
        }
    }
}
