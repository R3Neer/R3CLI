using R3Cli;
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