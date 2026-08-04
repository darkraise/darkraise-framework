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
        if (!string.Equals(existing.Id, item.Id, StringComparison.Ordinal) && _byId.ContainsKey(item.Id))
            throw new ArgumentException($"A node with id '{item.Id}' is already in the graph.", nameof(item));

        _byId.Remove(existing.Id);
        base.SetItem(index, item);
        existing.Owner = null;
        owner.OnNodeRemoved(existing);
        _byId[item.Id] = item;
        item.Owner = owner;
        owner.OnNodeAdded(item);
    }

    protected override void ClearItems()
    {
        var removed = this.ToArray();
        _byId.Clear();
        base.ClearItems();
        foreach (var node in removed)
        {
            node.Owner = null;
            owner.OnNodeRemoved(node);
        }
    }
}
