using System.Text.Json;
using System.Text.RegularExpressions;
using R3Cli;
using R3Cli.Sessions;

namespace R3Cli.Bridge;

internal sealed partial class PythonPlacement
{
    private readonly Dictionary<string, string> _paths = new(StringComparer.Ordinal);
    private readonly Func<string, PythonMount?> _findMount;
    private readonly Dictionary<string, (string Key, string Kind)> _bindings = new(StringComparer.Ordinal);
    internal List<PythonBinding> NewBindings { get; } = [];
    internal List<PythonMount> NewMounts { get; } = [];

    internal PythonPlacement(JsonElement request, Func<string, PythonMount?> findMount)
    {
        _findMount = findMount;
        ReadBindings(request);
        if (!request.TryGetProperty("mounts", out var mounts))
            return;

        if (mounts.ValueKind != JsonValueKind.Array)
            throw Invalid("Expected an array of view placements.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mount in mounts.EnumerateArray())
        {
            PresentationInput.CheckFields(mount, ["key", "path"]);
            string? key = mount.GetProperty("key").GetString();
            var parts = mount.GetProperty("path");
            if (key is null || !ValidKey().IsMatch(key) || !keys.Add(key)
                || parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() == 0
                || parts[0].ValueKind != JsonValueKind.Number)
                throw Invalid("Expected a distinct view key and a path beginning with an input index.");

            object[] path = [.. parts.EnumerateArray().Select(ReadPart)];
            if (!_paths.TryAdd(JsonSerializer.Serialize(path), key))
                throw Invalid("Two view keys cannot identify the same path.");
        }
    }

    private void ReadBindings(JsonElement request)
    {
        if (!request.TryGetProperty("bindings", out var bindings))
            return;

        if (bindings.ValueKind != JsonValueKind.Array)
            throw PythonBinding.Invalid("Expected an array of binding placements.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in bindings.EnumerateArray())
        {
            PresentationInput.CheckFields(binding, ["key", "path", "kind"]);
            string? key = binding.GetProperty("key").GetString();
            string? kind = binding.GetProperty("kind").GetString();
            var parts = binding.GetProperty("path");
            if (key is null || !ValidKey().IsMatch(key) || !keys.Add(key)
                || kind is not ("text" or "subtext" or "colored-text" or "field" or "view-content")
                || parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() == 0
                || parts[0].ValueKind != JsonValueKind.Number)
                throw PythonBinding.Invalid("Expected a distinct binding key and a valid path and kind.");

            object[] path = [.. parts.EnumerateArray().Select(ReadPart)];
            if (!_bindings.TryAdd(JsonSerializer.Serialize(path), (key, kind)))
                throw PythonBinding.Invalid("Two bindings cannot identify the same path.");
        }
    }

    internal IComponent[] ReadInputs(JsonElement inputs)
    {
        if (inputs.ValueKind != JsonValueKind.Array)
            throw new SessionRequestError("Input.Invalid", "Expected an array of components.", "/inputs");

        var result = new IComponent[inputs.GetArrayLength()];
        int index = 0;
        foreach (var input in inputs.EnumerateArray())
        {
            try
            {
                var component = ComponentReader.Read(input);
                result[index] = _paths.Count == 0 && _bindings.Count == 0 || input.GetProperty("mode").GetString() != "description"
                    ? component : Materialize(Description.AsRecord(component.ToDescription()), [index], stage: false);
            }
            catch (Exception error) when (error is JsonException or ArgumentException or FormatException
                or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or OverflowException)
            {
                throw new SessionRequestError("Input.Invalid", "The component is invalid or unsupported by this host.", $"/inputs/{index}");
            }
            index++;
        }
        if (_paths.Count != 0)
            throw Invalid("A view path did not identify a mountable View in a description input.");
        if (_bindings.Count != 0)
            throw PythonBinding.Invalid("A binding path did not identify a compatible component.");
        return result;
    }

    private IComponent Materialize(PortableValue.Record record, object[] path, bool stage)
    {
        string kind = ((PortableValue.Text)record.Fields["kind"]).Value;
        var description = new ComponentDescription(kind, new(record.Fields.Remove("kind")));
        string? childField = kind switch
        {
            "view" or "section" or "help-section" => "children",
            "stages-display" => "stages",
            "help" => "sections",
            _ => null
        };

        var address = JsonSerializer.Serialize(path);
        if (_bindings.Remove(address, out var slot))
        {
            if (_paths.ContainsKey(address) || !PythonBinding.Matches(slot.Kind, kind))
                throw PythonBinding.Invalid("The binding does not match its component or overlaps a mount.");
            return AddBinding(slot, description);
        }

        if (kind == "view" && _paths.Remove(address, out var key))
        {
            if (_findMount(key) is { } existing)
            {
                if (existing.IsTask != stage || existing.View.Handle.State == ViewState.Removed)
                    throw Invalid("A removed view or a view of another kind cannot be mounted again.");
                return existing.View;
            }
            var view = new View(ReadChildren("children"));
            NewMounts.Add(new PythonMount(key, view, stage));
            return view;
        }

        return childField is null ? new ReplayedComponent(description with { Fields = RewriteFields(description.Fields, path) })
            : new ReplayedContainer(description, childField, ReadChildren(childField));

        IComponent[] ReadChildren(string field)
        {
            var sequence = (PortableValue.Sequence)record.Fields[field];
            return [.. sequence.Items.Select((child, index) =>
                Materialize((PortableValue.Record)child, [.. path, field, index], stage: kind == "stages-display"))];
        }
    }

    private PythonBinding AddBinding((string Key, string Kind) slot, ComponentDescription description)
    {
        var binding = new PythonBinding(slot.Key, slot.Kind, description);
        NewBindings.Add(binding);
        return binding;
    }

    private PortableValue.Record RewriteFields(PortableValue.Record record, object[] path)
    {
        var fields = record.Fields;
        foreach (var (name, value) in record.Fields)
        {
            var rewritten = RewriteValue(value, [.. path, name]);
            if (!ReferenceEquals(rewritten, value))
                fields = fields.SetItem(name, rewritten);
        }
        return ReferenceEquals(fields, record.Fields) ? record : new(fields);
    }

    private PortableValue RewriteValue(PortableValue value, object[] path)
    {
        if (_bindings.Count == 0)
            return value;
        if (value is PortableValue.Record record)
        {
            if (!_bindings.Remove(JsonSerializer.Serialize(path), out var slot))
                return RewriteFields(record, path);
            if (!record.Fields.TryGetValue("kind", out var discriminator) || discriminator is not PortableValue.Text kind
                || !PythonBinding.Matches(slot.Kind, kind.Value))
                throw PythonBinding.Invalid("The binding does not match its component.");
            var binding = AddBinding(slot, new(kind.Value, new(record.Fields.Remove("kind"))));
            BoundDescriptions.Attach(record, binding);
            return record;
        }
        if (value is not PortableValue.Sequence sequence)
            return value;
        var items = sequence.Items;
        for (int index = 0; index < items.Length; index++)
        {
            var rewritten = RewriteValue(items[index], [.. path, index]);
            if (!ReferenceEquals(rewritten, items[index]))
                items = items.SetItem(index, rewritten);
        }
        return items == sequence.Items ? sequence : new PortableValue.Sequence(items);
    }

    private static object ReadPart(JsonElement part) => part.ValueKind switch
    {
        JsonValueKind.String when part.GetString() is { Length: > 0 } name => name,
        JsonValueKind.Number when part.TryGetInt32(out int index) && index >= 0 => index,
        _ => throw Invalid("Invalid view path segment.")
    };

    private static SessionRequestError Invalid(string message) => new("Mount.Invalid", message, "/mounts");

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,128}\z")]
    private static partial Regex ValidKey();

    private sealed record ReplayedComponent(ComponentDescription Description) : IComponent
    {
        public ComponentDescription ToDescription() => Description;
    }
}

internal sealed record PythonMount(string Key, View View, bool IsTask);
