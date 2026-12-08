using R3Cli;

internal static partial class ContractCases
{
    internal static void HelpConfigureAndSelectionPreservePageContracts()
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
}
