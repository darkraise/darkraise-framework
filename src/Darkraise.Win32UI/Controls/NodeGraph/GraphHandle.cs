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

    public bool Connectable { get; set; } = true;
}
