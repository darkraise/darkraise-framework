namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>The edges owned by a <see cref="NodeGraph"/>. Ids are unique.</summary>
public sealed class GraphEdgeCollection(NodeGraph owner) : Collection<GraphEdge>
{
    private readonly Dictionary<string, GraphEdge> _byId = [];

    public GraphEdge? this[string id] => _byId.GetValueOrDefault(id);

    public bool TryGet(string id, out GraphEdge edge) => _byId.TryGetValue(id, out edge!);

    protected override void InsertItem(int index, GraphEdge item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner is not null)
            throw new ArgumentException($"Edge '{item.Id}' already belongs to a graph; remove it there first.", nameof(item));
        if (!_byId.TryAdd(item.Id, item))
            throw new ArgumentException($"An edge with id '{item.Id}' is already in the graph.", nameof(item));

        base.InsertItem(index, item);
        item.Owner = owner;
        owner.OnEdgeChanged(item);
        owner.RaiseEdgeAdded(item);
    }

    protected override void RemoveItem(int index)
    {
        var item = this[index];
        _byId.Remove(item.Id);
        base.RemoveItem(index);
        item.Owner = null;
        owner.OnEdgeChanged(item);
        owner.RaiseEdgeRemoved(item);
    }

    protected override void SetItem(int index, GraphEdge item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var existing = this[index];
        if (ReferenceEquals(existing, item))
            return;
        if (item.Owner is not null)
            throw new ArgumentException($"Edge '{item.Id}' already belongs to a graph; remove it there first.", nameof(item));

        if (!string.Equals(existing.Id, item.Id, StringComparison.Ordinal) && _byId.ContainsKey(item.Id))
            throw new ArgumentException($"An edge with id '{item.Id}' is already in the graph.", nameof(item));

        _byId.Remove(existing.Id);
        base.SetItem(index, item);
        existing.Owner = null;
        _byId[item.Id] = item;
        item.Owner = owner;

        // Both ids must be announced: the replaced edge's cached geometry is keyed by its own id.
        owner.OnEdgeChanged(existing);
        owner.OnEdgeChanged(item);
        owner.OnEdgeReplaced(existing.Id, item.Id);

        // Branch on the id, mirroring GraphNodeCollection.SetItem. This collection does NOT branch
        // for its own bookkeeping, so without this a swap under a DIFFERENT id would announce a
        // "replacement" whose event args are documented as carrying the same id - and the node side
        // would meanwhile announce the same operation as a removal plus an addition. An undo stack
        // keyed by id cannot reconcile the two.
        if (string.Equals(existing.Id, item.Id, StringComparison.Ordinal))
        {
            // Same id, possibly different ends: the endpoint index is keyed by node, so it must
            // follow the new edge or a move of its real ends would leave its route untouched.
            owner.ReindexReplacedEdge(existing, item);
            owner.RaiseEdgeReplaced(existing, item);
        }
        else
        {
            owner.RaiseEdgeRemoved(existing);
            owner.RaiseEdgeAdded(item);
        }
    }

    protected override void ClearItems()
    {
        var removed = this.ToArray();
        _byId.Clear();
        base.ClearItems();
        foreach (var edge in removed)
        {
            edge.Owner = null;
            owner.OnEdgeChanged(edge);
            owner.RaiseEdgeRemoved(edge);
        }
    }
}
