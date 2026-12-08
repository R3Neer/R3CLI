using System.Collections.Immutable;
using R3Cli.Configuration;

namespace R3Cli.Sessions;

internal sealed partial class MountedViews
{
    internal IEnumerable<(ViewHandle Owner, IBoundComponent Binding)> ActiveBindings()
    {
        foreach (var view in _mounted.Values)
        {
            if (view.Handle.State != ViewState.Active || HasClosedAncestor(view))
                continue;

            var unique = new HashSet<IBoundComponent>(ReferenceEqualityComparer.Instance);
            foreach (var (binding, _) in DeclaredBindings(view.Items))
                if (unique.Add(binding))
                    yield return (view.Handle, binding);
        }
    }

    internal bool BindingIsCurrent(ViewHandle owner, IBoundComponent binding) =>
        _mounted.TryGetValue(owner, out var view)
        && DeclaredBindings(view.Items).Where(entry => ReferenceEquals(entry.Binding, binding))
            .All(entry => BoundDescriptions.IsCurrent(entry.Record));

    internal PlacementChange? PrepareBoundRefresh(ViewHandle handle)
    {
        if (!_mounted.TryGetValue(handle, out var view)
            || handle.State != ViewState.Active || HasClosedAncestor(view))
            return null;

        var refreshed = RefreshBindings(view.Items);
        if (refreshed == view.Items)
            return null;

        ComponentDescription[] snapshot = [.. Describe(refreshed)];
        return new PlacementChange(this, view, refreshed, [], [], snapshot, PlacementOperation.Update);
    }

    private static IEnumerable<(IBoundComponent Binding, PortableValue.Record Record)> DeclaredBindings(ImmutableArray<ViewItem> items)
    {
        foreach (var item in items)
        {
            var declared = item switch
            {
                ViewItem.Component component => DeclaredBindings(component.Description.Fields),
                ViewItem.Container container => DeclaredBindings(container.Items),
                _ => []
            };
            foreach (var binding in declared)
                yield return binding;
        }
    }

    private static IEnumerable<(IBoundComponent Binding, PortableValue.Record Record)> DeclaredBindings(PortableValue value)
    {
        switch (value)
        {
            case PortableValue.Record record:
                if (BoundDescriptions.Find(record) is { } binding)
                    yield return (binding, record);
                foreach (var field in record.Fields.Values)
                    foreach (var nested in DeclaredBindings(field))
                        yield return nested;
                break;
            case PortableValue.Sequence sequence:
                foreach (var item in sequence.Items)
                    foreach (var nested in DeclaredBindings(item))
                        yield return nested;
                break;
        }
    }

    private static ImmutableArray<ViewItem> RefreshBindings(ImmutableArray<ViewItem> items)
    {
        ImmutableArray<ViewItem>.Builder? updated = null;
        for (int index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var refreshed = item switch
            {
                ViewItem.Component component => RefreshComponent(component),
                ViewItem.Container container => RefreshContainer(container),
                // A placed child owns a separate snapshot and subscription lifetime.
                _ => item
            };
            if (ReferenceEquals(item, refreshed))
                continue;

            updated ??= items.ToBuilder();
            updated[index] = refreshed;
        }
        return updated?.MoveToImmutable() ?? items;
    }

    private static ViewItem.Component RefreshComponent(ViewItem.Component item)
    {
        var current = item.Description;
        var fresh = BoundDescriptions.RefreshStale(current);
        return ReferenceEquals(fresh, current) || fresh.Kind == current.Kind && Equivalent(fresh.Fields, current.Fields)
            ? item : item with { Description = fresh };
    }

    private static ViewItem.Container RefreshContainer(ViewItem.Container container)
    {
        var items = RefreshBindings(container.Items);
        return items == container.Items ? container : container with { Items = items };
    }

    private static bool Equivalent(PortableValue left, PortableValue right)
    {
        if (ReferenceEquals(left, right))
            return true;

        return (left, right) switch
        {
            (PortableValue.Record first, PortableValue.Record second) =>
                first.Fields.Count == second.Fields.Count
                && ReferenceEquals(BoundDescriptions.Find(first), BoundDescriptions.Find(second))
                && TableColumnAlignment.For(first) == TableColumnAlignment.For(second)
                && first.Fields.All(field => second.Fields.TryGetValue(field.Key, out var other) && Equivalent(field.Value, other)),
            (PortableValue.Sequence first, PortableValue.Sequence second) =>
                first.Items.Length == second.Items.Length
                && first.Items.Zip(second.Items).All(pair => Equivalent(pair.First, pair.Second)),
            (PortableValue.Variant first, PortableValue.Variant second) =>
                first.Kind == second.Kind && Equivalent(first.Fields, second.Fields),
            (PortableValue.Semantic first, PortableValue.Semantic second) =>
                first.Type == second.Type && Equivalent(first.Value, second.Value),
            _ => left.Equals(right)
        };
    }
}
