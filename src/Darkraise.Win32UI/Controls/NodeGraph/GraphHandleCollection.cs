namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>
/// The handles on one <see cref="GraphNode"/>. Every mutation tells the node, which is what keeps
/// the graph's cached edge geometry from outliving the handles it was routed between.
/// </summary>
public sealed class GraphHandleCollection(GraphNode node) : Collection<GraphHandle>
{
    protected override void InsertItem(int index, GraphHandle item)
    {
        ArgumentNullException.ThrowIfNull(item);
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
