namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    internal GraphHandle? CenterGripAtForTests(GraphNode node, float screenX, float screenY) =>
        CenterGripAt(node, screenX, screenY);

    /// <summary>
    /// The centre grip of one node, if the point is inside its disc. Resolved against the node the
    /// press landed on rather than by scanning every node: a large node's centre lying under a small
    /// node stacked on it would otherwise steal a press aimed at the small one.
    /// </summary>
    internal GraphHandle? CenterGripAt(GraphNode node, float screenX, float screenY)
    {
        if (!node.Visible || !node.Connectable || EffectiveConnectMode(node) != GraphConnectMode.Center)
            return null;

        var p = ScreenToGraph(screenX, screenY);
        var centre = NodeCentre(node);
        float radius = CenterGripRadiusFor(node);
        float dx = p.X - centre.X;
        float dy = p.Y - centre.Y;

        return dx * dx + dy * dy <= radius * radius ? PerimeterGripFor(node, HandleKind.Source) : null;
    }
}
