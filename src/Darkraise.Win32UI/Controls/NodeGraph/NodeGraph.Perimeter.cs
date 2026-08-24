namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    internal GraphPoint NodeCentre(GraphNode node) =>
        new(node.X + node.EffectiveWidth / 2f, node.Y + node.EffectiveHeight / 2f);

    /// <summary>
    /// The side a perimeter endpoint routes from: the outward normal's dominant axis. Ties go to
    /// the horizontal, which matches the left-to-right reading of the default handles.
    /// </summary>
    internal static HandleSide SideFromNormal(float nx, float ny) =>
        MathF.Abs(nx) >= MathF.Abs(ny)
            ? (nx >= 0f ? HandleSide.Right : HandleSide.Left)
            : (ny >= 0f ? HandleSide.Bottom : HandleSide.Top);

    /// <summary>
    /// Where an edge meets one of its nodes, and the side it leaves from. A fixed end resolves its
    /// handle as before; a perimeter end aims at the far side's point of interest — the opposite
    /// node's centre — and returns the outline point facing it. Null when the node or its handle
    /// does not resolve, which is what a caller that used to check the handle for null expects.
    /// </summary>
    internal (GraphPoint Point, HandleSide Side)? EndpointFor(GraphEdge edge, bool atEnd)
    {
        var node = Nodes[atEnd ? edge.TargetId : edge.SourceId];
        var other = Nodes[atEnd ? edge.SourceId : edge.TargetId];
        if (node is null || other is null)
            return null;

        if (node.EdgeAttachment == EdgeAttachment.Fixed)
        {
            var handle = atEnd ? ResolveTargetHandle(edge) : ResolveSourceHandle(edge);
            return handle is null ? null : (HandlePosition(node, handle), handle.Side);
        }

        var aim = AimPointFor(edge, atEnd, other);
        var centre = NodeCentre(node);
        var geometry = ShapeGeometryRegistry.For(node.Shape ?? GraphShape.Rectangle);
        var local = geometry.PerimeterToward(
            node.EffectiveWidth,
            node.EffectiveHeight,
            new GraphPoint(aim.X - node.X, aim.Y - node.Y)
        );
        var point = new GraphPoint(node.X + local.X, node.Y + local.Y);
        return (point, SideFromNormal(point.X - centre.X, point.Y - centre.Y));
    }

    /// <summary>The point a perimeter end faces. Until waypoints exist that is the other node's
    /// centre — or, when the other end is fixed, its handle, so a mixed edge stays straight.</summary>
    private GraphPoint AimPointFor(GraphEdge edge, bool atEnd, GraphNode other)
    {
        if (other.EdgeAttachment == EdgeAttachment.Fixed)
        {
            var handle = atEnd ? ResolveSourceHandle(edge) : ResolveTargetHandle(edge);
            if (handle is not null)
                return HandlePosition(other, handle);
        }

        return NodeCentre(other);
    }

    /// <summary>A synthetic handle standing for "anywhere on the perimeter" of a perimeter node, so
    /// the connection state machine — which pins a source handle — can start from one. The visible
    /// compass grips are separate; this is the ungripped fallback a reconnect pins to.</summary>
    internal GraphHandle PerimeterGripFor(GraphNode node, HandleKind kind) =>
        new()
        {
            Id = kind == HandleKind.Source ? "perimeter-out" : "perimeter-in",
            Kind = kind,
            Side = HandleSide.Right,
            Owner = node,
        };
}
