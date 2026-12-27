using System.Collections.Immutable;

namespace R3Cli.Sessions;

/// <summary>Tracks the mounted view tree and stages changes before publishing handle ownership.</summary>
/// <param name="owner">The output session responsible for this tree.</param>
internal sealed partial class MountedViews(OutputSession owner) : IDisposable
{
    // Handles can be offered to several sessions at once. A process-wide reservation
    // excludes another candidate until this placement commits or rolls back.
    private static readonly Lock ReservationsLock = new();
    private static readonly HashSet<ViewHandle> Reservations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ViewHandle, MountedView> _mounted = new(ReferenceEqualityComparer.Instance);

    /// <summary>Stages a new root and its nested views before writing the first snapshot.</summary>
    internal PlacementChange PrepareShow(IComponent[] components) =>
        Prepare(new MountedView(new ViewHandle(), parent: null), components, newRoot: true);

    /// <summary>Stages replacement content for an active handle owned by this session.</summary>
    internal PlacementChange PrepareUpdate(ViewHandle handle, IComponent[] components) =>
        Prepare(GetActiveView(handle), components, newRoot: false);

    /// <summary>Stages a replacement for the sole task in a mounted view.</summary>
    internal PlacementChange PrepareTaskUpdate(ViewHandle handle, Func<ComponentDescription, ComponentDescription> update)
    {
        var target = GetActiveView(handle);
        if (target.Items is not [ViewItem.Component { Description.Kind: "activity-display" or "progress-display" } task])
            throw new InvalidOperationException("The view no longer contains a single task.");

        var description = update(task.Description);
        return new PlacementChange(this, target, [new ViewItem.Component(description)], [], [], [description],
            PlacementOperation.Update);
    }

    private MountedView GetActiveView(ViewHandle handle)
    {
        var target = GetMountedView(handle);
        if (handle.State == ViewState.Closed || HasClosedAncestor(target))
            throw new InvalidOperationException("The view is closed.");
        return target;
    }

    /// <summary>Gets the effective lifecycle state, including closure inherited from an enclosing view.</summary>
    internal ViewState EffectiveState(ViewHandle handle)
    {
        RequireOwner(handle);
        return handle.State == ViewState.Active && HasClosedAncestor(_mounted[handle])
            ? ViewState.Closed : handle.State;
    }

    /// <summary>Freezes the mounted view and prevents further updates to its descendants.</summary>
    internal void Close(ViewHandle handle)
    {
        RequireOwner(handle);
        if (handle.State == ViewState.Active && !HasClosedAncestor(_mounted[handle]))
            handle.State = ViewState.Closed;
    }

    /// <summary>Stages removal from a root or parent, or returns null when the view is already removed.</summary>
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

