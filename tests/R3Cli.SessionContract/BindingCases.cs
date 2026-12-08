using R3Cli;
using System.Text.Json;

internal static partial class ContractCases
{
    internal static void StagesExposeIndividuallyMountedViews()
    {
        using var writer = new StringWriter();
        using var scope = Output.Use(writer);
        var stages = new StagesDisplay(
            "Updating project",
            new ActivityDisplay("Resolve initial", state: TaskState.Running),
            new ProgressDisplay("Download initial", new TaskProgress(0, 2, "files"), state: TaskState.Pending));
        Check(stages.Stages.Count == 2, "Each supplied task must expose an ordered View.");

        var first = stages.Stages[0].Handle;
        var second = stages.Stages[1].Handle;
        Check(!ReferenceEquals(first, second), "Each stage must reserve a distinct View handle.");
        Reject(() => first.Update("Too early"), "A stage cannot update before its parent is mounted.");

        var root = stages.Show();
        var initial = writer.ToString();
        Contains(initial, "Resolve initial");
        Contains(initial, "Download initial");
        Check(initial.IndexOf("Resolve initial", StringComparison.Ordinal) <
              initial.IndexOf("Download initial", StringComparison.Ordinal), "Stage order must match constructor order.");

        var updated = first.Update(new ActivityDisplay("Resolve updated", state: TaskState.Succeeded));
        Check(ReferenceEquals(first, updated), "Updating a stage must preserve its handle.");
        second.Update(new ProgressDisplay("Download updated", new TaskProgress(1, 2, "files")));
        var before = writer.GetStringBuilder().Length;
        root.Update(new IComponent[] { stages });
        var snapshot = writer.ToString()[before..];
        Contains(snapshot, "Resolve updated");
        Contains(snapshot, "Download updated");
        Excludes(snapshot, "Resolve initial");
        Excludes(snapshot, "Download initial");

        root.Remove();
        Reject(() => first.Update("Removed first stage"), "Removing the parent must invalidate the first stage.");
        Reject(() => second.Update("Removed second stage"), "Removing the parent must invalidate the second stage.");
    }

    internal static void BoundFactoriesFollowStateAndKeepPresentationRoles()
    {
        using var writer = new ObservedWriter();
        using var scope = Output.Use(writer);
        var state = new State<int>(2);
        var text = Text.Bind(state, value => $"Text({value})");
        var subtext = Subtext.Bind(state, value => $"Sub({value})");
        var colored = ColoredText.Bind(state, "#123456", value => $"Paint({value})");
        var token = ColoredText.BindFromToken(state, "accent.foreground", value => $"Token({value})");
        var field = Field.Bind("Files", state, new TabLeader(8, new Symbol(".")));

        var inline = new Line(new IInlineContent[]
        {
            new Text("Inline "), text, new Text(" / "), subtext, new Text(" / "),
            colored, new Text(" / "), token,
        });
        Output.Show(new IComponent[] { inline, new Warning(text), field });
        AwaitOutput(writer, "Inline Text(2) / Sub(2) / Paint(2) / Token(2)", "! Text(2)", "Files...2");

        state.Value = 7;
        AwaitOutput(writer, "Inline Text(7) / Sub(7) / Paint(7) / Token(7)", "! Text(7)", "Files...7");
        Check(Describe(text).GetProperty("kind").GetString() == "text", "Text.Bind must keep the Text role.");
        Check(Describe(subtext).GetProperty("kind").GetString() == "subtext", "Subtext.Bind must keep the Subtext role.");
        var paint = Describe(colored);
        Check(paint.GetProperty("kind").GetString() == "colored-text", "ColoredText.Bind must keep its role.");
        Check(paint.GetProperty("colour").GetProperty("value").GetString() == "#123456",
              "The direct binding must retain its literal colour.");
        Check(Describe(token).GetProperty("colour").GetProperty("name").GetString() == "accent.foreground",
              "The bound token must be retained.");
        Check(Describe(field).GetProperty("separator").GetProperty("width").GetInt32() == 8,
              "The bound Field must retain its original TabLeader.");

        var values = new List<string> { "one" };
        var items = new State<List<string>>(values);
        Output.Show(new IComponent[] { Text.Bind(items, current => $"Mutable count {current.Count}") });
        AwaitOutput(writer, "Mutable count 1");
        values.Add("two");
        Excludes(writer.Snapshot(), "Mutable count 2");
        items.Value = values;
        AwaitOutput(writer, "Mutable count 2");
    }

