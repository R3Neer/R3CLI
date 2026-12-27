using R3Cli;

internal static partial class ContractCases
{
    internal static void ExternalComponentsComposeAndRender()
    {
        var destination = new StringWriter();
        using var output = Output.Use(destination);
        IComponent component = new ExternalFileCheck("report.txt");
        component.Show();
        Contains(destination.ToString(), "report.txt");
        Contains(destination.ToString(), "Verified");
        var description = component.ToDescription().ToJson();
        Contains(description, "\"kind\":\"view\"");
        Contains(description, "\"kind\":\"success\"");
    }

    private sealed class ExternalFileCheck(string path) : IComponent
    {
        public ComponentDescription ToDescription() =>
            new View(new Field("File", path), new Success("Verified")).ToDescription();
    }
}
