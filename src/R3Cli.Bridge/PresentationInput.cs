using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using R3Cli;
using R3Cli.Configuration;

namespace R3Cli.Bridge;

internal static partial class PresentationInput
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static ComponentDescription Read(JsonElement document, JsonElement? tableColumnCategories = null)
    {
        CheckFields(document, ["version", "component"]);
        if (document.GetProperty("version").GetInt32() != 1)
            throw new ArgumentException("Unsupported presentation version.");

        var record = ReadComponent(document.GetProperty("component"), Placement.Block);
        if (tableColumnCategories is { } hints)
            AttachTableColumnCategories(record, hints);
        string kind = ((PortableValue.Text)record.Fields["kind"]).Value;
        return new(kind, new(record.Fields.Remove("kind")));
    }

    /// <summary>Reads a diagnostic in the task completion request.</summary>
    internal static ComponentDescription ReadDiagnostic(JsonElement value)
    {
        var record = ReadComponent(value, Placement.Diagnostic);
        return new("diagnostic", new(record.Fields.Remove("kind")));
    }

    private static void AttachTableColumnCategories(PortableValue.Record root, JsonElement hints)
    {
        if (hints.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("Expected an array of table column categories.");
        var seen = new HashSet<PortableValue.Record>(ReferenceEqualityComparer.Instance);
        foreach (var hint in hints.EnumerateArray())
        {
            CheckFields(hint, ["path", "columns"]);
            PortableValue node = root;
            var path = hint.GetProperty("path");
            var columns = hint.GetProperty("columns");
            if (path.ValueKind != JsonValueKind.Array || columns.ValueKind != JsonValueKind.Array)
                throw new ArgumentException("Expected arrays for the table path and column categories.");

            foreach (var part in path.EnumerateArray())
                node = (node, part.ValueKind) switch
                {
                    (PortableValue.Record record, JsonValueKind.String)
                        when record.Fields.TryGetValue(part.GetString()!, out var child) => child,
                    (PortableValue.Sequence sequence, JsonValueKind.Number)
                        when part.TryGetInt32(out int index) && index >= 0 && index < sequence.Items.Length
                            => sequence.Items[index],
                    _ => throw new ArgumentException("The column category path does not identify a table.")
                };

            if (node is not PortableValue.Record table
                || !table.Fields.TryGetValue("kind", out var kind) || kind is not PortableValue.Text { Value: "table" }
                || !table.Fields.TryGetValue("columns", out var value) || value is not PortableValue.Sequence definitions
                || columns.GetArrayLength() != definitions.Items.Length || !seen.Add(table))
                throw new ArgumentException("Column categories must identify a distinct table and match its column count.");

            int columnIndex = 0;
            foreach (var category in columns.EnumerateArray())
            {
                if (category.ValueKind != JsonValueKind.String)
                    throw new ArgumentException("Expected a table column category.");
                var selected = category.GetString() switch
                {
                    "other" => TableColumnCategory.Other,
                    "number" => TableColumnCategory.Number,
                    "text" => TableColumnCategory.Text,
                    "boolean" => TableColumnCategory.Boolean,
                    "date-time" => TableColumnCategory.DateTime,
                    "duration" => TableColumnCategory.Duration,
                    "mixed" => TableColumnCategory.Mixed,
                    _ => throw new ArgumentException("Unknown table column category.")
                };
                TableColumnAlignment.Register((PortableValue.Record)definitions.Items[columnIndex++], selected);
            }
        }
    }

    private static PortableValue.Record ReadComponent(JsonElement component, Placement placement)
    {
        string kind = GetString(component, "kind");
        if (!Allows(placement, kind))
            throw new ArgumentException("The component kind is unsupported in this position.");

        var fields = ImmutableDictionary.CreateBuilder<string, PortableValue>(StringComparer.Ordinal);
        fields.Add("kind", new PortableValue.Text(kind));
        switch (kind)
        {
            case "text":
            case "subtext":
            case "colored-text":
                CheckFields(component, kind == "colored-text" ? ["kind", "text", "colour"] : ["kind", "text"], ["alignment"]);
                fields.Add("text", new PortableValue.Text(GetString(component, "text")));
                ReadAlignment(component, fields, isColumn: false);
                if (kind == "colored-text")
                    fields.Add("colour", ReadColour(component.GetProperty("colour")));
                break;
            case "command":
                CheckFields(component, ["kind", "text"]);
                fields.Add("text", new PortableValue.Text(GetSingleLine(component, "text")));
                break;
            case "info":
            case "activity":
            case "failure":
            case "warning":
            case "success":
                CheckFields(component, ["kind", "body"]);
                fields.Add("body", ReadComponent(component.GetProperty("body"), Placement.Body));
                break;
            case "view":
            case "line":
            case "inline":
                string childProperty = kind == "view" ? "children" : "items";
                CheckFields(component, ["kind", childProperty], kind == "line" ? ["alignment"] : []);
                if (kind == "line")
                    ReadAlignment(component, fields, isColumn: false);
                fields.Add(childProperty, new PortableValue.Sequence([
                    .. component.GetProperty(childProperty).EnumerateArray().Select(child =>
                        ReadComponent(child, kind == "view" ? Placement.Block : Placement.Inline))
                ]));
                break;
            case "blank-line":
                CheckFields(component, ["kind"]);
                break;
            case "field":
                CheckFields(component, ["kind", "label", "text"], ["separator"]);
                fields.Add("label", new PortableValue.Text(GetSingleLine(component, "label")));
                fields.Add("text", new PortableValue.Text(GetSingleLine(component, "text")));
                if (component.TryGetProperty("separator", out var separator))
                    fields.Add("separator", ReadComponent(separator, Placement.Leader));
                break;
            case "tab-leader":
                CheckFields(component, ["kind", "width"], ["symbol"]);
                int width = component.GetProperty("width").GetInt32();
                ArgumentOutOfRangeException.ThrowIfNegative(width);
                fields.Add("width", new PortableValue.Integer(width));
                ReadSymbol(component, fields);
                break;
            case "separator":
                CheckFields(component, ["kind"], ["symbol"]);
                ReadSymbol(component, fields);
                break;
            case "title":
                CheckFields(component, ["kind", "text"]);
                fields.Add("text", new PortableValue.Text(GetSingleLine(component, "text")));
                break;
            case "section":
                CheckFields(component, ["kind", "title", "children"], ["count"]);
                fields.Add("title", new PortableValue.Text(GetSingleLine(component, "title")));
                fields.Add("children", new PortableValue.Sequence([
                    .. component.GetProperty("children").EnumerateArray().Select(child => ReadComponent(child, Placement.Block))
                ]));
                if (component.TryGetProperty("count", out var count))
                {
                    int number = count.GetInt32();
                    ArgumentOutOfRangeException.ThrowIfNegative(number);
                    fields.Add("count", new PortableValue.Integer(number));
                }
                break;
            case "banner":
                CheckFields(component, ["kind", "title"], ["symbol"]);
                fields.Add("title", new PortableValue.Text(GetSingleLine(component, "title")));
                ReadSymbol(component, fields);
                break;
            case "literal-block":
                CheckFields(component, ["kind", "content"]);
                fields.Add("content", new PortableValue.Text(GetString(component, "content")));
                break;
            case "diagnostic":
                ReadDiagnostic(component, fields);
                break;
            case "tree":
                CheckFields(component, ["kind", "root"]);
                fields.Add("root", ReadTreeNode(component.GetProperty("root")));
                break;
            case "spinner":
                ReadSpinner(component, fields);
                break;
            case "activity-display":
            case "progress-display":
                ReadTaskDisplay(component, fields, hasProgress: kind == "progress-display");
                break;
            case "progress-bar":
                CheckFields(component, ["kind", "completed", "total"]);
                ReadCounts(component, fields);
                break;
            case "stages-display":
                ReadStages(component, fields);
                break;
            case "help":
                ReadHelp(component, fields);
                break;
            case "help-section":
                ReadHelpSection(component, fields);
                break;
            case "option-name":
            case "argument-name":
            case "syntax-sequence":
            case "optional":
            case "repeated":
            case "alternatives":
                ReadSyntax(component, kind, fields);
                break;
            case "table":
                CheckFields(component, ["kind", "columns", "rows"]);
                ReadTable(component, fields);
                break;
            default:
                throw new ArgumentException("Unsupported replay component.");
        }
        return new(fields.ToImmutable());
    }

    private static bool Allows(Placement placement, string kind) => placement switch
    {
        Placement.Body => kind is "text" or "subtext" or "colored-text",
        Placement.Inline or Placement.Cell => kind is "text" or "subtext" or "colored-text" or "command" or "tab-leader" or "spinner" or "inline"
            || IsHelpSyntax(kind),
        Placement.Leader => kind == "tab-leader",
        Placement.Spinner => kind == "spinner",
        Placement.Diagnostic => kind == "diagnostic",
        Placement.Task => kind is "activity-display" or "progress-display",
        Placement.NodeLine => kind == "line",
        Placement.Recovery => kind is "text" or "subtext" or "colored-text" or "command",
        Placement.HelpSection => kind == "help-section",
        Placement.Block => kind is "text" or "subtext" or "warning" or "success"
            or "info" or "activity" or "failure" or "colored-text" or "command"
            or "title" or "section" or "banner" or "literal-block" or "diagnostic"
            or "spinner" or "activity-display" or "progress-bar" or "progress-display" or "stages-display"
            or "table" or "tree" or "view" or "line" or "inline" or "blank-line" or "field" or "separator" or "tab-leader" or "help" or "help-section"
            || IsHelpSyntax(kind),
        _ => false
    };

    private static bool IsHelpSyntax(string kind) => kind is "option-name" or "argument-name" or "syntax-sequence"
        or "optional" or "repeated" or "alternatives";

    private static void ReadDiagnostic(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        CheckFields(component, ["kind", "level", "code", "message"], ["details", "recovery"]);
        string level = GetString(component, "level");
        string code = GetSingleLine(component, "code");
        string message = GetSingleLine(component, "message");
        if (level is not ("info" or "success" or "warning" or "error"))
            throw new ArgumentException("Invalid diagnostic level.");
        if (code.Length == 0 || code.Any(character => char.IsWhiteSpace(character) || character is '[' or ']'))
            throw new ArgumentException("Invalid diagnostic code.");
        if (string.IsNullOrWhiteSpace(message) || message != message.Trim())
            throw new ArgumentException("A diagnostic message must contain text without outer whitespace.");

        fields.Add("level", new PortableValue.Text(level));
        fields.Add("code", new PortableValue.Text(code));
        fields.Add("message", new PortableValue.Text(message));
        if (component.TryGetProperty("details", out _))
        {
            string details = GetString(component, "details");
            if (string.IsNullOrWhiteSpace(details))
                throw new ArgumentException("A diagnostic detail must contain text.");
            fields.Add("details", new PortableValue.Text(details));
        }
        if (component.TryGetProperty("recovery", out var recovery))
        {
            string text = GetString(recovery, "text");
            if (string.IsNullOrWhiteSpace(text) || text.Any(character => character is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029'))
                throw new ArgumentException("A diagnostic recovery must contain text on one line.");
            fields.Add("recovery", ReadComponent(recovery, Placement.Recovery));
        }
    }

    private static PortableValue.Record ReadColour(JsonElement colour)
    {
        string mode = GetString(colour, "mode");
        var fields = ImmutableDictionary<string, PortableValue>.Empty.Add("mode", new PortableValue.Text(mode));
        switch (mode)
        {
            case "inherit":
                CheckFields(colour, ["mode"]);
                break;
            case "literal":
                CheckFields(colour, ["mode", "value"]);
                string rgb = GetString(colour, "value");
                if (rgb.Length != 7 || rgb[0] != '#' || !rgb.Skip(1).All(Uri.IsHexDigit))
                    throw new ArgumentException("Expected a colour in #RRGGBB format.");
                fields = fields.Add("value", new PortableValue.Text(rgb));
                break;
            case "token":
                CheckFields(colour, ["mode", "name"]);
                string token = GetString(colour, "name");
                ArgumentException.ThrowIfNullOrEmpty(token);
                fields = fields.Add("name", new PortableValue.Text(token));
                break;
            default:
                throw new ArgumentException("Unknown colour mode.");
        }
        return new(fields);
    }

    private static PortableValue.Record ReadTreeNode(JsonElement node)
    {
        CheckFields(node, ["line", "children"]);
        var line = ReadComponent(node.GetProperty("line"), Placement.NodeLine);
        var children = new PortableValue.Sequence([
            .. node.GetProperty("children").EnumerateArray().Select(child => (PortableValue)ReadTreeNode(child))
        ]);
        return new(ImmutableDictionary<string, PortableValue>.Empty
            .Add("line", line)
            .Add("children", children));
    }

    private static void ReadTable(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        ImmutableArray<PortableValue> columns = [.. component.GetProperty("columns").EnumerateArray().Select(column =>
        {
            CheckFields(column, ["header", "alignment"]);
            var values = ImmutableDictionary.CreateBuilder<string, PortableValue>(StringComparer.Ordinal);
            values.Add("header", new PortableValue.Text(GetSingleLine(column, "header")));
            ReadAlignment(column, values, isColumn: true);
            return new PortableValue.Record(values.ToImmutable());
        })];

        ImmutableArray<PortableValue> rows = [.. component.GetProperty("rows").EnumerateArray().Select(row =>
        {
            ImmutableArray<PortableValue> cells = [.. row.EnumerateArray().Select(cell =>
                ReadComponent(cell, Placement.Cell))];
            if (cells.Length != columns.Length)
                throw new ArgumentException("The row width does not match the columns.");
            return new PortableValue.Sequence(cells);
        })];

        if (rows.IsEmpty)
            throw new ArgumentException("A table needs at least one row.");

        fields.Add("columns", new PortableValue.Sequence(columns));
        fields.Add("rows", new PortableValue.Sequence(rows));
    }

    private static void ReadSymbol(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        if (!component.TryGetProperty("symbol", out _))
            return;

        var symbol = new Symbol(GetString(component, "symbol"));
        fields.Add("symbol", new PortableValue.Text(symbol.Value));
    }

    private static void ReadAlignment(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields, bool isColumn)
    {
        if (!component.TryGetProperty("alignment", out _))
            return;

        string alignment = GetString(component, "alignment");
        if (alignment is not ("left" or "center" or "right") && alignment != (isColumn ? "auto" : "justify"))
            throw new ArgumentException("Invalid presentation alignment.");

        fields.Add("alignment", new PortableValue.Text(alignment));
    }

    internal static void CheckFields(JsonElement element, string[] required, string[]? optional = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name) || (!required.Contains(property.Name) && optional?.Contains(property.Name) != true))
                throw new ArgumentException("Unexpected or duplicate presentation property.");
        }
        if (!required.All(seen.Contains))
            throw new ArgumentException("A required presentation property is missing.");
    }

    private static string GetString(JsonElement element, string field)
    {
        string value = element.GetProperty(field).GetString()
            ?? throw new ArgumentException($"A string is required at '{field}'.");
        StrictUtf8.GetByteCount(value);
        return value;
    }

    private static string GetSingleLine(JsonElement element, string field)
    {
        string value = GetString(element, field);
        if (value.Any(character => char.IsControl(character) || character is '\u061c' or '\u200e' or '\u200f'
            or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069')))
            throw new ArgumentException($"Controls are invalid at '{field}'.");
        return value;
    }

    private enum Placement { Block, Inline, Body, Leader, Cell, NodeLine, Recovery, Spinner, Diagnostic, Task, HelpSection }
}
