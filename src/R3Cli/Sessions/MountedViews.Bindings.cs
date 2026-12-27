using System.Collections.Immutable;
using R3Cli.Configuration;

namespace R3Cli.Sessions;

internal sealed partial class MountedViews
{
    // Index committed owners only. Showing an unrelated static component must not
    // rediscover bindings in every response ever written by this session.
    private readonly Dictionary<MountedView, HashSet<IBoundComponent>> _bindings = [];

    /// <summary>Whether any mounted view declares a binding, including frozen views.</summary>
    internal bool HasBindings => _bindings.Count != 0;

    private void IndexBindings(MountedView view)
    {
        HashSet<IBoundComponent>? unique = null;
        foreach (var (binding, _) in DeclaredBindings(view.Items))
            (unique ??= new(ReferenceEqualityComparer.Instance)).Add(binding);

        if (unique is null)
            _bindings.Remove(view);
        else
            _bindings[view] = unique;
    }

    /// <summary>Enumerates subscriptions required by active views, excluding descendants of closed groups.</summary>
    internal IEnumerable<(ViewHandle Owner, IBoundComponent Binding)> ActiveBindings()
    {
        foreach (var (view, bindings) in _bindings)
        {
            if (view.Handle.State != ViewState.Active || HasClosedAncestor(view))
                continue;

            foreach (var binding in bindings)
                yield return (view.Handle, binding);
        }
    }

    /// <summary>Checks whether all appearances of a view's binding reflect its current value.</summary>
    internal bool BindingIsCurrent(ViewHandle owner, IBoundComponent binding) =>
        _mounted.TryGetValue(owner, out var view)
        && DeclaredBindings(view.Items).Where(entry => ReferenceEquals(entry.Binding, binding))
            .All(entry => BoundDescriptions.IsCurrent(entry.Record));

    /// <summary>Stages a replacement snapshot when recapturing a view's bindings changes its visible content.</summary>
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

    /// <summary>Stages refreshed content for multiple binding owners before any snapshot changes.</summary>
    internal BindingRefresh PrepareBindingRefresh(IEnumerable<ViewHandle> owners)
    {
        var refreshed = new Dictionary<MountedView, ImmutableArray<ViewItem>>();
        foreach (var owner in owners)
        {
            var view = GetActiveView(owner);
            var items = RefreshBindings(view.Items);
            if (items != view.Items)
                refreshed.Add(view, items);
        }
        return new BindingRefresh(this, refreshed);
    }

    /// <summary>Contains staged snapshots for a batch of binding changes.</summary>
    internal sealed class BindingRefresh(MountedViews views, Dictionary<MountedView, ImmutableArray<ViewItem>> items)
    {
        /// <summary>Gets the outermost roots affected by the batch.</summary>
        internal IEnumerable<ViewHandle> Roots => items.Keys.Select(view =>
        {
            while (view.Parent is { } parent)
                view = parent;
            return view.Handle;
        }).Distinct();

        /// <summary>Gets the output for affected owners on an append-only destination.</summary>
        internal ComponentDescription[] StableSnapshot() =>
            [.. items.Keys.Where(view => !HasRefreshedParent(view))
                .SelectMany(view => Describe(ItemsFor(view), boundItems: ItemsFor))];

        private bool HasRefreshedParent(MountedView view)
        {
            for (var parent = view.Parent; parent is not null; parent = parent.Parent)
                if (items.ContainsKey(parent))
                    return true;
            return false;
        }

        private ImmutableArray<ViewItem> ItemsFor(MountedView view) => items.GetValueOrDefault(view, view.Items);

        /// <summary>Gets the editable region as it would appear after this batch.</summary>
        internal ComponentDescription[] SnapshotRegion(IReadOnlyCollection<ViewHandle> roots,
            Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? project) =>
            views.SnapshotRegion(roots, change: null, project, ItemsFor);

        /// <summary>Publishes the staged content after writing succeeds.</summary>
        internal void Commit()
        {
            foreach (var (view, content) in items)
            {
                view.Items = content;
                views.IndexBindings(view);
            }
        }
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
