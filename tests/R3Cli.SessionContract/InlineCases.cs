using R3Cli;

internal static partial class ContractCases
{
    internal static void InlineGroupsShareTheSurroundingFlow()
    {
        var prefix = new Text("Name");
        var leader = new TabLeader(9, new Symbol("."));
        var suffix = new Subtext("demo");
        var group = new Inline(new Inline(prefix, leader), suffix);
        Check(group.Items.Count == 2, "Inline must retain its authored groups.");
        Check(Render(new Line("File ", group)) == Render(new Line("File ", prefix, leader, suffix)),
            "A group must share the enclosing prefix used by the tab leader.");
        Check(Render(new Line("before ", new Inline(), "after")).Trim() == "before after",
            "An empty group must add no visible content.");

        string longText = string.Join(' ', Enumerable.Repeat("wrapped", 24));
        var grouped = new Line("Prefix ", new Inline(new Subtext(longText), "\n", "next"));
        var flat = new Line("Prefix ", new Subtext(longText), "\n", "next");
        Check(Render(grouped) == Render(flat), "A group must preserve wrapping and explicit line breaks.");

        var table = new Table(new[] { "File" }, new Row(group));
        Contains(Render(table), "Name.....demo");
        Contains(Render(new Line(new Optional(new Inline("one", "two")))), "[onetwo]");
        Check(Describe(group).GetProperty("items")[0].GetProperty("kind").GetString() == "inline",
            "The JSON description keeps nested group boundaries.");
        Reject(() => _ = new Inline(default(InlineInput)), "Default inline inputs must be rejected.");

        static string Render(IComponent component)
        {
            using var writer = new StringWriter();
            using var output = Output.Use(writer);
            component.Show();
            return writer.ToString();
        }
    }

    internal static void BoundInlineCellsFollowTheirViewLifetime()
    {
        var source = new State<string>("before");
        var cell = new Inline("File: ", new Inline(Text.Bind(source)));
        var table = new Table(new[] { "Name" }, new Row(cell));
        using var writer = new ObservedWriter();
        using var output = Output.Use(writer);

        var handle = table.Show();
        AwaitOutput(writer, "File: before");
        source.Value = "after";
        AwaitOutput(writer, "File: after");
        handle.Close();
        source.Value = "closed";
        var description = Describe(table);
        Check(description.GetProperty("rows")[0][0].GetProperty("items")[1]
            .GetProperty("items")[0].GetProperty("text").GetString() == "closed",
            "Export must read the latest value inside the group.");
        Excludes(writer.Snapshot(), "File: closed");
    }
}
