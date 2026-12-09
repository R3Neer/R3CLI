using System.Collections.Immutable;

namespace R3Cli.Sessions;

internal sealed partial class MountedViews
{
    private MountedView GetMountedView(ViewHandle handle)
    {
        RequireOwner(handle);
        return _mounted.TryGetValue(handle, out var view) ? view
            : throw new InvalidOperationException("The view was removed.");
    }

    /// <summary>Builds the current description of the requested roots, optionally projecting each component before rendering.</summary>
    internal ComponentDescription[] SnapshotRegion(IReadOnlyCollection<ViewHandle> regionRoots,
        Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? project = null) =>
        SnapshotRegion(regionRoots, change: null, project);

    private ComponentDescription[] SnapshotRegion(IReadOnlyCollection<ViewHandle> regionRoots, PlacementChange? change,
        Func<ViewHandle, ComponentDescription, bool, ComponentDescription>? project,
        Func<MountedView, ImmutableArray<ViewItem>>? boundItems = null)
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
            result.AddRange(Describe(boundItems?.Invoke(root) ?? change?.ItemsFor(root) ?? root.Items, change, projection, boundItems));
        }

        return [.. result];
    }

    private static IEnumerable<ComponentDescription> Describe(ImmutableArray<ViewItem> items,
        PlacementChange? change = null, Projection? projection = null,
        Func<MountedView, ImmutableArray<ViewItem>>? boundItems = null)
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
                    var childItems = boundItems?.Invoke(child.View) ?? change?.ItemsFor(child.View) ?? child.View.Items;
                    yield return Description.Create("view",
                        ("children", DescribeChildren(childItems, change, projection?.For(child.View), boundItems)));
                    break;
                case ViewItem.Container container:
                    var fields = container.Shell.Fields.Fields.SetItem(container.ChildField, DescribeChildren(container.Items, change, projection, boundItems));
                    yield return container.Shell with { Fields = new PortableValue.Record(fields) };
                    break;
                default:
                    throw new InvalidOperationException("Unknown mounted content.");
            }
        }
    }

    private static PortableValue.Sequence DescribeChildren(ImmutableArray<ViewItem> items, PlacementChange? change,
        Projection? projection, Func<MountedView, ImmutableArray<ViewItem>>? boundItems) =>
        new([.. Describe(items, change, projection, boundItems).Select(item => (PortableValue)Description.AsRecord(item))]);

    private readonly record struct Projection(
        ViewHandle Handle, bool Active, Func<ViewHandle, ComponentDescription, bool, ComponentDescription> Apply)
    {
        /// <summary>Derives the projection target for a child view and carries forward any closed ancestor state.</summary>
        internal Projection For(MountedView view) =>
            new(view.Handle, Active && view.Handle.State == ViewState.Active, Apply);
    }
}
