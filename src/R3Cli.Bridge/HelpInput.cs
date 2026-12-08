using System.Collections.Immutable;
using System.Text.Json;
using R3Cli;

namespace R3Cli.Bridge;

internal static partial class PresentationInput
{
    private static void ReadHelp(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        CheckFields(component, ["kind", "sections"], ["description"]);
        if (component.TryGetProperty("description", out _))
            fields.Add("description", new PortableValue.Text(GetString(component, "description")));

        HashSet<string> ids = new(StringComparer.Ordinal);
        fields.Add("sections", new PortableValue.Sequence([
            .. component.GetProperty("sections").EnumerateArray().Select(section =>
            {
                var value = ReadComponent(section, Placement.HelpSection);
                string id = ((PortableValue.Text)value.Fields["id"]).Value;
                if (!ids.Add(id))
                    throw new ArgumentException("Help contains a duplicate section ID.");
                return (PortableValue)value;
            })
        ]));
    }

    private static void ReadHelpSection(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        CheckFields(component, ["kind", "id", "title", "children"], ["count"]);
        string id = GetString(component, "id");
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        fields.Add("id", new PortableValue.Text(id));
        fields.Add("title", new PortableValue.Text(GetSingleLine(component, "title")));
        var children = new PortableValue.Sequence([
            .. component.GetProperty("children").EnumerateArray().Select(child => ReadComponent(child, Placement.Block))
        ]);
        if (ContainsBanner(children))
            throw new ArgumentException("Help sections cannot contain a banner.");
        fields.Add("children", children);
        if (component.TryGetProperty("count", out var count))
        {
            int value = count.GetInt32();
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            fields.Add("count", new PortableValue.Integer(value));
        }
    }

    private static bool ContainsBanner(PortableValue item) => item switch
    {
        PortableValue.Record record => record.Fields.GetValueOrDefault("kind") is PortableValue.Text { Value: "banner" }
            || record.Fields.Values.Any(ContainsBanner),
        PortableValue.Sequence sequence => sequence.Items.Any(ContainsBanner),
        _ => false
    };

    private static void ReadSyntax(
        JsonElement component,
        string kind,
        ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        switch (kind)
        {
            case "option-name":
            case "argument-name":
                CheckFields(component, ["kind", "name"]);
                string name = GetSingleLine(component, "name");
                if (name.Length == 0 || name.Any(character => char.IsWhiteSpace(character)
                    || character is '<' or '>' or '[' or ']' or '|')
                    || kind == "option-name" && name.StartsWith('-'))
                    throw new ArgumentException("Expected a name without spaces or usage delimiters.");
                fields.Add("name", new PortableValue.Text(name));
                break;
            case "optional":
            case "repeated":
                CheckFields(component, ["kind", "item"]);
                fields.Add("item", ReadComponent(component.GetProperty("item"), Placement.Inline));
                break;
            default:
                CheckFields(component, ["kind", "items"]);
                var items = component.GetProperty("items");
                if (items.GetArrayLength() < (kind == "alternatives" ? 2 : 1))
                    throw new ArgumentException("The usage expression has too few items.");
                fields.Add("items", new PortableValue.Sequence([
                    .. items.EnumerateArray().Select(item => ReadComponent(item, Placement.Inline))
                ]));
                break;
        }
    }
}
