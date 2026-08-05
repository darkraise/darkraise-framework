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
        node.OnHandlesChanged();
    }

    protected override void RemoveItem(int index)
    {
        base.RemoveItem(index);
        node.OnHandlesChanged();
    }

    protected override void SetItem(int index, GraphHandle item)
    {
        ArgumentNullException.ThrowIfNull(item);
        base.SetItem(index, item);
        node.OnHandlesChanged();
    }

    protected override void ClearItems()
    {
        base.ClearItems();
        node.OnHandlesChanged();
    }
}
