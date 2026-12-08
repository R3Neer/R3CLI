using System.Collections.Immutable;

namespace R3Cli;

internal sealed class MountedViews(OutputSession owner) : IDisposable
{
    private static readonly Lock ReservationsLock = new();
    private static readonly HashSet<ViewHandle> Reservations = new(ReferenceEqualityComparer.Instance);
    private readonly List<MountedView> _roots = [];
    private readonly Dictionary<ViewHandle, MountedView> _mounted = new(ReferenceEqualityComparer.Instance);

    internal IReadOnlyList<MountedView> Roots => _roots;

    internal PlacementChange PrepareShow(IComponent[] components) =>
        Prepare(new MountedView(new ViewHandle(), parent: null), components, newRoot: true);

    internal PlacementChange PrepareUpdate(ViewHandle handle, IComponent[] components)
    {
        RequireOwner(handle);
        if (handle.State == ViewState.Removed)
            throw new InvalidOperationException("The view was removed.");

        var target = _mounted[handle];
        if (handle.State == ViewState.Closed || HasClosedAncestor(target))
            throw new InvalidOperationException("The view is closed.");
        return Prepare(target, components, newRoot: false);
    }

    internal void Close(ViewHandle handle)
    {
        RequireOwner(handle);
        if (handle.State == ViewState.Active && !HasClosedAncestor(_mounted[handle]))
            handle.State = ViewState.Closed;
    }

    internal PlacementChange? PrepareRemove(ViewHandle handle)
    {
        RequireOwner(handle);
        if (handle.State == ViewState.Removed)
            return null;

        var target = _mounted[handle];
        if (HasClosedAncestor(target))
            throw new InvalidOperationException("The view is inside a closed group.");

        var parentItems = target.Parent is { } parent ? WithoutChild(parent.Items, target) : [];
        return new PlacementChange(this, target, parentItems, [], [], [], PlacementOperation.Remove);
    }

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

    internal MountedView GetMountedView(ViewHandle handle)
    {
        RequireOwner(handle);
        return _mounted.TryGetValue(handle, out var view) ? view
            : throw new InvalidOperationException("The view was removed.");
    }

    internal ComponentDescription[] SnapshotRegion(IReadOnlyCollection<ViewHandle> regionRoots,
        Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? project = null) =>
        SnapshotRegion(regionRoots, change: null, project);

    private ComponentDescription[] SnapshotRegion(IReadOnlyCollection<ViewHandle> regionRoots, PlacementChange? change,
        Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? project)
    {
        ArgumentNullException.ThrowIfNull(regionRoots);

        var visited = new HashSet<ViewHandle>(ReferenceEqualityComparer.Instance);
        var result = new List<ComponentDescription>();
        foreach (var handle in regionRoots)
        {
            var root = change?.StagedRoot(handle) ?? GetMountedView(handle);
            if (root.Parent is not null || !visited.Add(handle))
                throw new ArgumentException("Expected distinct handles of mounted roots.", nameof(regionRoots));

            if (change?.Excludes(root) == true)
                continue;

            Projection? projection = project is not null
                ? new Projection(root.Handle, root.Handle.State == ViewState.Active, project)
                : null;
            result.AddRange(Describe(change?.ItemsFor(root) ?? root.Items, change, projection));
        }

        return [.. result];
    }

    public void Dispose()
    {
        foreach (var view in _mounted.Values)
        {
            view.Handle.State = ViewState.Removed;
            view.Items = [];
        }

        _mounted.Clear();
        _roots.Clear();
    }

