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

    internal void Remove(ViewHandle handle)
    {
        RequireOwner(handle);
        if (handle.State == ViewState.Removed)
            return;

        var target = _mounted[handle];
        if (HasClosedAncestor(target))
            throw new InvalidOperationException("The view is inside a closed group.");

        if (target.Parent is { } parent)
            parent.Items = WithoutChild(parent.Items, target);
        else
            _roots.Remove(target);

        Invalidate(target);
    }

    internal MountedView GetMountedView(ViewHandle handle)
    {
        RequireOwner(handle);
        return _mounted.TryGetValue(handle, out var view) ? view
            : throw new InvalidOperationException("The view was removed.");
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
        var snapshot = Describe(items);
        var dropped = ChildViews(target.Items).Where(child => !seen.Contains(child.Handle)).ToArray();
        var change = new PlacementChange(this, target, items, [.. added], dropped, snapshot, newRoot);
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
                    Section section => new ViewItem.Section(section, BuildItems(section.Children, parent)),
                    null => throw new ArgumentException("Expected a non-null component.", nameof(components)),
                    _ => new ViewItem.Component(component.ToDescription())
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

        foreach (var current in added)
            _mounted.Add(current.Handle, current);

        lock (ReservationsLock)
        {
            foreach (var current in added)
                current.Handle.Bind(owner);
        }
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
            if (item is ViewItem.Section section)
            {
                foreach (var nested in ChildViews(section.Items))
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
            retained.Add(item is ViewItem.Section section
                ? section with { Items = WithoutChild(section.Items, target) } : item);
        }
        return retained.ToImmutable();
    }

    private static ComponentDescription[] Describe(ImmutableArray<ViewItem> items) => [.. items.Select(DescribeItem)];

    private static ComponentDescription DescribeItem(ViewItem item)
    {
        return item switch
        {
            ViewItem.Component component => component.Description,
            ViewItem.ChildView child => Description.Create("view", ("children", DescribeChildren(child.View.Items))),
            ViewItem.Section section => section.Source.DescribeWithChildren(DescribeChildren(section.Items)),
            _ => throw new InvalidOperationException("Unknown mounted content.")
        };
    }

    private static PortableValue.Sequence DescribeChildren(ImmutableArray<ViewItem> items) =>
        new([.. items.Select(item => (PortableValue)Description.AsRecord(DescribeItem(item)))]);

    internal sealed class PlacementChange(
        MountedViews views, MountedView target, ImmutableArray<ViewItem> items,
        MountedView[] added, MountedView[] dropped, ComponentDescription[] snapshot, bool newRoot) : IDisposable
    {
        private bool _finished;
        internal ViewHandle Handle => target.Handle;
        internal ComponentDescription[] Snapshot { get; } = snapshot;

        internal void Commit()
        {
            if (_finished)
                throw new InvalidOperationException("The placement change is no longer pending.");

            try
            {
                views.Publish(target, items, added, dropped, newRoot);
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
    internal sealed record Section(R3Cli.Section Source, ImmutableArray<ViewItem> Items) : ViewItem;
}
