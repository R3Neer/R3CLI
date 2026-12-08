using R3Cli;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;

(string Name, Action Run)[] cases =
[
    ("Reserved handles and retained views", ReservedHandlesAndRetainedViews),
    ("Views inside sections", ViewsInsideSections),
    ("Discarding and removing descendants", DiscardingAndRemovingDescendants),
    ("Closing freezes a subtree", ClosingFreezesSubtree),
    ("Duplicate placement and cycles fail atomically", DuplicatePlacementAndCycles),
    ("Nested scopes and handle ownership", NestedScopesAndHandleOwnership),
    ("Concurrent placement has one winner", ConcurrentPlacementHasOneWinner),
    ("A failed write leaves the View available", FailedWriteLeavesViewAvailable),
    ("Theme selection from the host background", ThemeMatchesHostBackground),
    ("Neutral theme for missing or unsuitable background", NeutralThemeForUnavailableOrUnsuitableBackground),
    ("Explicit theme, token override and invalid RGB", ExplicitThemeAndTokenOverrideTakePrecedence),
    ("Stages expose individually mounted views", StagesExposeIndividuallyMountedViews),
    ("Bound factories follow state and keep presentation roles", BoundFactoriesFollowStateAndKeepPresentationRoles),
    ("Bound JSON captures without subscribing", BoundJsonCapturesCurrentValueWithoutSubscribing),
    ("Closed bound views remain frozen during parent repaint", ClosingBoundViewsFreezesContentWhenParentRepaints),
    ("Bindings can be reused across sessions", ReusingBindingAcrossSessionsPreservesIndependentLifetimes),
    ("Removal, replacement and disposal detach bindings", RemovalAndReplacementDetachBoundContent),
    ("Bound table cells capture and refresh the current state", BoundTableCellsUseCurrentStateWithoutRepeatingColumnPresentation),
    ("Help configures and selects sections without changing the source", HelpConfigureAndSelectionPreservePageContracts),
    ("Structured primitive and tagged values round-trip exactly", StructuredPlainTaggedValuesRoundTripExactly),
    ("Schemas reject mistypes and require local resolution", StructuredSchemaRejectsMistypesAndRequiresLocalResolution),
    ("Structured variants select their declared case", StructuredVariantsSelectOnlyTheDeclaredCase),
    ("Structured tables retain original and hidden fields", StructuredTableRetainsOriginalRowsAndHiddenFields),
    ("Structured trees preserve node fields and child order", StructuredTreePreservesNodeFieldsAndChildOrder),
];

var failures = 0;
foreach (var (name, run) in cases)
{
    try
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}{Environment.NewLine}{exception}");
    }
}

Console.WriteLine($"{cases.Length - failures}/{cases.Length} session contracts passed");
return failures == 0 ? 0 : 1;

static void ReservedHandlesAndRetainedViews()
{
    using var writer = new StringWriter();
    using var scope = Output.Use(writer);
    var leaf = new View("Leaf initial");
    var group = new View(new IComponent[] { leaf });
    var reserved = group.Handle;
    var leafHandle = leaf.Handle;

    Check(ReferenceEquals(reserved, group.Handle), "View must reserve a stable handle at construction.");
    Check(!ReferenceEquals(reserved, leafHandle), "Each explicit View reserves its own identity.");
    Reject(() => leafHandle.Update("Too early"), "A handle cannot update before Show.");
    Check(writer.ToString().Length == 0, "Construction and a rejected update must not print.");

    var root = group.Show();
    Check(!ReferenceEquals(root, reserved), "Show returns a separate root handle.");
    Check(ReferenceEquals(reserved, group.Handle), "Show must mount the reserved handle.");
    Check(ReferenceEquals(leafHandle, leafHandle.Update("Leaf current")), "Update returns its handle.");

    var before = writer.GetStringBuilder().Length;
    var updatedRoot = root.Update(new IComponent[] { new Text("New heading"), group });
    Check(ReferenceEquals(root, updatedRoot), "Updating the root must retain its identity.");
    var snapshot = writer.ToString()[before..];
    Contains(snapshot, "New heading");
    Contains(snapshot, "Leaf current");
    Excludes(snapshot, "Leaf initial");
    Check(ReferenceEquals(leafHandle, leaf.Handle), "Retaining the group preserves descendant handles.");
}

static void ViewsInsideSections()
{
    using var writer = new StringWriter();
    using var scope = Output.Use(writer);
    var nested = new View("Nested initial");
    var section = new Section("Container", new IComponent[] { nested });
    var root = Output.Show(new IComponent[] { section });

    Contains(writer.ToString(), "Container");
    Contains(writer.ToString(), "Nested initial");
    var handle = nested.Handle;
    Check(ReferenceEquals(handle, handle.Update("Nested current")), "The View under Section must be mounted.");

    var before = writer.GetStringBuilder().Length;
    root.Update(new IComponent[] { section });
    var snapshot = writer.ToString()[before..];
    Contains(snapshot, "Container");
    Contains(snapshot, "Nested current");
    Excludes(snapshot, "Nested initial");

    root.Update("Without the section");
    var committed = writer.ToString();
    Reject(() => handle.Update("Discarded child"), "Dropping the section invalidates its nested View.");
    Check(writer.ToString() == committed, "A removed nested handle must not write.");
}

