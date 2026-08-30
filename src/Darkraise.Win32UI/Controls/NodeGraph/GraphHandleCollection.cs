namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>
/// The handles on one <see cref="GraphNode"/>. Every mutation tells the node, which is what keeps
/// the graph's cached edge geometry from outliving the handles it was routed between.
/// </summary>
public sealed class GraphHandleCollection(GraphNode node) : Collection<GraphHandle>
{
    /// <summary>
    /// Handle ids are what <see cref="GraphEdge.SourceHandleId"/> and
    /// <see cref="GraphEdge.TargetHandleId"/> resolve against, so a duplicate would silently bind
    /// every edge naming it to whichever copy happens to come first. The node and edge collections
    /// guard their ids for exactly this reason; this one did not.
    /// </summary>
    private void RejectDuplicateId(GraphHandle item, GraphHandle? replacing)
    {
        foreach (var existing in this)
            if (!ReferenceEquals(existing, replacing) && string.Equals(existing.Id, item.Id, StringComparison.Ordinal))
                throw new ArgumentException($"A handle with id '{item.Id}' is already on this node.", nameof(item));
    }

    protected override void InsertItem(int index, GraphHandle item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner is not null)
            throw new ArgumentException($"Handle '{item.Id}' already belongs to a node; remove it there first.", nameof(item));
        RejectDuplicateId(item, replacing: null);
        base.InsertItem(index, item);
        item.Owner = node;
        node.OnHandlesChanged();
    }

    protected override void RemoveItem(int index)
    {
        this[index].Owner = null;
        base.RemoveItem(index);
        node.OnHandlesChanged();
    }

    protected override void SetItem(int index, GraphHandle item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!ReferenceEquals(item, this[index]) && item.Owner is not null)
            throw new ArgumentException($"Handle '{item.Id}' already belongs to a node; remove it there first.", nameof(item));
        RejectDuplicateId(item, replacing: this[index]);
        this[index].Owner = null;
        base.SetItem(index, item);
        item.Owner = node;
        node.OnHandlesChanged();
    }

    protected override void ClearItems()
    {
        foreach (var handle in this)
            handle.Owner = null;
        base.ClearItems();
        node.OnHandlesChanged();
    }
}
