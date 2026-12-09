using System.Reflection;
using R3Cli;

internal static partial class ContractCases
{
    internal static void CanonicalSurfaceKeepsCompositionOpen()
    {
        var exported = typeof(IComponent).Assembly.GetExportedTypes();
        Check(!exported.Any(type => type.Name is "PortableValue" or "StructuredResult" or "FrameSelector\u00601"),
              "Transport and unused frame-selection types must stay outside the consumer contract.");
        Check(typeof(ComponentDescription).GetConstructors().Length == 0 &&
              typeof(ComponentDescription).GetProperty("Fields") is null,
              "Consumers must obtain a description from a component instead of constructing transport fields.");
        CheckClosedKind(typeof(TextBase));
        CheckClosedKind(typeof(SymbolTextBase));
        Check(typeof(TaskDisplay).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
                    .All(constructor => constructor.IsFamilyAndAssembly),
              "TaskDisplay subclasses must be chosen by the library.");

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

    private static void CheckClosedKind(Type type)
    {
        var kind = type.GetProperty("Kind", BindingFlags.Instance | BindingFlags.NonPublic);
        Check(kind?.GetMethod?.IsFamilyAndAssembly == true,
              $"{type.Name} must not expose renderer kind overrides to external subclasses.");
    }

    private sealed class ExternalFileCheck(string path) : IComponent
    {
        public ComponentDescription ToDescription() =>
            new View(new Field("File", path), new Success("Verified")).ToDescription();
    }
}
