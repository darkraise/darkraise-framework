namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>
/// The nodes owned by a <see cref="NodeGraph"/>. Ids are unique, and removing a node also
/// removes every edge incident to it.
/// </summary>
public sealed class GraphNodeCollection(NodeGraph owner) : Collection<GraphNode>
{
    private readonly Dictionary<string, GraphNode> _byId = [];

    public GraphNode? this[string id] => _byId.GetValueOrDefault(id);

    public bool TryGet(string id, out GraphNode node) => _byId.TryGetValue(id, out node!);

    protected override void InsertItem(int index, GraphNode item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner is not null)
            throw new ArgumentException($"Node '{item.Id}' already belongs to a graph; remove it there first.", nameof(item));
        if (!_byId.TryAdd(item.Id, item))
            throw new ArgumentException($"A node with id '{item.Id}' is already in the graph.", nameof(item));

        base.InsertItem(index, item);
        item.Owner = owner;
        owner.OnNodeAdded(item);
    }

    protected override void RemoveItem(int index)
    {
        var item = this[index];
        _byId.Remove(item.Id);
        base.RemoveItem(index);
        item.Owner = null;
        owner.OnNodeRemoved(item);
    }

    protected override void SetItem(int index, GraphNode item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var existing = this[index];
        if (ReferenceEquals(existing, item))
            return;
        if (item.Owner is not null)
            throw new ArgumentException($"Node '{item.Id}' already belongs to a graph; remove it there first.", nameof(item));

        bool sameId = string.Equals(existing.Id, item.Id, StringComparison.Ordinal);
        if (!sameId && _byId.ContainsKey(item.Id))
            throw new ArgumentException($"A node with id '{item.Id}' is already in the graph.", nameof(item));

        _byId.Remove(existing.Id);
        base.SetItem(index, item);
        existing.Owner = null;
        _byId[item.Id] = item;
        item.Owner = owner;

        // Identity in this model is the id string — edges reference SourceId/TargetId, never
        // object references. A same-id replacement leaves every incident edge resolvable, so
        // cascading would delete edges on a false premise.
        if (sameId)
        {
            owner.OnNodeReplaced(existing, item);
        }
        else
        {
            owner.OnNodeRemoved(existing);
            owner.OnNodeAdded(item);
        }
    }

    /// <summary>
    /// One clear is one user-level operation, so it raises one SelectionChanged. Each
    /// <see cref="NodeGraph.OnNodeRemoved"/> opens a batch of its own and closes it again, so with
    /// selected edges hanging off different nodes the per-node cascades pruned them on separate
    /// passes and announced each one separately — Spec 1 §7 asks for exactly one.
    /// </summary>
    protected override void ClearItems()
    {
        var removed = this.ToArray();
        _byId.Clear();
        base.ClearItems();

        owner.BeginSelectionBatch();
        try
        {
            foreach (var node in removed)
            {
                node.Owner = null;
                owner.OnNodeRemoved(node);
            }
        }
        finally
        {
            owner.EndSelectionBatch();
        }
    }
}
