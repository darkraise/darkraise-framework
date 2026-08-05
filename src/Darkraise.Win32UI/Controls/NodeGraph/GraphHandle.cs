namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A connection point on a node's border. Handles are not controls — the node host paints
/// them and the graph hit-tests them geometrically.
/// </summary>
public sealed class GraphHandle
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public HandleKind Kind { get; init; } = HandleKind.Source;

    public HandleSide Side { get; init; } = HandleSide.Right;

    /// <summary>Position along the side, 0 at the top or left corner and 1 at the bottom or right.</summary>
    public float Alignment { get; init; } = 0.5f;

    /// <summary>Extra displacement in graph units, applied after <see cref="Alignment"/>.</summary>
    public GraphPoint Offset { get; init; }

    private bool _connectable = true;

    /// <summary>
    /// Whether this handle may start or accept a connection. Notifies through its node for the same
    /// reason <see cref="GraphNode.Connectable"/> does: an unconnectable handle is not painted, and
    /// a silent change would leave it on screen and ungrabbable.
    /// </summary>
    public bool Connectable
    {
        get => _connectable;
        set
        {
            if (_connectable == value)
                return;
            _connectable = value;
            Owner?.OnHandleRestyled();
        }
    }

    /// <summary>The node this handle belongs to, maintained by <see cref="GraphHandleCollection"/>.</summary>
    internal GraphNode? Owner { get; set; }
}
