using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.DotNet.ApiCompatibility;
using Microsoft.DotNet.ApiCompatibility.Logging;
using Microsoft.DotNet.ApiCompatibility.Rules;
using Microsoft.DotNet.ApiSymbolExtensions.Filtering;
using Microsoft.DotNet.ApiSymbolExtensions.Logging;

if (args is not [var baselineManifest, var currentManifest])
{
    Console.Error.WriteLine("Usage: R3Cli.ApiContract <baseline references> <current references>");
    return 2;
}

var baseline = LoadAssembly(baselineManifest);
var current = LoadAssembly(currentManifest);
var failures = new List<string>();
CheckCanonicalShape(current, failures);

var log = new ApiCompatLog(failures);
var rules = new RuleFactory(log, enableRuleAttributesMustMatch: true, enableRuleCannotChangeParameterName: true);
var comparer = new ApiComparer(rules, new ApiComparerSettings(attributeDataSymbolFilter: new ApiAttributeFilter(),
    strictMode: true, withReferences: true));
failures.AddRange(comparer.GetDifferences(baseline, current).Select(difference => difference.ToString()));
PublicApi.Compare(baseline, current, failures);

foreach (var failure in failures)
    Console.Error.WriteLine(failure);

if (failures.Count > 0 || log.HasLoggedErrors)
    return 1;

Console.WriteLine("PASS Canonical shape and public/protected API match the baseline.");
return 0;

static IAssemblySymbol LoadAssembly(string manifest)
{
    var paths = File.ReadAllLines(manifest);
    var library = MetadataReference.CreateFromFile(paths[0]);
    var dependencies = paths.Skip(1).Select(path => MetadataReference.CreateFromFile(path));
    var compilation = CSharpCompilation.Create("ApiContract", references: dependencies.Prepend(library),
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            metadataImportOptions: MetadataImportOptions.All));
    var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0)
        throw new InvalidOperationException(string.Join(Environment.NewLine, errors.AsEnumerable()));
    return (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(library)!;
}

static void CheckCanonicalShape(IAssemblySymbol assembly, List<string> failures)
{
    var types = PublicApi.VisibleTypes(assembly.GlobalNamespace);
    foreach (var type in types.Where(type => type.MetadataName is "PortableValue" or "StructuredResult" or "FrameSelector`1"))
        failures.Add($"{type} must stay outside the consumer contract.");

    var description = RequireType("R3Cli.ComponentDescription");
    if (description.InstanceConstructors.Any(PublicApi.IsVisible) ||
        description.GetMembers("Fields").OfType<IPropertySymbol>().Any(PublicApi.IsVisible))
        failures.Add("Consumers must obtain a ComponentDescription from a component instead of constructing transport fields.");

    foreach (var name in new[] { "R3Cli.TextBase", "R3Cli.SymbolTextBase" })
    {
        var type = RequireType(name);
        var kind = type.GetMembers("Kind").OfType<IPropertySymbol>().SingleOrDefault(property => !property.IsStatic);
        if (kind?.GetMethod?.DeclaredAccessibility != Accessibility.ProtectedAndInternal)
            failures.Add($"{type} must keep the renderer Kind getter private protected.");
    }

    var task = RequireType("R3Cli.TaskDisplay");
    if (task.InstanceConstructors.IsEmpty ||
        task.InstanceConstructors.Any(constructor => constructor.DeclaredAccessibility != Accessibility.ProtectedAndInternal))
        failures.Add("TaskDisplay must have only private protected instance constructors.");

    INamedTypeSymbol RequireType(string name) => assembly.GetTypeByMetadataName(name) ??
        throw new InvalidOperationException($"Missing canonical type {name}.");
}

internal sealed class ApiCompatLog(List<string> failures) : ConsoleLog(MessageImportance.High), ISuppressibleLog
{
    public bool HasLoggedErrorSuppressions => false;

    public bool LogError(Suppression suppression, string diagnosticId, string message)
    {
        failures.Add($"{diagnosticId}: {message}");
        return true;
    }

    public bool LogWarning(Suppression suppression, string diagnosticId, string message) =>
        LogError(suppression, diagnosticId, message);
}

internal sealed class ApiAttributeFilter : ISymbolFilter
{
    public bool Include(ISymbol symbol) => PublicApi.IsContractAttribute(symbol);
}