static void DiscardingAndRemovingDescendants()
{
    using var writer = new StringWriter();
    using var scope = Output.Use(writer);
    var discardedLeaf = new View("Discarded leaf");
    var discarded = new View(new IComponent[] { discardedLeaf });
    var retainedLeaf = new View("Retained leaf");
    var retained = new View(new IComponent[] { retainedLeaf });
    var root = Output.Show(new IComponent[] { discarded, retained });

    root.Update(new IComponent[] { retained });
    var snapshot = writer.ToString();
    Reject(() => discarded.Handle.Update("Cannot update the discarded View"), "Discarded View still mounted.");
    Reject(() => discardedLeaf.Handle.Update("Cannot update a discarded descendant"), "Dropped subtree remains active.");
    Reject(() => discarded.Show(), "A discarded View cannot start a second placement lifetime.");
    Check(writer.ToString() == snapshot, "Discarded View operations must not write.");

    retainedLeaf.Handle.Update("Retained descendant current");
    Contains(writer.ToString(), "Retained descendant current");
    snapshot = writer.ToString();
    retained.Handle.Remove();
    retained.Handle.Remove();
    Reject(() => retained.Handle.Update("Cannot update a removed View"), "Removed View still mounted.");
    Reject(() => retainedLeaf.Handle.Update("Cannot update a removed descendant"), "Removed subtree remains active.");
    Check(writer.ToString() == snapshot, "Stable Remove preserves already emitted text and writes no replacement.");
}

static void ClosingFreezesSubtree()
{
    using var writer = new StringWriter();
    using var scope = Output.Use(writer);
    var frozenLeaf = new View("Frozen leaf initial");
    var frozen = new View(new IComponent[] { new Text("Frozen group"), frozenLeaf });
    var live = new View("Live sibling initial");
    var root = Output.Show(new IComponent[] { frozen, live });

    frozenLeaf.Handle.Update("Frozen leaf current");
    var snapshot = writer.ToString();
    frozen.Handle.Close();
    frozen.Handle.Close();
    Reject(() => frozen.Handle.Update("Cannot change a closed View"), "Closed View allowed an update.");
    Reject(() => frozenLeaf.Handle.Update("Cannot change a frozen descendant"), "Closed subtree allowed an update.");
    Check(writer.ToString() == snapshot, "Close must freeze without replacing the displayed content.");

    live.Handle.Update("Live sibling current");
    var before = writer.GetStringBuilder().Length;
    root.Update(new IComponent[] { live, frozen });
    var reordered = writer.ToString()[before..];
    Contains(reordered, "Frozen leaf current");
    Excludes(reordered, "Frozen leaf initial");
    Contains(reordered, "Live sibling current");
    Check(reordered.IndexOf("Live sibling current", StringComparison.Ordinal) <
          reordered.IndexOf("Frozen leaf current", StringComparison.Ordinal),
          "An active ancestor can move a retained closed group without changing its content.");

    snapshot = writer.ToString();
    frozen.Handle.Remove();
    Reject(() => frozenLeaf.Handle.Update("Removed frozen descendant"), "A removed closed descendant still accepts updates.");
    Check(writer.ToString() == snapshot, "Removing a closed group in stable output preserves history.");
}

static void DuplicatePlacementAndCycles()
{
    using var writer = new StringWriter();
    using var scope = Output.Use(writer);
    var duplicate = new View("Duplicate candidate");
    var wrapper = new View(new IComponent[] { duplicate });

    Reject(
        () => Output.Show(new IComponent[] { new Text("Do not write invalid Show"), wrapper, duplicate }),
        "A fresh View appeared twice in one Show.");
    Check(writer.ToString().Length == 0, "Duplicate placement must fail before writing earlier content.");

    var mountedRoot = wrapper.Show();
    var otherRoot = Output.Show("Other root");
    var snapshot = writer.ToString();
    Reject(
        () => otherRoot.Update(new IComponent[] { new Text("Do not write invalid Update"), duplicate }),
        "A mounted View was moved to a different root.");
    Reject(
        () => duplicate.Handle.Update(new IComponent[] { new Text("Do not write the cycle"), wrapper }),
        "An ancestor View was accepted within its own descendant.");
    Check(writer.ToString() == snapshot, "Rejected updates must leave stable output unchanged.");

    duplicate.Handle.Update("Mounted child after failure");
    Contains(writer.ToString(), "Mounted child after failure");
    otherRoot.Update("Other root after failure");
    Contains(writer.ToString(), "Other root after failure");
    mountedRoot.Close();
}

