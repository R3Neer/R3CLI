namespace R3Cli.Nushell;

internal static class NuSignatures
{
    internal static object Create() => new[]
    {
        Command("show", "Show presentation components and return a view handle.",
            "Any", "Any", rest: Position("content", "Text or components to show."),
            flags: [Flag("output", "Choose stdout or stderr for this session.", "String"),
                Flag("task", "Mount one task display and return a task handle."), SessionOption]),
        Command("start-session", "Open a presentation session and return its handle.", "Nothing", "Any",
            flags: [Flag("output", "Choose stdout or stderr.", "String"),
                Flag("output-file", "Absolute path to a new file.", "String"),
                Flag("configuration", "Preferences from r3cli output-configuration.", new { Record = Array.Empty<object>() })]),
        Command("stop-session", "Release a presentation session and its view handles.", "Any", "Nothing",
            optional: [Position("session", "The session to close. Defaults to the current session.")]),
        Command("release-state", "Release a state with no active projections.", "Any", "Nothing",
            optional: [Position("state", "An R3CLI state handle.")]),
        Command("state", "Create observable state from a Nushell value.", "Nothing", "Any",
            required: [Position("value", "The initial state value.")]),
        Command("get-state", "Read the current state value.", "Any", "Any",
            optional: [Position("state", "An R3CLI state handle.")]),
        Command("set-state", "Publish a new state value to all live projections.", "Nothing", "Nothing",
            required: [Position("state", "An R3CLI state handle."), Position("value", "The next state value.")]),
        Command("finish-task", "Publish a task outcome and freeze the task in one operation.", "Nothing", "Nothing",
            required: [Handle, Position("outcome", "Succeeded, failed or cancelled.")],
            flags: [Flag("progress", "The final determinate task progress.", new { Record = Array.Empty<object>() }),
                Flag("diagnostic", "A diagnostic for a failed task.", new { Record = Array.Empty<object>() })]),
        Command("mounted-view", "Get the handle of a mounted View.", "Any", "Any",
            optional: [Position("view", "A View created with --mount.")], flags: [SessionOption]),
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
            flags: [Flag("schemas", "Inline schema definitions keyed by schema ID.", new { Record = Array.Empty<object>() }),
                Flag("preserve-types", "Keep tagged semantic values.")]),
        Encode("to-json-result", "Encode native values as a versioned structured result."),
        Encode("to-json-table-result", "Encode the original rows captured by a table."),
        Encode("to-json-tree-result", "Encode the captured data and children of a tree.")
    };

    private static object Encode(string name, string description) =>
        Command(name, description, "Any", "String", optional: [Position("value", "A value to encode.")],
            flags: [Flag("schema", "An inline result schema.", new { Record = Array.Empty<object>() }),
                Flag("schema-id", "The registered identifier emitted for the schema.", "String")]);

    private static object SessionOption => Flag("session", "Use a session from r3cli start-session.", new { Record = Array.Empty<object>() });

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

    private static object Flag(string name, string desc, object? arg = null, string? abbreviation = null) => new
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
