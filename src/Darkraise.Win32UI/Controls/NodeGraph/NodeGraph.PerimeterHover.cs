namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    internal bool InPerimeterBandForTests(GraphNode node, GraphPoint p) => InPerimeterBand(node, p);

    internal GraphHandle? PerimeterBandGripAtForTests(GraphNode node, float screenX, float screenY) =>
        PerimeterBandGripAt(node, screenX, screenY);

    /// <summary>
    /// Whether a graph point lies in the connect band just inside the node's outline. The test is
    /// radial rather than a true distance-to-outline, because <see cref="IShapeGeometry"/> answers
    /// only "where does the outline sit along this ray" — exact for the star-convex shapes, which is
    /// nearly all of them, and an accepted approximation on concave art shapes where "N units inside
    /// the outline" has no single meaning anyway.
    /// </summary>
    internal bool InPerimeterBand(GraphNode node, GraphPoint p)
    {
        float w = node.EffectiveWidth;
        float h = node.EffectiveHeight;
        var geometry = ShapeGeometryRegistry.For(node.Shape ?? GraphShape.Rectangle);
        var local = geometry.PerimeterToward(w, h, new GraphPoint(p.X - node.X, p.Y - node.Y));

        float outlineDistance = MathF.Sqrt((local.X - w / 2f) * (local.X - w / 2f) + (local.Y - h / 2f) * (local.Y - h / 2f));

        var centre = NodeCentre(node);
        float distance = MathF.Sqrt((p.X - centre.X) * (p.X - centre.X) + (p.Y - centre.Y) * (p.Y - centre.Y));

        return distance <= outlineDistance && distance >= outlineDistance - Options.Interaction.PerimeterHoverBand;
    }

    /// <summary>
    /// The connect grip for a band press on one node, scoped to that node for the same reason the
    /// centre disc is: the press path already knows which host it landed on.
    /// </summary>
    internal GraphHandle? PerimeterBandGripAt(GraphNode node, float screenX, float screenY)
    {
        if (!node.Visible || !node.Connectable || EffectiveConnectMode(node) != GraphConnectMode.PerimeterHover)
            return null;

        return InPerimeterBand(node, ScreenToGraph(screenX, screenY)) ? PerimeterGripFor(node, HandleKind.Source) : null;
    }
}
