using System.Diagnostics;
using Tomlyn;
using Tomlyn.Syntax;
using ConfigurationTable = System.Collections.Generic.OrderedDictionary<string, object>;

namespace R3Cli.Configuration;

/// <summary>Projects validated TOML into the shapes used by output configuration.</summary>
internal static class ConfigurationToml
{
    private static readonly object UnsupportedValue = new();
    private static readonly object TableArray = new();

    internal static ConfigurationTable Read(string text, string path)
    {
        // Keep Tomlyn's semantic validation, including conflicts inside values the configuration rejects.
        var syntax = Toml.Parse(text, path);
        if (syntax.HasErrors)
            throw new TomlException(syntax.Diagnostics);

        var root = new ConfigurationTable(StringComparer.Ordinal);
        foreach (var field in syntax.KeyValues)
            ReadField(root, field);

        foreach (var section in syntax.Tables)
        {
            var target = ResolveParent(root, section.Name, out string name);
            if (target is null)
                continue;

            if (section is TableArraySyntax)
            {
                if (!target.TryAdd(name, TableArray) && !ReferenceEquals(target[name], TableArray))
                    throw InvalidTable(section, name);
                continue;
            }

            var table = GetOrAddTable(target, name, section) ?? throw InvalidTable(section, name);
            foreach (var field in section.Items)
                ReadField(table, field);
        }
        return root;
    }

    private static void ReadField(ConfigurationTable table, KeyValueSyntax field)
    {
        var target = ResolveParent(table, field.Key, out string name)
            ?? throw InvalidTable(field, name);
        target[name] = field.Value switch
        {
            BooleanValueSyntax flag => flag.Value,
            IntegerValueSyntax integer => integer.Value,
            StringValueSyntax text => text.Value!,
            InlineTableSyntax inline => ReadInlineTable(inline),
            _ => UnsupportedValue
        };
    }

    private static ConfigurationTable ReadInlineTable(InlineTableSyntax inline)
    {
        var table = new ConfigurationTable(StringComparer.Ordinal);
        foreach (var item in inline.Items)
            ReadField(table, item.KeyValue!);
        return table;
    }

    private static ConfigurationTable? ResolveParent(ConfigurationTable root, KeySyntax? key, out string name)
    {
        name = ReadName(key?.Key);
        ConfigurationTable? table = root;
        foreach (var part in key!.DotKeys)
        {
            table = GetOrAddTable(table, name, part);
            if (table is null)
                break; // Subtables of a table array leave that array opaque.
            name = ReadName(part.Key);
        }
        return table;
    }

    private static ConfigurationTable? GetOrAddTable(ConfigurationTable parent, string name, SyntaxNode section)
    {
        if (parent.TryGetValue(name, out var existing))
            return ReferenceEquals(existing, TableArray) ? null
                : existing as ConfigurationTable ?? throw InvalidTable(section, name);
        var table = new ConfigurationTable(StringComparer.Ordinal);
        parent.Add(name, table);
        return table;
    }

    private static TomlException InvalidTable(SyntaxNode section, string name)
    {
        var diagnostics = new DiagnosticsBag();
        diagnostics.Error(section.Span, $"The key '{name}' cannot be used as a table.");
        return new TomlException(diagnostics);
    }

    private static string ReadName(BareKeyOrStringValueSyntax? key) => key switch
    {
        BareKeySyntax { Key.Text: { } bareName } => bareName,
        StringValueSyntax { Value: { } quotedName } => quotedName,
        _ => throw new UnreachableException("A validated TOML key must have a name.")
    };
}