static void NestedScopesAndHandleOwnership()
{
    using var outerWriter = new StringWriter();
    using var innerWriter = new StringWriter();
    RejectWithoutScope(() => Output.Show("No default scope"));

    using var outer = Output.Use(outerWriter);
    var outerView = new View("Outer initial");
    var outerRoot = outerView.Show();
    ViewHandle innerRoot;
    using (var inner = Output.Use(innerWriter))
    {
        innerRoot = Output.Show("Inner initial");
        Reject(() => outer.Dispose(), "Out-of-order Dispose must be rejected.");
        Output.Show("Inner still active after rejected dispose");
        Contains(innerWriter.ToString(), "Inner still active");
        Excludes(outerWriter.ToString(), "Inner still active");

        var previousInner = innerWriter.ToString();
        outerView.Handle.Update("Outer handle from inner scope");
        Contains(outerWriter.ToString(), "Outer handle from inner scope");
        Check(innerWriter.ToString() == previousInner, "Changing the default cannot retarget an existing handle.");

        var previousOuter = outerWriter.ToString();
        Reject(
            () => Output.Show(new IComponent[] { new Text("Do not write foreign View"), outerView }),
            "The same View was accepted in a second session.");
        Check(innerWriter.ToString() == previousInner, "Cross-session Show leaked into the inner writer.");
        Check(outerWriter.ToString() == previousOuter, "Cross-session Show modified the original writer.");
    }

    var closedInner = innerWriter.ToString();
    Reject(() => innerRoot.Update("Cannot revive disposed session"), "A disposed handle stayed writable.");
    Check(innerWriter.ToString() == closedInner, "Updating a disposed handle must not write.");

    Output.Show("Outer scope restored");
    Contains(outerWriter.ToString(), "Outer scope restored");
    Excludes(innerWriter.ToString(), "Outer scope restored");
    outer.Dispose();
    outer.Dispose();

    var closedOuter = outerWriter.ToString();
    Reject(() => outerRoot.Update("Cannot write to disposed outer"), "A disposed outer handle stayed writable.");
    RejectWithoutScope(() => Output.Show("Default scope removed"));
    Check(outerWriter.ToString() == closedOuter, "Disposal must not append text.");
    outerWriter.WriteLine("Caller still owns the writer");
    Contains(outerWriter.ToString(), "Caller still owns the writer");
}

static void ConcurrentPlacementHasOneWinner()
{
    var shared = new View("Shared placement");
    using var start = new Barrier(2);
    using var finished = new Barrier(2);
    var first = Task.Factory.StartNew(AttemptPlacement, TaskCreationOptions.LongRunning);
    var second = Task.Factory.StartNew(AttemptPlacement, TaskCreationOptions.LongRunning);
    Task.WaitAll(first, second);

    var results = new[] { first.Result, second.Result };
    Check(results.Count(result => result.Placed) == 1, "Exactly one session must place a shared View.");
    Contains(results.Single(result => result.Placed).Output, "Shared placement");
    Check(results.Single(result => !result.Placed).Output.Length == 0,
          "The losing session must not write.");

    (bool Placed, string Output) AttemptPlacement()
    {
        using var writer = new StringWriter();
        using var scope = Output.Use(writer);
        Check(start.SignalAndWait(TimeSpan.FromSeconds(10)), "The other placement attempt did not start.");
        var placed = false;
        try
        {
            shared.Show();
            placed = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            // The losing attempt is a placement error.
        }
        Check(finished.SignalAndWait(TimeSpan.FromSeconds(10)), "The other placement attempt did not finish.");
        return (placed, writer.ToString());
    }
}

static void FailedWriteLeavesViewAvailable()
{
    var view = new View("Place after I/O failure");
    using (var unwritable = new RefusingWriter())
    using (Output.Use(unwritable))
    {
        try
        {
            view.Show();
            throw new Exception("Show must propagate the writer failure.");
        }
        catch (IOException)
        {
            Check(unwritable.GetStringBuilder().Length == 0, "The fixture must fail before writing.");
        }
    }

    using var writer = new StringWriter();
    using var scope = Output.Use(writer);
    view.Show();
    Contains(writer.ToString(), "Place after I/O failure");
}

static void ThemeMatchesHostBackground()
{
    var defaults = LoadThemeConfig();

    var mocha = defaults.WithTerminalBackground("#1E1E2E");
    var latte = defaults.WithTerminalBackground("#eff1f5");
    var dark = RenderThemeSample(mocha);
    var light = RenderThemeSample(latte);

    Check(HasRgb(dark, 38, "205;214;244"), "Mocha body must use #CDD6F4.");
    Check(HasRgb(dark, 48, "49;50;68"), "Mocha local block must use #313244.");
    Check(HasRgb(light, 38, "76;79;105"), "Latte body must use #4C4F69.");
    Check(HasRgb(light, 48, "230;233;239"), "Latte local block must use #E6E9EF.");
    Check(!HasRgb(dark, 48, "30;30;46"), "Selected reference RGB is not a general background fill.");
    Check(!HasRgb(light, 48, "239;241;245"), "Selected reference RGB is not a general background fill.");
}

