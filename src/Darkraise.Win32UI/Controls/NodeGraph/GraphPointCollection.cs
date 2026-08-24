namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>
/// An edge's waypoints, in order from source to target. Every mutation reroutes the owning edge,
/// so a caller batching several changes should replace the list through <see cref="Replace"/>.
/// </summary>
public sealed class GraphPointCollection : Collection<GraphPoint>
{
    private readonly GraphEdge _owner;

    internal GraphPointCollection(GraphEdge owner) => _owner = owner;

    /// <summary>Swap the whole list with one notification.</summary>
    public void Replace(IEnumerable<GraphPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        // Snapshot first: a caller may pass this very collection, which Clear would empty.
        var snapshot = points.ToArray();
        Items.Clear();
        foreach (var point in snapshot)
            Items.Add(point);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void InsertItem(int index, GraphPoint item)
    {
        base.InsertItem(index, item);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void RemoveItem(int index)
    {
        base.RemoveItem(index);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void SetItem(int index, GraphPoint item)
    {
        base.SetItem(index, item);
        _owner.Owner?.OnEdgeChanged(_owner);
    }

    protected override void ClearItems()
    {
        base.ClearItems();
        _owner.Owner?.OnEdgeChanged(_owner);
    }
}