    internal static void BoundJsonCapturesCurrentValueWithoutSubscribing()
    {
        var source = new State<int>(12);
        var builds = 0;
        var bound = View.Bind(source, value =>
        {
            Interlocked.Increment(ref builds);
            return new Text($"JSON value {value}");
        });
        var handle = bound.Handle;
        var first = Describe(bound);
        Check(first.GetProperty("kind").GetString() == "view", "A bound view exports a View description.");
        Check(first.GetProperty("children")[0].GetProperty("text").GetString() == "JSON value 12",
              "Export must capture the bound value.");
        Check(!first.TryGetProperty("handle", out _), "Export must not carry a View handle.");

        var buildsAfterExport = Volatile.Read(ref builds);
        source.Value = 25;
        Thread.Sleep(TimeSpan.FromMilliseconds(160));
        Check(Volatile.Read(ref builds) == buildsAfterExport, "Export must not install a state subscription.");
        var next = Describe(bound);
        Check(next.GetProperty("children")[0].GetProperty("text").GetString() == "JSON value 25",
              "A later export must capture the current value.");
        Check(first.GetProperty("children")[0].GetProperty("text").GetString() == "JSON value 12",
              "A serialized description must remain a snapshot.");
        Check(ReferenceEquals(handle, bound.Handle), "An export must not alter reserved View identity.");
    }

    internal static void ClosingBoundViewsFreezesContentWhenParentRepaints()
    {
        using var writer = new ObservedWriter();
        using var scope = Output.Use(writer);
        var state = new State<int>(12);
        var bound = View.Bind(state, value => new Field("Built", value));
        var handle = bound.Handle;
        var root = Output.Show(new IComponent[] { new Text("Initial parent"), bound });
        Output.Show(new IComponent[] { Field.Bind("Independent live", state) });
        AwaitOutput(writer, "Built: 12", "Independent live: 12");

        state.Value = 25;
        AwaitOutput(writer, "Built: 25", "Independent live: 25");
        Check(ReferenceEquals(handle, bound.Handle), "Builder refresh must not replace the outer handle.");

        handle.Close();
        state.Value = 99;
        AwaitOutput(writer, "Independent live: 99");
        var before = writer.Snapshot().Length;
        root.Update(new IComponent[] { new Text("Parent repaint"), bound });
        var later = AwaitOutput(writer, "Parent repaint");
        var repaint = later[before..];
        Contains(repaint, "Built: 25");
        Excludes(later, "Built: 99");
        Reject(() => handle.Update("Closed bound content"), "A closed bound View must remain closed.");
    }

    internal static void ReusingBindingAcrossSessionsPreservesIndependentLifetimes()
    {
        using var outerWriter = new ObservedWriter();
        using var innerWriter = new ObservedWriter();
        var state = new State<int>(1);
        var shared = Text.Bind(state, value => $"Shared value {value}");
        using var outer = Output.Use(outerWriter);
        var first = new View(new IComponent[] { shared });
        first.Show();
        using (Output.Use(innerWriter))
        {
            var second = new View(new IComponent[] { shared });
            second.Show();
            state.Value = 2;
            AwaitOutput(outerWriter, "Shared value 2");
            AwaitOutput(innerWriter, "Shared value 2");

            first.Handle.Close();
            var closedFirst = outerWriter.Snapshot();
            state.Value = 3;
            AwaitOutput(innerWriter, "Shared value 3");
            Check(outerWriter.Snapshot() == closedFirst, "Closing one placement must freeze only that placement.");
        }

        var closedInner = innerWriter.Snapshot();
        state.Value = 4;
        Thread.Sleep(TimeSpan.FromMilliseconds(160));
        Check(innerWriter.Snapshot() == closedInner, "Disposing the second session must stop its binding.");
        Excludes(outerWriter.Snapshot(), "Shared value 4");
    }