static void NeutralThemeForUnavailableOrUnsuitableBackground()
{
    var defaults = LoadThemeConfig();
    var mocha = defaults.WithTerminalBackground("#1e1e2e");
    var unanswered = RenderThemeSample(mocha.WithTerminalBackground(null));
    var unsuitable = RenderThemeSample(mocha.WithTerminalBackground("#777777"));

    foreach (var sample in new[] { unanswered, unsuitable, RenderThemeSample(defaults) })
    {
        Contains(sample, "Message sample");
        Contains(sample, "Local block");
        Check(!Regex.IsMatch(sample, @"\x1b\[(?:[0-9]+;)*(?:38|48);"),
              "The neutral theme must preserve the terminal foreground and background.");
    }
    Check(HasRgb(RenderThemeSample(mocha), 38, "205;214;244"),
          "Deriving the neutral configurations must not mutate the configured dark background.");
}

static void ExplicitThemeAndTokenOverrideTakePrecedence()
{
    var configuration = LoadThemeConfig(
        """
        theme = "catppuccin-latte"

        [tokens]
        "warning.symbol.foreground" = "#123456"
        """);
    var withBackground = configuration.WithTerminalBackground("#1e1e2e");
    var baseline = RenderThemeSample(withBackground);

    Check(HasRgb(baseline, 38, "76;79;105"), "The explicit Latte theme must win over the dark host background.");
    Check(HasRgb(baseline, 38, "18;52;86"), "The user warning token must override the selected preset.");
    Check(!HasRgb(baseline, 38, "153;98;20"), "The overridden preset warning token must not appear.");
    foreach (var invalid in new[] { "#123", "#12GG56", "not a colour" })
        Reject(() => withBackground.WithTerminalBackground(invalid), $"Accepted malformed RGB '{invalid}'.");
    Check(RenderThemeSample(withBackground) == baseline, "Rejecting RGB must preserve the existing configuration.");

    var automatic = LoadThemeConfig().WithTerminalBackground("#eff1f5");
    Reject(() => automatic.WithTerminalBackground("#xyzxyz"), "Automatic configuration accepted malformed RGB.");
    Check(HasRgb(RenderThemeSample(automatic), 38, "76;79;105"),
          "Rejecting RGB must preserve the existing automatically selected theme.");
}

static OutputConfiguration LoadThemeConfig(string extraSettings = "")
{
    var directory = Directory.CreateTempSubdirectory("r3cli theme settings ");
    var path = Path.Combine(directory.FullName, "appearance settings.toml");
    try
    {
        File.WriteAllText(path, "[output]\ncolour = \"always\"\n" + extraSettings);
        return OutputConfiguration.Load(path);
    }
    finally
    {
        File.Delete(path);
        directory.Delete();
    }
}

static string RenderThemeSample(OutputConfiguration configuration)
{
    using var writer = new StringWriter();
    using (Output.Use(writer, configuration))
        Output.Show(new IComponent[] { new Warning("Message sample"), new LiteralBlock("Local block") });
    return writer.ToString();
}

static bool HasRgb(string sample, int plane, string channels) =>
    Regex.IsMatch(sample, $@"\x1b\[(?:[0-9]+;)*{plane};2;{channels}(?:;[0-9]+)*m");

static void StagesExposeIndividuallyMountedViews()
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

static void BoundFactoriesFollowStateAndKeepPresentationRoles()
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

static void BoundJsonCapturesCurrentValueWithoutSubscribing()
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

static void ClosingBoundViewsFreezesContentWhenParentRepaints()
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

static void ReusingBindingAcrossSessionsPreservesIndependentLifetimes()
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

static void RemovalAndReplacementDetachBoundContent()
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

static void BoundTableCellsUseCurrentStateWithoutRepeatingColumnPresentation()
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

