namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>Whether this node's name is drawn outside its box rather than within its content.</summary>
    internal bool HasOutsideLabel(GraphNode node) => ResolvedLabelPlacement(node) != LabelPlacement.Inside;

    /// <summary>
    /// What a node's caption should actually read, once it moves outside the box. A node whose
    /// content this graph's own template built falls back to the id the way that content already
    /// does (<see cref="BuildLabelCard"/>), so hiding the name inside does not also erase it
    /// outside. A custom template's content is not the graph's to name, so it gets
    /// <see cref="GraphNode.Label"/> alone, unfilled — the same string <see cref="ShapeContent"/>
    /// paints for a shape.
    /// </summary>
    internal string? CaptionText(GraphNode node) => _builtInLabels.ContainsKey(node.Id) ? node.Label ?? node.Id : node.Label;

    /// <summary>
    /// Where a node's name is drawn, in graph units relative to the node's top-left. A shape asks its
    /// own geometry, which knows that a diamond's caption cannot sit where a rectangle's does; every
    /// other template gets the same strip the shapes use for an outside caption, so a name reads the
    /// same whatever the node is made of. Measured against the whole BOX rather than the content
    /// rectangle: a template's built-in content collapses to nothing the moment its caption moves
    /// out (<see cref="MeasureNodeContent"/>), so the box is padding on every side with nothing
    /// inside it — positioning "below the content" would then land the strip back inside that
    /// padding rather than past it.
    /// <para/>
    /// A reserved caption is not measured against the raw box: it shrinks the reference height by
    /// the band it claimed and, for an above placement, shifts the origin down by that same band —
    /// otherwise the strip would land where a caption drawn beyond the footprint belongs, a band past
    /// where the box the band grew now actually ends. With nothing reserved the band is zero and the
    /// reference reduces to the node's raw box, which is what an unreserved caption is measured
    /// against. Clamped rather than left to go negative: an explicit size smaller than its own
    /// reserved band would otherwise hand a shape's geometry a height below zero.
    /// </summary>
    internal GraphBounds CaptionRect(GraphNode node)
    {
        var placement = ResolvedLabelPlacement(node);
        float band = ReservedCaptionBand(node);
        float w = node.EffectiveWidth;
        float h = MathF.Max(0f, node.EffectiveHeight - band);
        float originY = placement == LabelPlacement.Above ? band : 0f;
        var rect =
            node.Geometry is not null || node.Shape is not null
                ? node.ResolvedGeometry.LabelRect(w, h, placement)
                : ShapeMath.LabelStrip(w, h, placement);

        return new GraphBounds(rect.X, rect.Y + originY, rect.Width, rect.Height);
    }
}
