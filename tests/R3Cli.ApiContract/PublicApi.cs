using Microsoft.CodeAnalysis;

internal static class PublicApi
{
    private static readonly SymbolDisplayFormat DeclarationFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters |
            SymbolDisplayGenericsOptions.IncludeTypeConstraints | SymbolDisplayGenericsOptions.IncludeVariance,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeType |
            SymbolDisplayMemberOptions.IncludeModifiers | SymbolDisplayMemberOptions.IncludeAccessibility |
            SymbolDisplayMemberOptions.IncludeRef | SymbolDisplayMemberOptions.IncludeParameters |
            SymbolDisplayMemberOptions.IncludeExplicitInterface | SymbolDisplayMemberOptions.IncludeConstantValue,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName |
            SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue |
            SymbolDisplayParameterOptions.IncludeExtensionThis,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier |
            SymbolDisplayMiscellaneousOptions.IncludeNotNullableReferenceTypeModifier);

    internal static bool IsVisible(ISymbol symbol) => symbol.DeclaredAccessibility is
        Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal;

    // Auto-properties and handwritten accessors can expose the same declaration.
    internal static bool IsContractAttribute(ISymbol? attribute) =>
        attribute?.ToDisplayString() != "System.Runtime.CompilerServices.CompilerGeneratedAttribute";

    internal static IEnumerable<INamedTypeSymbol> VisibleTypes(INamespaceSymbol root)
    {
        foreach (var child in root.GetNamespaceMembers())
            foreach (var type in VisibleTypes(child))
                yield return type;

        foreach (var type in root.GetTypeMembers().Where(IsVisible))
            foreach (var nested in VisibleTypes(type))
                yield return nested;
    }

    private static IEnumerable<INamedTypeSymbol> VisibleTypes(INamedTypeSymbol type)
    {
        yield return type;
        foreach (var child in type.GetTypeMembers().Where(IsVisible))
            foreach (var nested in VisibleTypes(child))
                yield return nested;
    }

    internal static void Compare(IAssemblySymbol baseline, IAssemblySymbol current, List<string> failures)
    {
        // ApiCompat handles binary compatibility. Compare compiler-visible declarations as well,
        // including annotations, optional defaults and other details outside ApiCompat's rules.
        var before = Declarations(baseline);
        var after = Declarations(current);
        foreach (var declaration in before.Except(after).Order(StringComparer.Ordinal))
            failures.Add($"Baseline declaration: {declaration}");
        foreach (var declaration in after.Except(before).Order(StringComparer.Ordinal))
            failures.Add($"Current declaration:  {declaration}");
    }

    private static IEnumerable<string> Declarations(IAssemblySymbol assembly)
    {
        foreach (var type in VisibleTypes(assembly.GlobalNamespace))
        {
            yield return Describe(type);
            foreach (var member in type.GetMembers().Where(member => member is not INamedTypeSymbol && IsVisible(member)))
                yield return Describe(member);
        }
    }

    private static string Describe(ISymbol symbol)
    {
        var declaration = symbol.ToDisplayString(DeclarationFormat);
        var details = symbol switch
        {
            INamedTypeSymbol type => DescribeType(type),
            IMethodSymbol method => DescribeMethod(method),
            IPropertySymbol property => DescribeParameters(property.Parameters),
            _ => "",
        };
        return $"{Attributes(symbol.GetAttributes())}{declaration}{details}";
    }

    private static string DescribeType(INamedTypeSymbol type)
    {
        var interfaces = type.Interfaces.Select(symbol => symbol.ToDisplayString(DeclarationFormat)).Order(StringComparer.Ordinal);
        return $" [{type.DeclaredAccessibility} {type.TypeKind}, abstract={type.IsAbstract}, sealed={type.IsSealed}, " +
               $"static={type.IsStatic}, ref-like={type.IsRefLikeType}, readonly={type.IsReadOnly}, " +
               $"base={type.BaseType?.ToDisplayString(DeclarationFormat)}, interfaces={string.Join(", ", interfaces)}]";
    }

    private static string DescribeMethod(IMethodSymbol method) =>
        $" [init-only={method.IsInitOnly}, return attributes={Attributes(method.GetReturnTypeAttributes()).TrimEnd()}]" +
        DescribeParameters(method.Parameters);

    private static string DescribeParameters(IEnumerable<IParameterSymbol> parameters) => string.Concat(parameters.Select(parameter =>
        $" [{parameter.Name}, {parameter.RefKind}, {parameter.ScopedKind}, optional={parameter.IsOptional}, " +
        $"params={parameter.IsParams}, {Attributes(parameter.GetAttributes()).TrimEnd()}]"));

    private static string Attributes(IEnumerable<AttributeData> attributes) => string.Concat(
        attributes.Where(attribute => IsContractAttribute(attribute.AttributeClass))
            .Select(attribute => $"[{attribute}] ").Order(StringComparer.Ordinal));
}