static void HelpConfigureAndSelectionPreservePageContracts()
{
    var syntax = new SyntaxSequence(new IInlineContent[]
    {
        new Command("modpack project use"),
        new Optional(new ArgumentName("profile")),
        new Alternatives(new IInlineContent[]
        {
            new OptionName("local"),
            new Repeated(new ArgumentName("tag")),
        }),
    });
    var page = new Help(
        "Use a saved project.",
        new UsageSection(new Line(new IInlineContent[] { syntax })),
        new OptionsSection("Primary option."),
        new ExamplesSection("modpack project use demo"));
    var calls = 0;
    var configured = page.Configure(builder =>
    {
        calls++;
        builder.AddContent("options", "Extra option.");
        builder.AddContent("notes", "Application note.");
        builder.AddSection(new FixtureHelpSection("detail-one", "Detail One", "First detail."), after: "options");
        builder.AddSection(new FixtureHelpSection("detail-two", "Detail Two", "Second detail."), after: "options");
    });

    Check(page.Sections.Select(section => section.Id).SequenceEqual(["usage", "options", "examples"]),
          "Customizing Help must not mutate the source page.");
    Check(configured.Sections.Select(section => section.Id).SequenceEqual(
              ["usage", "options", "detail-one", "detail-two", "examples", "notes"]),
          "Custom sections after one anchor keep insertion order, and Notes can be activated.");
    Check(page.SelectSections().Sections.Select(section => section.Id).SequenceEqual(
              page.Sections.Select(section => section.Id)), "No selection returns the whole Help page.");

    var selected = configured.SelectSections("examples", "options", "examples");
    Check(selected.Sections.Select(section => section.Id).SequenceEqual(["options", "examples"]),
          "Selection must deduplicate and preserve original page order.");
    Check(calls == 1, "Selecting Help must not rerun configuration.");
    var selectedJson = Describe(selected);
    Check(!selectedJson.TryGetProperty("description", out _), "Selected Help exports no introduction.");
    Reject(() => configured.SelectSections("parameters"), "Selecting an absent section must fail.");
    Reject(() => configured.Configure(builder => builder.AddContent("unknown", "Invalid")),
           "Adding to an unknown section must fail.");
    Reject(() => configured.Configure(builder =>
               builder.AddSection(new FixtureHelpSection("example", "Example", "Missing anchor"),
                                  after: "unknown")), "A new section must name an existing anchor.");
    Reject(() => configured.Configure(builder =>
               builder.AddSection(new FixtureHelpSection("options", "Extra options", "Duplicate"))),
           "A new section must not reuse an existing identifier.");

    using var writer = new StringWriter();
    using var scope = Output.Use(writer);
    configured.Show();
    var completeText = writer.ToString();
    Contains(completeText, "Use a saved project.");
    Contains(completeText, "modpack project use [<profile>] --local | <tag>...");
    Contains(completeText, "Primary option.");
    Contains(completeText, "Extra option.");
    Contains(completeText, "First detail.");
    Contains(completeText, "Second detail.");
    Contains(completeText, "Application note.");
    var before = writer.GetStringBuilder().Length;
    selected.Show();
    var selectedText = writer.ToString()[before..];
    Contains(selectedText, "Options");
    Contains(selectedText, "Examples");
    Excludes(selectedText, "Use a saved project.");
    Excludes(selectedText, "Usage");
    Excludes(selectedText, "Application note.");
}

static void StructuredPlainTaggedValuesRoundTripExactly()
{
    var fraction = Math.BitIncrement(1.0);
    var plainValue = ResultRecord(
        ("Largest", new PortableValue.Integer(long.MaxValue)),
        ("Smallest", new PortableValue.Integer(long.MinValue)),
        ("precision", new PortableValue.Float64(fraction)),
        ("flag", new PortableValue.Boolean(true)),
        ("unset", new PortableValue.Null()),
        ("kind", new PortableValue.Text("ordinary record")),
        ("ordered", new PortableValue.Sequence([
            new PortableValue.Text("first"), new PortableValue.Text("second"), new PortableValue.Text("first")
        ])));
    var plain = new StructuredResult(plainValue);
    var envelope = ReadResultEnvelope(plain);
    Check(envelope.GetProperty("version").GetInt32() == 1, "The portable envelope must declare version 1.");
    Check(!envelope.TryGetProperty("schema", out _), "Untyped data must not acquire an inferred schema.");
    var data = envelope.GetProperty("data");
    Check(data.GetProperty("Largest").GetRawText() == "9223372036854775807", "Int64.MaxValue lost precision.");
    Check(data.GetProperty("Smallest").GetInt64() == long.MinValue, "Int64.MinValue lost precision.");
    Check(data.GetProperty("precision").GetDouble() == fraction, "A finite double must round-trip exactly.");
    Check(data.GetProperty("flag").GetBoolean(), "The boolean was not preserved.");
    Check(data.GetProperty("unset").ValueKind == JsonValueKind.Null, "The explicit null was lost.");
    Check(data.GetProperty("ordered").EnumerateArray().Select(value => value.GetString())
              .SequenceEqual(["first", "second", "first"]), "Array order and repetitions must be preserved.");
    Check(StructuredResult.FromJson(plain.ToJson()).Data is PortableValue.Record plainDecoded &&
          plainDecoded.Fields["kind"] is PortableValue.Text { Value: "ordinary record" } &&
          plainDecoded.Fields["Largest"] is PortableValue.Integer { Value: long.MaxValue },
          "An ordinary kind field must not infer a variant or change numeric types.");

    var semantic = new StructuredResult(new PortableValue.Semantic("bytesize", new PortableValue.Integer(2048)));
    var semanticData = ReadResultEnvelope(semantic).GetProperty("data");
    Check(semanticData.GetProperty("$type").GetString() == "bytesize" &&
          semanticData.GetProperty("value").GetInt64() == 2048, "An undeclared semantic value must carry its tag.");
    Check(StructuredResult.FromJson(semantic.ToJson()).Data is
          PortableValue.Semantic { Type: "bytesize", Value: PortableValue.Integer { Value: 2048 } },
          "The tag must decode to ByteSize's semantic representation.");

    var reserved = new StructuredResult(ResultRecord(
        ("$type", new PortableValue.Text("bytesize")), ("value", new PortableValue.Integer(2048))));
    var escaped = ReadResultEnvelope(reserved).GetProperty("data");
    Check(escaped.GetProperty("$type").GetString() == "record", "The exact reserved record shape must be escaped.");
    Check(escaped.GetProperty("value").GetProperty("$type").GetString() == "bytesize",
          "Escaping a record must preserve the application's original keys and values.");
    Check(StructuredResult.FromJson(reserved.ToJson()).Data is PortableValue.Record ordinary &&
          ordinary.Fields["$type"] is PortableValue.Text { Value: "bytesize" } &&
          ordinary.Fields["value"] is PortableValue.Integer { Value: 2048 },
          "The escaped ordinary record must not decode as a semantic value.");
}