    /// <summary>Invalidates every handle in the session and releases the mounted item snapshots.</summary>
    public void Dispose()
    {
        foreach (var view in _mounted.Values)
        {
            view.Handle.State = ViewState.Removed;
            view.Items = [];
        }

        _mounted.Clear();
        _bindings.Clear();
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
                    ReplayedContainer replay => new ViewItem.Container(replay.Shell, replay.ChildField,
                        BuildItems(replay.Children, parent)),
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

    // Only the owning session publishes here, after the candidate has been presented.
    private void Publish(MountedView target, ImmutableArray<ViewItem> items,
        MountedView[] added, MountedView[] dropped)
    {
        foreach (var invalidated in dropped)
            Invalidate(invalidated);

        target.Items = items;
        IndexBindings(target);

        if (added.Length == 0)
            return;

        foreach (var current in added)
        {
            _mounted.Add(current.Handle, current);
            if (current != target)
                IndexBindings(current);
        }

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
        _bindings.Remove(target);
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

    /// <summary>Identifies the operation represented by a pending placement.</summary>
    internal enum PlacementOperation
    {
        /// <summary>Mounts a fresh root and its nested views.</summary>
        Show,

        /// <summary>Replaces content within the mounted tree.</summary>
        Update,

        /// <summary>Removes a mounted view and its descendants.</summary>
        Remove
    }

    /// <summary>Stages an update against the mounted view tree until presentation succeeds.</summary>
    /// <remarks>Dispose without committing releases any new handle reservations.</remarks>
    /// <param name="views">The mounted tree that owns the transaction.</param>
    /// <param name="target">The view to add, replace or remove.</param>
    /// <param name="items">The staged target items, or its parent's remaining items when removing a child.</param>
    /// <param name="added">The views reserved by the change.</param>
    /// <param name="dropped">The views invalidated by a replacement.</param>
    /// <param name="snapshot">The content prepared for the selected target.</param>
    /// <param name="operation">The operation to publish after rendering succeeds.</param>
    internal sealed class PlacementChange(
        MountedViews views, MountedView target, ImmutableArray<ViewItem> items,
        MountedView[] added, MountedView[] dropped, ComponentDescription[] snapshot,
        PlacementOperation operation) : IDisposable
    {
        private bool _finished;
        /// <summary>Gets the handle affected by the staged change.</summary>
        internal ViewHandle Handle => target.Handle;
        /// <summary>Gets the outermost root affected by the staged change.</summary>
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

        /// <summary>Gets the target's staged visual snapshot.</summary>
        internal ComponentDescription[] Snapshot { get; } = snapshot;

        /// <summary>Projects the requested terminal region as if the pending change were already applied.</summary>
        internal ComponentDescription[] SnapshotRegion(IReadOnlyCollection<ViewHandle> regionRoots,
            Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? project = null)
        {
            CheckPending();
            return views.SnapshotRegion(regionRoots, this, project);
        }

        /// <summary>Finds the new root under its reserved handle before it becomes mounted.</summary>
        internal MountedView? StagedRoot(ViewHandle handle) =>
            operation == PlacementOperation.Show && handle == Handle ? target : null;

        /// <summary>Checks whether the pending removal excludes the specified view from the projected region.</summary>
        internal bool Excludes(MountedView view) => operation == PlacementOperation.Remove && view == target;

        /// <summary>Gets the staged items for the target or the current items for an unaffected view.</summary>
        internal ImmutableArray<ViewItem> ItemsFor(MountedView view) =>
            operation != PlacementOperation.Remove && view == target ? items : view.Items;

        /// <summary>Publishes the staged changes and closes the transaction even if publication fails.</summary>
        internal void Commit()
        {
            CheckPending();
            try
            {
                if (operation == PlacementOperation.Remove)
                    views.PublishRemoval(target, items);
                else
                    views.Publish(target, items, added, dropped);
            }
            finally
            {
                Dispose();
            }
        }

        /// <summary>Ends the transaction and releases the reservations for handles staged by it.</summary>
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

/// <summary>Represents one mounted handle and the captured content at its position in the view tree.</summary>
/// <param name="handle">The handle exposed to the caller.</param>
/// <param name="parent">The enclosing mounted view, or null for a root.</param>
internal sealed class MountedView(ViewHandle handle, MountedView? parent)
{
    /// <summary>Gets the externally addressable handle for this mounted view.</summary>
    internal ViewHandle Handle { get; } = handle;
    /// <summary>Gets the enclosing mounted view, or null for a root.</summary>
    internal MountedView? Parent { get; } = parent;
    /// <summary>Gets or replaces the content snapshot committed for this mounted view.</summary>
    internal ImmutableArray<ViewItem> Items { get; set; } = [];
}

/// <summary>Represents a captured item in the mounted view tree.</summary>
internal abstract record ViewItem
{
    /// <summary>Stores a component whose description contains no separately mounted child views.</summary>
    /// <param name="Description">The captured component description.</param>
    internal sealed record Component(ComponentDescription Description) : ViewItem;
    /// <summary>Places a separately mounted view inside a parent snapshot.</summary>
    /// <param name="View">The child view whose current committed items are shown.</param>
    internal sealed record ChildView(MountedView View) : ViewItem;
    /// <summary>Stores a component shell whose child items can contain separately mounted views.</summary>
    /// <param name="Shell">The captured component description before inserting child items.</param>
    /// <param name="ChildField">The field into which the child descriptions are written.</param>
    /// <param name="Items">The captured content of that child field.</param>
    internal sealed record Container(ComponentDescription Shell, string ChildField, ImmutableArray<ViewItem> Items) : ViewItem;
}
