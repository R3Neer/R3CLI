using System.Collections.Immutable;

namespace R3Cli;

/// <summary>Defines one tree node's named data, ordered children and visible line.</summary>
/// <remarks>The first tree construction captures the fields, child order and line on the node. Reusing the node reuses that snapshot.</remarks>
public abstract class TreeNode
{
    private CapturedTreeNode? _capture;
    private bool _reading;

    /// <summary>Gets the structured fields stored with this node.</summary>
    public abstract IReadOnlyDictionary<string, object?> Data { get; }

    /// <summary>Gets the child nodes in traversal order.</summary>
    public abstract IReadOnlyList<TreeNode> Children { get; }

    /// <summary>Gets a limit for the number of children, or null for no limit.</summary>
    public abstract int? MaxChildren { get; }

    /// <summary>Gets the inline line shown beside this node's branch.</summary>
    public abstract Line Presentation { get; }

    /// <summary>Gets the committed snapshot for a node that has already been captured.</summary>
    internal CapturedTreeNode? ExistingCapture => _capture;

    // Reading a node and publishing its capture are separate. A failed tree
    // construction must leave uncaptured nodes available for another attempt.
    /// <summary>Captures and validates the node's data, visible line and children.</summary>
    /// <remarks>The tree construction transaction publishes the snapshot after it validates the complete hierarchy.</remarks>
    internal CapturedTreeNode ReadCapture()
    {
        if (_reading)
            throw new InvalidOperationException("Tree node capture cannot be reentered.");
        _reading = true;

        try
        {
            var fields = Data ?? throw new ArgumentException("A tree node must provide a data mapping.");
            var children = Children ?? throw new ArgumentException("A tree node must provide a child list.");
            var presentation = Presentation ?? throw new ArgumentException("A tree node must provide a line.");
            int? limit = MaxChildren;
            if (limit < 0)
                throw new ArgumentException("A tree node's maximum child count cannot be negative.");

            ImmutableArray<TreeNode> capturedChildren = [.. children];
            if (limit is int maximum && capturedChildren.Length > maximum)
                throw new ArgumentException($"A tree node declared a maximum of {maximum} children.");
            if (capturedChildren.Contains(null!))
                throw new ArgumentException("A tree node cannot contain a null child.");

            return new(fields.ToImmutableDictionary(StringComparer.Ordinal), presentation, capturedChildren);
        }
        catch
        {
            _reading = false;
            throw;
        }
    }

    /// <summary>Publishes the validated node snapshot and lets derived implementations discard construction state.</summary>
    internal void Publish(CapturedTreeNode capture)
    {
        _capture = capture;
        OnCaptured();
    }

    /// <summary>Releases the reentrancy guard so an abandoned capture can be retried.</summary>
    internal void EndCapture() => _reading = false;

    /// <summary>Runs after the snapshot is published and allows implementations to release temporary references.</summary>
    internal virtual void OnCaptured() { }
}

/// <summary>Provides a source value for a typed tree node that defines its own fields and line.</summary>
/// <typeparam name="TData">The type of the original source object.</typeparam>
/// <param name="value">The original value to capture.</param>
public abstract class TreeNode<TData>(TData value) : TreeNode
{
    /// <summary>Gets the source value captured by this node.</summary>
    public TData Value { get; } = value;
}

/// <summary>Captures a single-root hierarchy for rendering and structured export.</summary>
public sealed class Tree : IComponent
{
    // One lock per construction transaction avoids lock-order cycles in overlapping trees.
    private static readonly Lock CaptureLock = new();
    private readonly ComponentDescription _description;

    /// <summary>Captures the node hierarchy from its root and validates its shape.</summary>
    /// <param name="root">The root of the tree to capture.</param>
    public Tree(TreeNode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        Root = root;
        lock (CaptureLock)
            _description = Capture(root);
    }

    /// <summary>Gets the original root node used to construct the tree.</summary>
    public TreeNode Root { get; }

    /// <summary>Builds a tree from a root value and three projections for children, data and presentation.</summary>
    /// <typeparam name="TData">The type of the original source object.</typeparam>
    /// <param name="root">The source value for the single root node.</param>
    /// <param name="data">A selector returning the named structured fields for the current node.</param>
    /// <param name="children">A selector returning the current node's children in order.</param>
    /// <param name="presentation">A selector returning the line drawn for the current node.</param>
    /// <returns>The captured tree ready for display or structured export.</returns>
    public static Tree From<TData>(TData root,
        Func<TData, IReadOnlyDictionary<string, object?>> data,
        Func<TData, IEnumerable<TData>> children,
        Func<TData, Line> presentation)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(children);
        ArgumentNullException.ThrowIfNull(presentation);

        var source = new SourceConstruction<TData>(data, children, presentation);
        return new Tree(source.Wrap(root, parent: null));
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription() => _description;

    /// <summary>Gets the committed snapshot for a node that has completed tree construction.</summary>
    internal static CapturedTreeNode GetCapture(TreeNode node)
    {
        lock (CaptureLock)
            return node.ExistingCapture ?? throw new InvalidOperationException("The tree node has not been captured.");
    }