static void StructuredSchemaRejectsMistypesAndRequiresLocalResolution()
{
    var integer = ResultSchema.Parse("""{"type":"integer"}""");
    RejectStructured(
        () => new StructuredResult(new PortableValue.Text("42"), integer).ToJson(),
        "Writing a string through an integer schema must fail.");
    RejectStructured(
        () => StructuredResult.FromJson("""{"version":1,"schema":{"type":"integer"},"data":"42"}"""),
        "Reading a string through an integer schema must fail.");
    RejectStructured(
        () => StructuredResult.FromJson(
            """{"version":1,"schema":{"type":"bytesize"},"data":{"$type":"duration","value":2048}}"""),
        "A tagged value must agree with the inline field schema.");
    RejectStructured(
        () => StructuredResult.FromJson("""{"version":1,"data":{"$type":"unknown","value":0}}"""),
        "An unknown reserved tag must fail instead of being decoded as an ordinary record.");
    RejectStructured(
        () => StructuredResult.FromJson("""{"version":1,"data":9223372036854775808}"""),
        "An out-of-range untyped integer must not silently become float64.");

    var nullableField =
        """{"type":"record","fields":{"name":{"type":"nullable","value":{"type":"string"}}}}""";
    RejectStructured(
        () => StructuredResult.FromJson($$$"""{"version":1,"schema":{{{nullableField}}},"data":{}}"""),
        "A nullable field still requires explicit presence.");
    var nulled = StructuredResult.FromJson(
        $$$"""{"version":1,"schema":{{{nullableField}}},"data":{"name":null}}""");
    Check(nulled.Data is PortableValue.Record withNull && withNull.Fields["name"] is PortableValue.Null,
          "The explicit nullable field must preserve null.");
    RejectStructured(
        () => ResultSchema.Parse("""{"type":"record","fields":{},"optional":["undeclared"]}"""),
        "An optional field must be declared in its record schema.");

    var union = """{"type":"union","options":[{"type":"integer"},{"type":"bytesize"}]}""";
    RejectStructured(
        () => StructuredResult.FromJson($$"""{"version":1,"schema":{{union}},"data":1}"""),
        "A positive integer matching both alternatives must not be resolved by option order.");
    var unambiguous = StructuredResult.FromJson($$"""{"version":1,"schema":{{union}},"data":-1}""");
    Check(unambiguous.Data is PortableValue.Integer { Value: -1 },
          "A unique union alternative must be selected by value.");

    const string schemaId = "urn:r3cli-test:bytes:v1";
    const string byIdJson = """{"version":1,"schema":"urn:r3cli-test:bytes:v1","data":2048}""";
    RejectStructured(() => StructuredResult.FromJson(byIdJson), "Schema identifiers require a local resolver.");
    RejectStructured(() => StructuredResult.FromJson(byIdJson, _ => null), "An unknown schema ID must fail.");
    RejectStructured(
        () => new StructuredResult(new PortableValue.Integer(2048), SchemaId: schemaId).ToJson(),
        "Writing by schema ID requires its resolved schema for validation.");

    var bytes = ResultSchema.Parse("""{"type":"bytesize"}""");
    var resolvedId = "";
    var resolved = StructuredResult.FromJson(byIdJson, identifier =>
    {
        resolvedId = identifier;
        return identifier == schemaId ? bytes : null;
    });
    Check(resolvedId == schemaId && resolved.SchemaId == schemaId, "The local resolver must receive the original ID.");
    Check(resolved.Data is PortableValue.Semantic { Type: "bytesize", Value: PortableValue.Integer { Value: 2048 } },
          "The resolved schema must be applied to the data.");
    var reencoded = ReadResultEnvelope(resolved);
    Check(reencoded.GetProperty("schema").GetString() == schemaId &&
          reencoded.GetProperty("data").GetInt64() == 2048, "Re-encoding must preserve the schema ID and typed number.");
}

