using System.Text.Json;
using R3Cli;
using R3Cli.Sessions;

namespace R3Cli.Bridge;

internal sealed partial class PythonProtocolSession
{
    private readonly Dictionary<string, BindingEntry> _bindings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bindingKeys = new(StringComparer.Ordinal);
    private long _nextBinding;

    private void ValidateBindingKeys(IEnumerable<PythonBinding> bindings)
    {
        if (bindings.Any(binding => _bindingKeys.Contains(binding.Key)))
            throw PythonBinding.Invalid("A binding key cannot be reused.");
    }

    private (MountedBinding[] Attached, string[] Detached) BindingChanges(IReadOnlyList<PythonBinding> bindings)
    {
        if (_bindings.Count == 0 && bindings.Count == 0)
            return ([], []);

        var active = _scope!.Session.ActiveBindings()
            .Where(item => item.Binding is PythonBinding)
            .ToDictionary(item => (PythonBinding)item.Binding, item => item.Owner);
        var detached = new List<string>();
        foreach (var (id, entry) in _bindings)
        {
            if (entry.Binding is not { } binding || active.ContainsKey(binding))
                continue;
            entry.Binding = null;
            entry.Owner = null;
            detached.Add(id);
        }

        var attached = new List<MountedBinding>();
        foreach (var binding in bindings)
        {
            var id = FormattableString.Invariant($"b{++_nextBinding}");
            _bindingKeys.Add(binding.Key);
            _bindings.Add(id, new BindingEntry { Binding = binding, Owner = active[binding] });
            attached.Add(new(binding.Key, id));
        }

        return ([.. attached], [.. detached]);
    }

    private void UpdateBindings(long id, string operation, JsonElement request)
    {
        try
        {
            ApplyBindingUpdates(request.GetProperty("updates"));
        }
        catch (Exception error) when (error is JsonException or ArgumentException or FormatException
            or KeyNotFoundException or InvalidOperationException or OverflowException)
        {
            throw PythonBinding.Invalid("Invalid rendered binding update.", "/updates");
        }
        frames.Write(new { version = 2, id, ok = true, op = operation, changes = Changes([]) });
    }

    private void ApplyBindingUpdates(JsonElement updates)
    {
        if (updates.ValueKind != JsonValueKind.Array || updates.GetArrayLength() == 0)
            throw PythonBinding.Invalid("Expected a nonempty binding batch.", "/updates");

        var batch = new Dictionary<PythonBinding, (ComponentDescription Before, ComponentDescription After)>();
        var owners = new HashSet<ViewHandle>();
        foreach (var update in updates.EnumerateArray())
        {
            PresentationInput.CheckFields(update, ["binding", "input"]);
            var id = update.GetProperty("binding").GetString();
            if (id is null || !_bindings.TryGetValue(id, out var entry))
                throw new SessionRequestError("Binding.Unknown", "No binding has that ID.", "/updates");
            if (entry.Binding is not { } binding || entry.Owner is not { } owner)
                throw new SessionRequestError("Binding.Inactive", "The binding is detached.", "/updates");

            var next = PythonBinding.ReadUpdate(update.GetProperty("input"), binding.Kind);
            if (!batch.TryAdd(binding, (binding.Current, next)))
                throw PythonBinding.Invalid("A binding can be updated only once per batch.", "/updates");
            owners.Add(owner);
        }

        foreach (var (binding, change) in batch)
        {
            binding.Current = change.After;
            binding.Version++;
        }
        try
        {
            _scope!.Session.RefreshBoundBatch(owners);
        }
        catch
        {
            foreach (var (binding, change) in batch)
            {
                binding.Current = change.Before;
                binding.Version--;
            }
            throw;
        }
    }

    private sealed record MountedBinding(string key, string binding);

    private sealed class BindingEntry
    {
        internal PythonBinding? Binding { get; set; }
        internal ViewHandle? Owner { get; set; }
    }
}
