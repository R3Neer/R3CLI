namespace R3Cli.Nushell;

internal static class NuSignatures
{
    internal static object Create() => new[]
    {
        Command("show", "Show presentation components and return a view handle.",
            "Any", "Any", rest: Position("content", "Text or components to show.")),
        Command("update", "Replace a view's presentation and return its handle.",
            "Any", "Any", required: [Handle], rest: Position("content", "Replacement text or components.")),
        Command("close", "Keep a view visible and stop updating it.",
            "Any", "Nothing", optional: [Handle]),
        Command("remove", "Remove a live view.",
            "Any", "Nothing", optional: [Handle]),
        Command("to-json", "Export a presentation component to versioned JSON.",
            "Any", "String", optional: [Position("component", "A component to export.")]),
        Command("from-json-result", "Read versioned result JSON as a Nushell value.",
            "Any", "Any", optional: [Position("document", "A structured result document.")],
            flags: [Flag("schemas", "Inline schema definitions keyed by schema ID.", new { Record = Array.Empty<object>() })])
    };

    private static object Handle => Position("handle", "An R3CLI view handle.");

    private static object Command(
        string name,
        string description,
        string input,
        string output,
        object[]? required = null,
        object[]? optional = null,
        object? rest = null,
        object[]? flags = null)
        => new
        {
            sig = new
            {
                name = $"r3cli {name}",
                description,
                extra_description = "",
                search_terms = Array.Empty<string>(),
                required_positional = required ?? [],
                optional_positional = optional ?? [],
                rest_positional = rest,
                named = (flags ?? []).Prepend(Flag("help", "Display the help message for this command.", null, "h")),
                input_output_types = new[] { new[] { input, output } },
                allow_variants_without_examples = false,
                is_filter = false,
                creates_scope = false,
                allows_unknown_args = false,
                complete = (object?)null,
                category = "Default"
            },
            examples = Array.Empty<object>()
        };

    private static object Flag(string name, string desc, object? arg, string? abbreviation = null) => new
    {
        @long = name,
        @short = abbreviation,
        arg,
        required = false,
        desc,
        completion = (object?)null,
        default_value = (object?)null
    };

    private static object Position(string name, string desc) => new
    {
        name,
        desc,
        shape = "Any",
        completion = (object?)null,
        var_id = (object?)null,
        default_value = (object?)null
    };
}