    private PlacementChange Prepare(MountedView target, IComponent[] components, bool newRoot)
    {
        ArgumentNullException.ThrowIfNull(components);
        var added = new List<MountedView>();
        if (newRoot)
            added.Add(target);

        HashSet<ViewHandle> seen = new(ReferenceEqualityComparer.Instance);
        HashSet<ViewHandle> ancestors = new(ReferenceEqualityComparer.Instance);
        for (var ancestor = target; ancestor is not null; ancestor = ancestor.Parent)
            ancestors.Add(ancestor.Handle);

        var items = BuildItems(components, target);
        ComponentDescription[] snapshot = [.. Describe(items)];
        var dropped = ChildViews(target.Items).Where(child => !seen.Contains(child.Handle)).ToArray();
        var operation = newRoot ? PlacementOperation.Show : PlacementOperation.Update;
        var change = new PlacementChange(this, target, items, [.. added], dropped, snapshot, operation);
        Reserve(added);
        return change;

        ImmutableArray<ViewItem> BuildItems(IReadOnlyList<IComponent> content, MountedView parent)
        {
            var result = ImmutableArray.CreateBuilder<ViewItem>(content.Count);
            foreach (var component in content)
            {
                result.Add(component switch
                {
                    View view => new ViewItem.ChildView(BuildView(view, parent)),
                    StagesDisplay stages => new ViewItem.Container(stages.DescribeWithStages(new PortableValue.Sequence([])),
                        "stages", BuildItems(stages.Stages, parent)),
                    Help help => new ViewItem.Container(help.DescribeWithSections(new PortableValue.Sequence([])),
                        "sections", BuildItems(help.Sections, parent)),
                    Section section => new ViewItem.Container(section.DescribeWithChildren(new PortableValue.Sequence([])),
                        "children", BuildItems(section.Children, parent)),
                    null => throw new ArgumentException("Expected a non-null component.", nameof(components)),
                    _ => new ViewItem.Component(BoundDescriptions.RefreshStale(component.ToDescription()))
                });
            }
            return result.MoveToImmutable();
        }

        MountedView BuildView(View view, MountedView parent)
        {
            var handle = view.Handle;
            if (ancestors.Contains(handle))
                throw new ArgumentException("A view cannot contain itself or an ancestor.", nameof(components));
            if (!seen.Add(handle))
                throw new ArgumentException("A view cannot occupy two positions in one placement.", nameof(components));

            if (handle.Owner is { } previousOwner)
            {
                if (previousOwner == owner && _mounted.TryGetValue(handle, out var retained) && retained.Parent == parent)
                    return retained;
                throw new ArgumentException("A placed view cannot move to a different group or session.", nameof(components));
            }

            var mounted = new MountedView(handle, parent);
            added.Add(mounted);
            ancestors.Add(handle);
            mounted.Items = BuildItems(view.InitialContent, mounted);
            ancestors.Remove(handle);
            return mounted;
        }
    }

    private static void Reserve(List<MountedView> added)
    {
        if (added.Count == 0)
            return;
        lock (ReservationsLock)
        {
            foreach (var view in added)
            {
                if (view.Handle.Owner is not null || Reservations.Contains(view.Handle))
                    throw new ArgumentException("A view is already placed or reserved by another session.");
            }

            foreach (var view in added)
                Reservations.Add(view.Handle);
        }
    }

    private static void Release(MountedView[] added)
    {
        if (added.Length == 0)
            return;
        lock (ReservationsLock)
        {
            foreach (var view in added)
                Reservations.Remove(view.Handle);
        }
    }

    private void Publish(MountedView target, ImmutableArray<ViewItem> items,
        MountedView[] added, MountedView[] dropped, bool newRoot)
    {
        foreach (var invalidated in dropped)
            Invalidate(invalidated);

        target.Items = items;
        if (newRoot)
            _roots.Add(target);

        if (added.Length == 0)
            return;

        foreach (var current in added)
            _mounted.Add(current.Handle, current);

        lock (ReservationsLock)
        {
            foreach (var current in added)
                current.Handle.Bind(owner);
        }
    }

    private void PublishRemoval(MountedView target, ImmutableArray<ViewItem> parentItems)
    {
        if (target.Parent is { } parent)
            parent.Items = parentItems;
        else
            _roots.Remove(target);

        Invalidate(target);
    }

    private void RequireOwner(ViewHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (handle.Owner != owner)
            throw new InvalidOperationException("The view does not belong to this session.");
    }

    private static bool HasClosedAncestor(MountedView target)
    {
        for (var ancestor = target.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor.Handle.State == ViewState.Closed)
                return true;
        }