    internal static void RemovalAndReplacementDetachBoundContent()
    {
        using var writer = new ObservedWriter();
        var state = new State<int>(1);
        var removal = View.Bind(state, value => new Text($"Removal value {value}"));
        var replacement = View.Bind(state, value => new Text($"Replacement value {value}"));
        using (Output.Use(writer))
        {
            var removedRoot = removal.Show();
            replacement.Show();
            Output.Show(new IComponent[] { Field.Bind("Live until disposal", state) });
            AwaitOutput(writer, "Removal value 1", "Replacement value 1", "Live until disposal: 1");

            removedRoot.Remove();
            replacement.Handle.Update("Manual replacement");
            state.Value = 2;
            var active = AwaitOutput(writer, "Manual replacement", "Live until disposal: 2");
            Excludes(active, "Removal value 2");
            Excludes(active, "Replacement value 2");
        }

        var disposed = writer.Snapshot();
        state.Value = 3;
        Thread.Sleep(TimeSpan.FromMilliseconds(160));
        Check(writer.Snapshot() == disposed, "Disposing a session must stop still-active bindings.");
    }

    internal static void BoundTableCellsUseCurrentStateWithoutRepeatingColumnPresentation()
    {
        var status = new State<string>("construction");
        var columnCalls = 0;
        var formatCalls = 0;
        var column = Column.For<int>(
            "Status", index: 0,
            presentation: number =>
            {
                Interlocked.Increment(ref columnCalls);
                return (IInlineContent)Text.Bind(status, current =>
                {
                    Interlocked.Increment(ref formatCalls);
                    return $"Cell {number}: {current}";
                });
            });
        var table = new Table(new[] { column }, new Row(42));
        Check(Volatile.Read(ref columnCalls) == 1, "The table must capture Column.Presentation once per cell.");

        status.Value = "before mount";
        var beforeMount = Describe(table);
        Check(CellText(beforeMount) == "Cell 42: before mount", "Unplaced exports must use the current bound value.");
        var formatted = Volatile.Read(ref formatCalls);
        status.Value = "first shown";
        Thread.Sleep(TimeSpan.FromMilliseconds(160));
        Check(Volatile.Read(ref formatCalls) == formatted, "Exporting a table must not subscribe its bound cells.");

        using var writer = new ObservedWriter();
        using var scope = Output.Use(writer);
        var root = table.Show();
        var initial = AwaitOutput(writer, "Cell 42: first shown");
        Excludes(initial, "Cell 42: construction");
        Excludes(initial, "Cell 42: before mount");

        status.Value = "after mount";
        AwaitOutput(writer, "Cell 42: after mount");
        Check(CellText(Describe(table)) == "Cell 42: after mount", "A mounted table exports the latest bound value.");
        Check(CellText(beforeMount) == "Cell 42: before mount", "An earlier export must remain a snapshot.");
        Check(Volatile.Read(ref columnCalls) == 1, "A cell refresh or an export must not re-run Column.Presentation.");

        root.Remove();
        var previousOutput = writer.Snapshot();
        formatted = Volatile.Read(ref formatCalls);
        status.Value = "after removal";
        Thread.Sleep(TimeSpan.FromMilliseconds(160));
        Check(writer.Snapshot() == previousOutput, "A removed table must not react to its bound cell.");
        Check(Volatile.Read(ref formatCalls) == formatted, "Export must not leave a second subscription after removal.");
        Check(CellText(Describe(table)) == "Cell 42: after removal", "A detached table can still export the current value.");
        Check(Volatile.Read(ref columnCalls) == 1, "Export after removal must reuse the captured cell.");

        static string? CellText(JsonElement tableDescription) =>
            tableDescription.GetProperty("rows")[0][0].GetProperty("text").GetString();
    }
}