static void StructuredVariantsSelectOnlyTheDeclaredCase()
{
    var schema = ResultSchema.Parse(
        """
        {
          "type":"variant",
          "cases":{
            "completed":{"type":"record","fields":{"files":{"type":"sequence","items":{"type":"string"}}}},
            "unavailable":{"type":"record","fields":{"path":{"type":"string"},"reason":{"type":"string"}}}
          }
        }
        """);
    var completed = new StructuredResult(
        new PortableValue.Variant("completed", ResultRecord(("files", new PortableValue.Sequence([])))), schema);
    var empty = ReadResultEnvelope(completed).GetProperty("data");
    Check(empty.GetProperty("kind").GetString() == "completed" && empty.GetProperty("files").GetArrayLength() == 0,
          "An empty successful variant must retain its discriminator and empty files.");

    var unavailable = new StructuredResult(new PortableValue.Variant("unavailable", ResultRecord(
        ("path", new PortableValue.Text("projects/demo")), ("reason", new PortableValue.Text("Missing root")))), schema);
    var decoded = StructuredResult.FromJson(unavailable.ToJson()).Data;
    Check(decoded is PortableValue.Variant { Kind: "unavailable", Fields: var payload } &&
          payload.Fields["path"] is PortableValue.Text { Value: "projects/demo" } &&
          payload.Fields["reason"] is PortableValue.Text { Value: "Missing root" },
          "Variant decoding must use its selected payload instead of guessing a record shape.");
    RejectStructured(
        () => new StructuredResult(new PortableValue.Variant("unknown", ResultRecord()), schema).ToJson(),
        "An undeclared variant cannot be encoded.");
    RejectStructured(
        () => new StructuredResult(new PortableValue.Variant("unavailable", ResultRecord(
            ("files", new PortableValue.Sequence([])))), schema).ToJson(),
        "The fields of one variant must not satisfy another variant.");
}

static void StructuredTableRetainsOriginalRowsAndHiddenFields()
{
    var column = Column.For<ByteSize>("Visible size label", field: "size",
        presentation: _ => (IInlineContent)new Text("Custom presentation size"));
    var row = Row.FromFields(new Dictionary<string, object?>
    {
        ["Name"] = "demo.jar",
        ["size"] = new ByteSize(2048),
        ["hidden"] = true,
    });
    var table = new Table(new[] { column }, row);
    var visual = Describe(table);
    Check(visual.GetProperty("rows")[0][0].GetProperty("text").GetString() == "Custom presentation size",
          "The fixture must display something different from the original ByteSize.");

    var untyped = ReadResultEnvelope(StructuredResult.FromTable(table)).GetProperty("data")[0];
    Check(untyped.GetProperty("size").GetProperty("$type").GetString() == "bytesize" &&
          untyped.GetProperty("size").GetProperty("value").GetInt64() == 2048,
          "Without a schema, the source ByteSize must retain its type and number.");

    var schema = ResultSchema.Parse(
        """{"type":"sequence","items":{"type":"record","fields":{"Name":{"type":"string"},"size":{"type":"bytesize"}}}}""");
    var typed = ReadResultEnvelope(StructuredResult.FromTable(table, schema));
    var typedRow = typed.GetProperty("data")[0];
    Check(typedRow.GetProperty("Name").GetString() == "demo.jar" &&
          typedRow.GetProperty("hidden").GetBoolean(), "Undisplayed source fields and spelling must be retained.");
    Check(typedRow.GetProperty("size").GetInt64() == 2048, "The declared ByteSize stores original bytes.");
    Check(!typedRow.TryGetProperty("Visible size label", out _), "A column header must not invent a structured field.");
    Check(typed.GetProperty("schema").GetProperty("items").GetProperty("fields").GetProperty("size")
              .GetProperty("type").GetString() == "bytesize", "The original semantic type belongs in the schema.");

    var positional = new Table(new[] { "Shown" }, new Row("demo", long.MaxValue));
    var positionalRow = ReadResultEnvelope(StructuredResult.FromTable(positional)).GetProperty("data")[0];
    Check(positionalRow.ValueKind == JsonValueKind.Array && positionalRow[0].GetString() == "demo" &&
          positionalRow[1].GetInt64() == long.MaxValue, "Positional source rows and hidden values must remain arrays.");
}

