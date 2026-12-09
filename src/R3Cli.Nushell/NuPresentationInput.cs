using System.Text.Json.Nodes;

namespace R3Cli.Nushell;

/// <summary>Converts authored Nushell records into inputs accepted by the presentation bridge.</summary>
internal static class NuPresentationInput
{
    /// <summary>Resolves native capture metadata and annotates the replay input with table alignment hints.</summary>
    internal static JsonObject Prepare(JsonNode? value, NuPlacement? placement = null, int inputIndex = 0)
    {
        if (value is JsonValue scalar && scalar.TryGetValue<string>(out string? text))
            value = new JsonObject { ["kind"] = "text", ["text"] = text };
        if (value is not JsonObject record)
            throw new BridgeRequestException("Input.Invalid", "Expected text or an R3CLI component.");

        // Explicit wire inputs retain their original contract.
        if (record.ContainsKey("mode") && record["_r3cliCells"] is null)
            return (JsonObject)record.DeepClone();
        if (record.ContainsKey("version"))
            return new JsonObject { ["mode"] = "description", ["document"] = record.DeepClone() };
        if (!record.ContainsKey("kind") && record["_r3cliCells"] is null)
            throw new BridgeRequestException("Input.Invalid", "Expected text or an R3CLI component.");

        var hints = new JsonArray();
        JsonNode? component = Resolve(record, [], hints, placement, inputIndex);
        var input = new JsonObject
        {
            ["mode"] = "description",
            ["document"] = new JsonObject { ["version"] = 1, ["component"] = component }
        };
        if (hints.Count > 0)
            input["tableColumnCategories"] = hints;
        return input;
    }

    /// <summary>Resolves an authored subtree at its path within the outgoing presentation document.</summary>
    internal static JsonNode? Resolve(JsonNode? value, object[] path, JsonArray hints, NuPlacement? placement = null, int inputIndex = 0)
    {
        if (value is JsonArray array)
            return new JsonArray([.. array.Select((item, index) => Resolve(item, [.. path, index], hints, placement, inputIndex))]);
        if (value is not JsonObject record)
            return value?.DeepClone();

        if (record.ContainsKey("_r3cliProjection"))
        {
            if (placement is null)
                throw new BridgeRequestException("Binding.Invalid", "A binding requires a Nushell projection context.");
            record = (JsonObject)placement.Bindings.Render(record, [inputIndex, .. path], placement);
        }
        if (record["_r3cliCells"] is JsonArray cells)
            return NuTableCapture.Describe(record, cells, path, hints, placement, inputIndex);
        if (record.TryGetPropertyValue("_r3cliField", out var field))
        {
            string label = record["label"]?.GetValue<string>()
                ?? throw new ArgumentException("A field needs a label.");
            var captured = Snapshot(new Field(label, NuResultInput.Decode(field)));
            if (record["separator"] is { } separator)
                captured["separator"] = Resolve(separator, [.. path, "separator"], hints, placement, inputIndex);
            return captured;
        }
        if (record["_r3cliTreeNode"] is not null)
        {
            return new JsonObject
            {
                ["line"] = Resolve(record["line"], [.. path, "line"], hints, placement, inputIndex),
                ["children"] = Resolve(record["children"], [.. path, "children"], hints, placement, inputIndex)
            };
        }
        if (record["mode"]?.GetValue<string>() is "construct")
            return JsonNode.Parse(BridgeSession.NormalizeComponent(record))!["component"]!.DeepClone();
        if (record["mode"]?.GetValue<string>() is "description")
        {
            if (record["tableColumnCategories"] is JsonArray categories)
                foreach (var category in categories)
                    hints.Add(new JsonObject
                    {
                        ["path"] = new JsonArray([.. PathArray(path), .. ((JsonArray)category!["path"]!).Select(part => part?.DeepClone())]),
                        ["columns"] = category["columns"]!.DeepClone()
                    });
            return record["document"]?["component"]?.DeepClone()
                ?? throw new ArgumentException("Expected a presentation description document.");
        }
        if (record.ContainsKey("version"))
            return record["component"]?.DeepClone() ?? throw new ArgumentException("Expected a presentation component.");

        if (placement is { IsLive: true } && record["_r3cliMount"] is JsonValue mount)
        {
            if (record["kind"]?.GetValue<string>() != "view" || !mount.TryGetValue<string>(out string? key) || key is null)
                throw new ArgumentException("Expected a mountable View.");
            placement.Mounts.Add(new JsonObject { ["key"] = key, ["path"] = PathArray([inputIndex, .. path]) });
            if (placement.MountedTask(key) is { } task)
                return ExistingMount(task);
        }
        var resolved = new JsonObject();
        foreach (var (name, child) in record)
            if (name is not ("_r3cliHelpAnchors" or "_r3cliHelpOriginal" or "_r3cliMount"))
                resolved.Add(name, Resolve(child, [.. path, name], hints, placement, inputIndex));
        return resolved;
    }

    // The host reuses the existing mount. Its input still needs to pass description validation.
    private static JsonObject ExistingMount(bool task) => new()
    {
        ["kind"] = "view",
        ["children"] = task
            ? new JsonArray(new JsonObject { ["kind"] = "activity-display", ["title"] = "Task", ["state"] = "pending" })
            : new JsonArray()
    };

    /// <summary>Serializes a core component as a JSON component record without its document envelope.</summary>
    internal static JsonObject Snapshot(IComponent component) =>
        (JsonObject)JsonNode.Parse(component.ToJson())!["component"]!.DeepClone();

    /// <summary>Encodes a presentation address as a mix of field names and array offsets.</summary>
    internal static JsonArray PathArray(object[] path) =>
        new([.. path.Select(part => part is int index ? JsonValue.Create(index) : JsonValue.Create((string)part))]);
}