        return false;
    }

    private void Invalidate(MountedView target)
    {
        foreach (var child in ChildViews(target.Items))
            Invalidate(child);

        target.Items = [];
        target.Handle.State = ViewState.Removed;
        _mounted.Remove(target.Handle);
    }

    private static IEnumerable<MountedView> ChildViews(ImmutableArray<ViewItem> items)
    {
        foreach (var item in items)
        {
            if (item is ViewItem.ChildView child)
                yield return child.View;
            if (item is ViewItem.Container container)
            {
                foreach (var nested in ChildViews(container.Items))
                    yield return nested;
            }
        }
    }

    private static ImmutableArray<ViewItem> WithoutChild(ImmutableArray<ViewItem> items, MountedView target)
    {
        var retained = ImmutableArray.CreateBuilder<ViewItem>(items.Length);
        foreach (var item in items)
        {
            if (item is ViewItem.ChildView child && child.View == target)
                continue;
            retained.Add(item is ViewItem.Container container
                ? container with { Items = WithoutChild(container.Items, target) } : item);
        }
        return retained.ToImmutable();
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

    private static IEnumerable<ComponentDescription> Describe(ImmutableArray<ViewItem> items,
        PlacementChange? change = null, Projection? projection = null)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case ViewItem.Component component:
                    yield return projection is { } current
                        ? current.Apply(current.Handle, component.Description, current.Active)
                        : component.Description;
                    break;
                case ViewItem.ChildView child:
                    if (change?.Excludes(child.View) == true)
                        break;
                    var childItems = change?.ItemsFor(child.View) ?? child.View.Items;
                    yield return Description.Create("view",
                        ("children", DescribeChildren(childItems, change, projection?.For(child.View))));
                    break;
                case ViewItem.Container container:
                    var fields = container.Shell.Fields.Fields.SetItem(container.ChildField, DescribeChildren(container.Items, change, projection));
                    yield return container.Shell with { Fields = new PortableValue.Record(fields) };
                    break;
                default:
                    throw new InvalidOperationException("Unknown mounted content.");
            }
        }
    }

    private static PortableValue.Sequence DescribeChildren(ImmutableArray<ViewItem> items, PlacementChange? change,
        Projection? projection) =>
        new([.. Describe(items, change, projection).Select(item => (PortableValue)Description.AsRecord(item))]);

    private readonly record struct Projection(
        ViewHandle Handle, bool Active, Func<ViewHandle, ComponentDescription, bool, ComponentDescription> Apply)
    {
        internal Projection For(MountedView view) =>
            new(view.Handle, Active && view.Handle.State == ViewState.Active, Apply);
    }

    internal enum PlacementOperation { Show, Update, Remove }

    internal sealed class PlacementChange(
        MountedViews views, MountedView target, ImmutableArray<ViewItem> items,
        MountedView[] added, MountedView[] dropped, ComponentDescription[] snapshot,
        PlacementOperation operation) : IDisposable
    {
        private bool _finished;
        internal ViewHandle Handle => target.Handle;
        internal ViewHandle RootHandle
        {
            get
            {
                var root = target;
                while (root.Parent is { } parent)
                    root = parent;
                return root.Handle;
            }
        }

        internal ComponentDescription[] Snapshot { get; } = snapshot;

        internal ComponentDescription[] SnapshotRegion(IReadOnlyCollection<ViewHandle> regionRoots,
            Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? project = null)
        {
            CheckPending();
            return views.SnapshotRegion(regionRoots, this, project);
        }

        internal MountedView? StagedRoot(ViewHandle handle) =>
            operation == PlacementOperation.Show && handle == Handle ? target : null;

        internal bool Excludes(MountedView view) => operation == PlacementOperation.Remove && view == target;

        internal ImmutableArray<ViewItem> ItemsFor(MountedView view) =>
            operation != PlacementOperation.Remove && view == target ? items : view.Items;

        internal void Commit()
        {
            CheckPending();
            try
            {
                if (operation == PlacementOperation.Remove)
                    views.PublishRemoval(target, items);
                else
                    views.Publish(target, items, added, dropped, operation == PlacementOperation.Show);
            }
            finally
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            if (_finished)
                return;

            Release(added);
            _finished = true;
        }

        private void CheckPending()
        {
            if (_finished)
                throw new InvalidOperationException("The placement change is no longer pending.");
        }
    }
}

internal sealed class MountedView(ViewHandle handle, MountedView? parent)
{
    internal ViewHandle Handle { get; } = handle;
    internal MountedView? Parent { get; } = parent;
    internal ImmutableArray<ViewItem> Items { get; set; } = [];
}

internal abstract record ViewItem
{
    internal sealed record Component(ComponentDescription Description) : ViewItem;
    internal sealed record ChildView(MountedView View) : ViewItem;
    internal sealed record Container(ComponentDescription Shell, string ChildField, ImmutableArray<ViewItem> Items) : ViewItem;
}