static void StructuredTreePreservesNodeFieldsAndChildOrder()
{
    var node = new FixtureDataNode("root", 1,
    [
        new FixtureDataNode("left", 2, [new FixtureDataNode("leaf", long.MaxValue, [])]),
        new FixtureDataNode("right", 3, []),
    ]);
    var tree = Tree.From(
        node,
        data: entry => new Dictionary<string, object?>
        {
            ["name"] = entry.Name,
            ["id"] = entry.Id,
            ["children"] = "application field",
        },
        children: entry => entry.Children,
        presentation: _ => new Line("Rendered only"));
    var result = StructuredResult.FromTree(tree);
    var root = ReadResultEnvelope(result).GetProperty("data");
    Check(root.GetProperty("data").GetProperty("name").GetString() == "root", "The root retains original fields.");
    Check(root.GetProperty("data").GetProperty("children").GetString() == "application field",
          "The structural children list must not overwrite an application field with the same name.");
    var children = root.GetProperty("children");
    Check(children.GetArrayLength() == 2 &&
          children[0].GetProperty("data").GetProperty("name").GetString() == "left" &&
          children[1].GetProperty("data").GetProperty("name").GetString() == "right", "Sibling order must be retained.");
    var leaf = children[0].GetProperty("children")[0];
    Check(leaf.GetProperty("data").GetProperty("name").GetString() == "leaf" &&
          leaf.GetProperty("data").GetProperty("id").GetInt64() == long.MaxValue &&
          leaf.GetProperty("children").GetArrayLength() == 0, "Leaves must retain their data and empty child lists.");
    Excludes(result.ToJson(), "Rendered only");
}

static PortableValue.Record ResultRecord(params (string Name, PortableValue Value)[] fields) =>
    new(fields.ToImmutableDictionary(field => field.Name, field => field.Value, StringComparer.Ordinal));

static JsonElement ReadResultEnvelope(StructuredResult result)
{
    using var document = JsonDocument.Parse(result.ToJson());
    return document.RootElement.Clone();
}

static void RejectStructured(Action action, string message)
{
    try
    {
        action();
    }
    catch (Exception exception) when (exception is ArgumentException or FormatException or JsonException
                                      or InvalidOperationException or InvalidDataException or OverflowException)
    {
        return;
    }
    throw new Exception(message);
}

static JsonElement Describe(IComponent component)
{
    using var document = JsonDocument.Parse(component.ToJson());
    return document.RootElement.GetProperty("component").Clone();
}

static string AwaitOutput(ObservedWriter writer, params string[] expected)
{
    var captured = "";
    var appeared = SpinWait.SpinUntil(() =>
    {
        captured = writer.Snapshot();
        return expected.All(text => captured.Contains(text, StringComparison.Ordinal));
    }, TimeSpan.FromSeconds(4));
    Check(appeared, $"Timed out waiting for {string.Join(", ", expected)}. Output was {captured}.");
    return captured;
}

static void Check(bool success, string message)
{
    if (!success)
        throw new Exception(message);
}

static void Contains(string output, string text) =>
    Check(output.Contains(text, StringComparison.Ordinal), $"Expected output containing '{text}', got {output}.");

static void Excludes(string output, string text) =>
    Check(!output.Contains(text, StringComparison.Ordinal), $"Unexpected output containing '{text}': {output}");

static void Reject(Action action, string message)
{
    try
    {
        action();
    }
    catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
    {
        return;
    }
    throw new Exception(message);
}

static void RejectWithoutScope(Action action)
{
    try
    {
        action();
    }
    catch (InvalidOperationException)
    {
        return;
    }
    throw new Exception("Show must fail with InvalidOperationException when there is no active output scope.");
}

sealed class RefusingWriter : StringWriter
{
    public override void Write(char value) => throw new IOException("The fixture refuses writes.");
    public override void Write(string? value) => throw new IOException("The fixture refuses writes.");
    public override void Write(ReadOnlySpan<char> buffer) => throw new IOException("The fixture refuses writes.");
    public override void WriteLine(string? value) => throw new IOException("The fixture refuses writes.");
}

sealed class ObservedWriter : StringWriter
{
    private readonly object gate = new();

    public string Snapshot()
    {
        lock (gate)
            return base.ToString();
    }

    public override void Write(char value)
    {
        lock (gate)
            base.Write(value);
    }

    public override void Write(string? value)
    {
        lock (gate)
            base.Write(value);
    }

    public override void Write(ReadOnlySpan<char> buffer)
    {
        lock (gate)
            base.Write(buffer);
    }

    public override void WriteLine(string? value)
    {
        lock (gate)
            base.WriteLine(value);
    }
}

sealed class FixtureHelpSection : HelpSection
{
    internal FixtureHelpSection(string id, string title, string body)
        : base(id, title, new IComponent[] { new Text(body) })
    {
    }
}

sealed record FixtureDataNode(string Name, long Id, FixtureDataNode[] Children);