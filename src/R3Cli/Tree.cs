using System.Collections.Immutable;

namespace R3Cli;

public abstract class TreeNode
{
    private CapturedTreeNode? _capture;
    private bool _reading;

    public abstract IReadOnlyDictionary<string, object?> Data { get; }
    public abstract IReadOnlyList<TreeNode> Children { get; }
    public abstract int? MaxChildren { get; }
    public abstract Line Presentation { get; }

    internal CapturedTreeNode? ExistingCapture => _capture;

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

    internal void Publish(CapturedTreeNode capture)
    {
        _capture = capture;
        OnCaptured();
    }

    internal void EndCapture() => _reading = false;

    internal virtual void OnCaptured() { }
}

public abstract class TreeNode<TData>(TData value) : TreeNode
{
    public TData Value { get; } = value;
}

public sealed class Tree : IComponent
{
    // One lock per construction transaction avoids lock-order cycles in overlapping trees.
    private static readonly Lock CaptureLock = new();
    private readonly ComponentDescription _description;

    public Tree(TreeNode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        Root = root;
        lock (CaptureLock)
            _description = Capture(root);
    }

    public TreeNode Root { get; }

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

    public ComponentDescription ToDescription() => _description;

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
        internal TreeNode Node { get; } = node;
        internal CapturedTreeNode Capture { get; } = capture;
        internal int NextChild { get; set; }
        internal ImmutableArray<PortableValue>.Builder ChildDescriptions { get; } =
            ImmutableArray.CreateBuilder<PortableValue>(capture.Children.Length);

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

        internal IReadOnlyDictionary<string, object?> Data(TData value) => data(value);
        internal Line Presentation(TData value) => presentation(value);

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
        internal SourceNode<TData>? Parent { get; private set; } = parent;

        public override IReadOnlyDictionary<string, object?> Data =>
            _construction is { } source ? source.Data(Value) : GetCapture(this).Data;
        public override IReadOnlyList<TreeNode> Children =>
            _construction is { } source ? source.Children(this) : GetCapture(this).Children;
        public override int? MaxChildren => null;
        public override Line Presentation =>
            _construction is { } source ? source.Presentation(Value) : GetCapture(this).Presentation;

        internal override void OnCaptured()
        {
            _construction = null;
            Parent = null;
        }
    }
}

internal readonly record struct CapturedTreeNode(
    ImmutableDictionary<string, object?> Data,
    Line Presentation,
    ImmutableArray<TreeNode> Children);
