namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>Whether this node's name is drawn outside its box rather than within its content.</summary>
    internal bool HasOutsideLabel(GraphNode node) => ResolvedLabelPlacement(node) != LabelPlacement.Inside;

    /// <summary>
    /// Where a node's name is drawn, in graph units relative to the node's top-left. A shape asks its
    /// own geometry, which knows that a diamond's caption cannot sit where a rectangle's does; every
    /// other template gets the same strip the shapes use for an outside caption, so a name reads the
    /// same whatever the node is made of. Measured against the whole BOX rather than the content
    /// rectangle: a template's built-in content collapses to nothing the moment its caption moves
    /// out (<see cref="MeasureNodeContent"/>), so the box is padding on every side with nothing
    /// inside it — positioning "below the content" would then land the strip back inside that
    /// padding rather than past it.
    /// </summary>
    internal GraphBounds CaptionRect(GraphNode node)
    {
        var placement = ResolvedLabelPlacement(node);
        float w = node.EffectiveWidth;
        float h = node.EffectiveHeight;
        var rect = node.Shape is { } shape
            ? ShapeGeometryRegistry.For(shape).LabelRect(w, h, placement)
            : ShapeMath.LabelStrip(w, h, placement);

        return new GraphBounds(rect.X, rect.Y, rect.Width, rect.Height);
    }
}
