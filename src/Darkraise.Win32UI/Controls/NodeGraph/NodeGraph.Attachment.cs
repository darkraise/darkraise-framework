namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A node's attachment changed. Carries the PREVIOUS parent id as well as the current one, because
/// by the time a handler runs the node's own <see cref="GraphNode.ParentId"/> already holds the new
/// value — an event carrying only the node would announce the change without saying what to restore,
/// which is precisely what a command stack needs.
/// <para/>
/// Declared here rather than in <c>NodeGraphEvents.cs</c>: that file is shared with three other
/// features, and keeping the attachment feature's args beside the partial-class file that owns the
/// feature keeps the two from contending for the same file.
/// </summary>
public sealed class GraphNodeAttachmentChangedEventArgs(GraphNode node, string? previousParentId, string? currentParentId)
    : EventArgs
{
    public GraphNode Node { get; } = node;

    public string? PreviousParentId { get; } = previousParentId;

    public string? CurrentParentId { get; } = currentParentId;
}

public partial class NodeGraph
{
    /// <summary>
    /// Raised after a node's <see cref="GraphNode.ParentId"/> changes. Attachment is model state a
    /// command stack has to be able to undo, so it is announced like the other model changes rather
    /// than left as a silent property write.
    /// </summary>
    public event EventHandler<GraphNodeAttachmentChangedEventArgs>? NodeAttachmentChanged;

    /// <summary>
    /// Parent id to child ids. Maintained through add, remove, replace and reparent so
    /// <see cref="DescendantsOf"/> costs the subtree rather than the whole graph — it runs on every
    /// position write, and a drag writes one per mouse move per node, which made a wide attachment
    /// shape quadratic. Measured at 6.01 ms per write with 199 children before this existed.
    /// </summary>
    private readonly Dictionary<string, List<string>> _childIds = [];

    /// <summary>Counts nodes examined by an attachment walk. Test seam for the cost this index exists
    /// to remove — a correctness test cannot see an algorithmic regression, only a slow one.</summary>
    internal int NodeScansForTests { get; private set; }

    internal void IndexAttachment(GraphNode node, string? previousParentId)
    {
        if (previousParentId is { } previous && _childIds.TryGetValue(previous, out var siblings))
        {
            siblings.Remove(node.Id);
            if (siblings.Count == 0)
                _childIds.Remove(previous);
        }

        if (node.ParentId is { } parent)
        {
            if (!_childIds.TryGetValue(parent, out var children))
                _childIds[parent] = children = [];
            if (!children.Contains(node.Id))
                children.Add(node.Id);
        }
    }

    internal void UnindexAttachment(GraphNode node)
    {
        if (node.ParentId is { } parent && _childIds.TryGetValue(parent, out var siblings))
        {
            siblings.Remove(node.Id);
            if (siblings.Count == 0)
                _childIds.Remove(parent);
        }

        // The node's OWN children list is deliberately left in place. Its children stay in the graph
        // holding dangling parent ids — that is GraphNode.ParentId's documented contract, because
        // re-adding the parent is what undoing its removal does — and dropping the list here would
        // mean the re-added parent came back with no children, silently. The walks already filter
        // unresolvable ids, so a list whose parent is absent reaches nothing meanwhile, and it
        // empties itself as those children are removed in their own turn.
    }

    internal void OnNodeAttachmentChanged(GraphNode node, string? previousParentId)
    {
        NoteAttachment(node);
        IndexAttachment(node, previousParentId);
        ResortHosts();
        NodeAttachmentChanged?.Invoke(this, new GraphNodeAttachmentChangedEventArgs(node, previousParentId, node.ParentId));
        Invalidate();
    }

    /// <summary>
    /// Set once any node in this graph has ever been attached to another. A graph that never uses
    /// attachment — every graph in the framework's own demos — then pays nothing for the feature,
    /// which matters because this runs on every position write, and an interactive drag writes a
    /// position per mouse move per dragged node. Sticky rather than reference-counted: detaching
    /// everything is not worth tracking to save one list walk.
    /// </summary>
    private bool _hasAttachments;