    private static ComponentDescription Capture(TreeNode root)
    {
        Dictionary<TreeNode, CapturedTreeNode> pending = new(ReferenceEqualityComparer.Instance);
        HashSet<TreeNode> visited = new(ReferenceEqualityComparer.Instance);
        HashSet<TreeNode> ancestors = new(ReferenceEqualityComparer.Instance);

        try
        {
            Stack<CaptureFrame> stack = new();
            stack.Push(Enter(root));
            PortableValue.Record? rootDescription = null;

            while (stack.TryPeek(out var frame))
            {
                if (frame.NextChild < frame.Capture.Children.Length)
                {
                    stack.Push(Enter(frame.Capture.Children[frame.NextChild++]));
                    continue;
                }

                stack.Pop();
                ancestors.Remove(frame.Node);
                var capturedDescription = frame.Describe();
                if (stack.TryPeek(out var parent))
                    parent.ChildDescriptions.Add(capturedDescription);
                else
                    rootDescription = capturedDescription;
            }

            var description = Description.Create("tree", ("root", rootDescription!));
            foreach (var (node, capture) in pending)
                node.Publish(capture);
            return description;
        }
        finally
        {
            foreach (var node in pending.Keys)
                node.EndCapture();
        }

        CaptureFrame Enter(TreeNode node)
        {
            if (ancestors.Contains(node))
                throw new ArgumentException("A tree cannot contain a cycle.");
            if (!visited.Add(node))
                throw new ArgumentException("A tree node cannot occupy two positions in one tree.");

            if (node.ExistingCapture is not { } capture)
            {
                capture = node.ReadCapture();
                pending.Add(node, capture);
            }

            ancestors.Add(node);
            return new CaptureFrame(node, capture);
        }
    }

    private sealed class CaptureFrame(TreeNode node, CapturedTreeNode capture)
    {
        /// <summary>Gets the source node occupying this position in the traversal.</summary>
        internal TreeNode Node { get; } = node;
        /// <summary>Gets the immutable snapshot for this traversal position.</summary>
        internal CapturedTreeNode Capture { get; } = capture;
        /// <summary>Gets or sets the index of the next child to visit.</summary>
        internal int NextChild { get; set; }
        /// <summary>Accumulates the finished child descriptions in their original order.</summary>
        internal ImmutableArray<PortableValue>.Builder ChildDescriptions { get; } =
            ImmutableArray.CreateBuilder<PortableValue>(capture.Children.Length);

        /// <summary>Builds the visual node from its line and ordered child descriptions.</summary>
        internal PortableValue.Record Describe() => new(ImmutableDictionary<string, PortableValue>.Empty
            .Add("line", Description.AsRecord(Capture.Presentation.ToDescription()))
            .Add("children", new PortableValue.Sequence(ChildDescriptions.MoveToImmutable())));
    }

    private sealed class SourceConstruction<TData>(
        Func<TData, IReadOnlyDictionary<string, object?>> data,
        Func<TData, IEnumerable<TData>> children,
        Func<TData, Line> presentation)
    {
        private readonly Dictionary<object, SourceNode<TData>> _references = new(ReferenceEqualityComparer.Instance);

        /// <summary>Adapts source objects to nodes, preserving reference identity and checking recurring scalar ancestors.</summary>
        internal SourceNode<TData> Wrap(TData value, SourceNode<TData>? parent)
        {
            if (value is not null and not string && !value.GetType().IsValueType)
            {
                if (_references.TryGetValue(value, out var existing))
                    return existing;
                var node = new SourceNode<TData>(value, this, parent);
                _references.Add(value, node);
                return node;
            }

            // Scalars have no source object identity. Repeated siblings are independent occurrences.
            for (var ancestor = parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (EqualityComparer<TData>.Default.Equals(value, ancestor.Value))
                    throw new ArgumentException("A tree cannot contain a recurring scalar ancestor.");
            }
            return new SourceNode<TData>(value, this, parent);
        }

        /// <summary>Projects the source value to the fields carried by the node.</summary>
        internal IReadOnlyDictionary<string, object?> Data(TData value) => data(value);
        /// <summary>Projects the source value to the line drawn for the node.</summary>
        internal Line Presentation(TData value) => presentation(value);

        /// <summary>Adapts child source values in their declared order.</summary>
        internal IReadOnlyList<TreeNode> Children(SourceNode<TData> node)
        {
            var values = children(node.Value) ?? throw new ArgumentException("The children selector returned null.");
            return values.Select(value => (TreeNode)Wrap(value, node)).ToImmutableArray();
        }
    }

    private sealed class SourceNode<TData>(
        TData value, SourceConstruction<TData> construction, SourceNode<TData>? parent) : TreeNode<TData>(value)
    {
        private SourceConstruction<TData>? _construction = construction;
        /// <summary>Tracks the source parent while detecting recurring scalar ancestors during construction.</summary>
        internal SourceNode<TData>? Parent { get; private set; } = parent;

        /// <inheritdoc />
        public override IReadOnlyDictionary<string, object?> Data =>
            _construction is { } source ? source.Data(Value) : GetCapture(this).Data;
        /// <inheritdoc />
        public override IReadOnlyList<TreeNode> Children =>
            _construction is { } source ? source.Children(this) : GetCapture(this).Children;
        /// <inheritdoc />
        public override int? MaxChildren => null;
        /// <inheritdoc />
        public override Line Presentation =>
            _construction is { } source ? source.Presentation(Value) : GetCapture(this).Presentation;

        /// <summary>Releases the projection callbacks and ancestry after the node becomes independent of the construction.</summary>
        internal override void OnCaptured()
        {
            _construction = null;
            Parent = null;
        }
    }
}

/// <summary>Captures the three projections of a node when its tree is constructed.</summary>
/// <param name="Data">The named source fields retained for structured export.</param>
/// <param name="Presentation">The line drawn for the node.</param>
/// <param name="Children">The child nodes in declared order.</param>
internal readonly record struct CapturedTreeNode(
    ImmutableDictionary<string, object?> Data,
    Line Presentation,
    ImmutableArray<TreeNode> Children);