    internal void NoteAttachment(GraphNode node)
    {
        if (node.ParentId is not null)
            _hasAttachments = true;
    }

    /// <summary>
    /// Move every descendant of <paramref name="node"/> by the same delta. This is the entirety of
    /// what a parent does to its children — see <see cref="GraphNode.ParentId"/>.
    /// </summary>
    internal void ShiftDescendants(GraphNode node, float dx, float dy)
    {
        if (!_hasAttachments || (dx == 0f && dy == 0f))
            return;

        foreach (var descendant in DescendantsOf(node))
            descendant.OffsetWithoutCascade(dx, dy);
    }

    /// <summary>
    /// Whether any node in <paramref name="candidates"/> is an ancestor of <paramref name="node"/>.
    /// Cycle-safe for the same reason <see cref="DescendantsOf"/> is.
    /// </summary>
    internal bool HasAncestorIn(GraphNode node, IReadOnlyList<GraphNode> candidates)
    {
        HashSet<string> visited = [];
        var current = ParentOf(node);

        while (current is not null && visited.Add(current.Id))
        {
            foreach (var candidate in candidates)
                if (ReferenceEquals(candidate, current))
                    return true;

            current = ParentOf(current);
        }

        return false;
    }

    /// <summary>
    /// The node <paramref name="node"/> is attached to, or null when it is unattached or its parent
    /// id names a node that is not in the graph. See <see cref="GraphNode.ParentId"/> for why a
    /// dangling id resolves to null instead of throwing.
    /// </summary>
    public GraphNode? ParentOf(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.ParentId is { } id ? Nodes[id] : null;
    }

    /// <summary>Every node attached directly to <paramref name="node"/>, in model order.</summary>
    public IReadOnlyList<GraphNode> ChildrenOf(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!_childIds.TryGetValue(node.Id, out var childIds))
            return [];

        List<GraphNode> children = [];
        foreach (string id in childIds)
        {
            NodeScansForTests++;
            if (Nodes[id] is { } child)
                children.Add(child);
        }

        return children;
    }

    /// <summary>
    /// Every node attached to <paramref name="node"/>, directly or transitively, breadth-first.
    /// Scans the node list once per level rather than keeping a child index: attachment is rare in
    /// practice, the walk runs on moves and not on paint, and an index would have to be maintained
    /// through add, remove, replace and reparent for a lookup nothing has been shown to need.
    /// <para/>
    /// Cycle-safe by construction. A document loaded before the cycle guard existed, or one hand
    /// edited, can carry a loop, and a walk that trusted the chain would never return.
    /// </summary>
    public IReadOnlyList<GraphNode> DescendantsOf(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        List<GraphNode> result = [];
        HashSet<string> seen = [node.Id];
        Queue<string> pending = new();
        pending.Enqueue(node.Id);

        while (pending.Count > 0)
        {
            string parentId = pending.Dequeue();
            if (!_childIds.TryGetValue(parentId, out var childIds))
                continue;

            foreach (string id in childIds)
            {
                NodeScansForTests++;
                if (!seen.Add(id) || Nodes[id] is not { } candidate)
                    continue;

                result.Add(candidate);
                pending.Enqueue(id);
            }
        }

        return result;
    }

    /// <summary>
    /// Whether attaching <paramref name="node"/> to <paramref name="parentId"/> would close a loop.
    /// Walks up from the proposed parent rather than down from the node, so it costs the depth of
    /// one chain instead of a full subtree scan.
    /// </summary>
    internal bool WouldCycle(GraphNode node, string parentId)
    {
        HashSet<string> visited = [];
        var current = Nodes[parentId];

        while (current is not null)
        {
            if (ReferenceEquals(current, node) || current.Id == node.Id)
                return true;

            // An ancestor chain that revisits a node is ALREADY cyclic. Refusing here stops the
            // walk and refuses the attachment, which is the right answer on both counts.
            if (!visited.Add(current.Id))
                return true;

            current = current.ParentId is { } next ? Nodes[next] : null;
        }

        return false;
    }
}
