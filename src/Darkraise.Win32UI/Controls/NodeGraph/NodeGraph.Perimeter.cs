namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    internal static GraphPoint NodeCentre(GraphNode node) =>
        new(node.X + node.EffectiveWidth / 2f, node.Y + node.EffectiveHeight / 2f);

    /// <summary>
    /// The side a perimeter endpoint routes from: the outward normal's dominant axis. Ties go to
    /// the horizontal, which matches the left-to-right reading of the default handles.
    /// </summary>
    internal static HandleSide SideFromNormal(float nx, float ny) =>
        MathF.Abs(nx) >= MathF.Abs(ny)
            ? (nx >= 0f ? HandleSide.Right : HandleSide.Left)
            : (ny >= 0f ? HandleSide.Bottom : HandleSide.Top);

    internal (GraphPoint Point, HandleSide Side)? EndpointForTests(GraphEdge edge, bool atEnd) => EndpointFor(edge, atEnd);

    /// <summary>
    /// Whether this node's edges meet its outline rather than one of its ports. True for a node that
    /// asks for it, and for every node on a centre-connect graph: a mode whose whole premise is
    /// "start the edge anywhere" contradicts itself if the edge then snaps to one of four fixed
    /// points.
    /// <para/>
    /// Reads the CONFIGURED connect mode, never <see cref="EffectiveConnectMode"/>. The effective one
    /// falls back to <see cref="GraphConnectMode.Ports"/> when the centre disc grows too small to hit
    /// at the current zoom, and anchoring that moved with the camera would make every edge on the
    /// canvas jump as the user zoomed through the threshold.
    /// </summary>
    internal bool AnchorsOnPerimeter(GraphNode node) =>
        node.EdgeAttachment == EdgeAttachment.Perimeter || Options.Interaction.ConnectMode == GraphConnectMode.Center;

    /// <summary>
    /// Whether one end of an edge meets its node's outline. The edge's own override for that end
    /// wins outright — over the node and over the centre-mode clause, so one edge can be pinned to a
    /// port on a canvas whose nodes otherwise anchor anywhere — and only an Inherit end asks the node.
    /// </summary>
    internal bool AnchorsOnPerimeter(GraphEdge edge, bool atEnd)
    {
        var node = Nodes[atEnd ? edge.TargetId : edge.SourceId];
        if (node is null)
            return false;

        return (atEnd ? edge.TargetAttachment : edge.SourceAttachment) switch
        {
            EdgeAttachmentOverride.Fixed => false,
            EdgeAttachmentOverride.Perimeter => true,
            _ => AnchorsOnPerimeter(node),
        };
    }

    /// <summary>
    /// Where an edge meets one of its nodes, and the side it leaves from. A fixed end resolves its
    /// handle as before; a perimeter end aims at the far side's point of interest — the opposite
    /// node's centre — and returns the outline point facing it. Null only when a node does not
    /// resolve, which every caller reads as "this edge has no drawable end" and skips.
    /// </summary>
    internal (GraphPoint Point, HandleSide Side)? EndpointFor(GraphEdge edge, bool atEnd)
    {
        var node = Nodes[atEnd ? edge.TargetId : edge.SourceId];
        var other = Nodes[atEnd ? edge.SourceId : edge.TargetId];
        if (node is null || other is null)
            return null;

        if (!AnchorsOnPerimeter(edge, atEnd))
        {
            var handle = atEnd ? ResolveTargetHandle(edge) : ResolveSourceHandle(edge);
            if (handle is not null)
                return (HandlePosition(node, handle), handle.Side);

            // A Fixed override naming a handle this node does not carry used to return null, and a
            // null end drops the edge from PathFor — unpainted AND unreachable, because ReconnectHit
            // needs a path to grab. Perimeter-attached nodes commonly declare no handles at all, so
            // fall through to the outline: a visibly wrong end can be dragged somewhere right.
        }

        var aim = AimPointFor(edge, atEnd, other);
        var centre = NodeCentre(node);
        var geometry = node.ResolvedGeometry;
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
        if (edge.Waypoints.Count > 0)
            return atEnd ? edge.Waypoints[^1] : edge.Waypoints[0];

        if (!AnchorsOnPerimeter(edge, !atEnd))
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
    internal static GraphHandle PerimeterGripFor(GraphNode node, HandleKind kind) =>
        new()
        {
            Id = kind == HandleKind.Source ? "perimeter-out" : "perimeter-in",
            Kind = kind,
            Side = HandleSide.Right,
            Owner = node,
        };

    private readonly Dictionary<string, GraphHandle[]> _perimeterGrips = [];

    /// <summary>
    /// The four compass grips a perimeter node offers for starting a connection. Synthetic and
    /// cached per node: they are not in <see cref="GraphNode.Handles"/>, so a document never
    /// carries them and a fixed-attachment node never sees them.
    /// </summary>
    internal IReadOnlyList<GraphHandle> PerimeterGrips(GraphNode node)
    {
        if (node.EdgeAttachment != EdgeAttachment.Perimeter)
            return [];

        if (!_perimeterGrips.TryGetValue(node.Id, out var grips))
        {
            grips =
            [
                new GraphHandle
                {
                    Id = "n",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Top,
                    Owner = node,
                },
                new GraphHandle
                {
                    Id = "e",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Right,
                    Owner = node,
                },
                new GraphHandle
                {
                    Id = "s",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Bottom,
                    Owner = node,
                },
                new GraphHandle
                {
                    Id = "w",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Left,
                    Owner = node,
                },
            ];
            _perimeterGrips[node.Id] = grips;
        }

        return grips;
    }

    /// <summary>Where a grip sits: the outline point in its compass direction.</summary>
    [Darkraise.Win32UI.Theming.ThemeExempt("a far-away aim point along each compass axis - geometry, not themed chrome")]
    internal static GraphPoint GripPosition(GraphNode node, GraphHandle grip) => PerimeterPoint(node, grip.Side);

    [Darkraise.Win32UI.Theming.ThemeExempt("a far-away aim point along each compass axis - geometry, not themed chrome")]
    internal static GraphPoint PerimeterPoint(GraphNode node, HandleSide side)
    {
        float w = node.EffectiveWidth;
        float h = node.EffectiveHeight;
        var toward = side switch
        {
            HandleSide.Top => new GraphPoint(w / 2f, -1000f),
            HandleSide.Bottom => new GraphPoint(w / 2f, h + 1000f),
            HandleSide.Left => new GraphPoint(-1000f, h / 2f),
            _ => new GraphPoint(w + 1000f, h / 2f),
        };
        var local = node.ResolvedGeometry.PerimeterToward(w, h, toward);
        return new GraphPoint(node.X + local.X, node.Y + local.Y);
    }

    /// <summary>
    /// The grips a node currently offers. The north and south grips sit exactly where the Top and
    /// Bottom resize grips do, and a press tests connection handles before resize grips — so while
    /// the node is selected and resizable they step aside, the way the resize set already omits
    /// Left/Right for the default connection handles.
    /// </summary>
    internal IReadOnlyList<GraphHandle> ActiveGrips(GraphNode node)
    {
        var grips = PerimeterGrips(node);
        if (grips.Count == 0 || !(node.Resizable && node.Selected))
            return grips;

        return grips.Where(g => g.Side is HandleSide.Left or HandleSide.Right).ToArray();
    }

    private bool IsPerimeterGrip(GraphNode node, GraphHandle handle) =>
        _perimeterGrips.TryGetValue(node.Id, out var grips) && Array.IndexOf(grips, handle) >= 0;

    private static bool IsSyntheticPerimeterHandle(GraphHandle handle) => handle.Id is "perimeter-out" or "perimeter-in";

    /// <summary>Whether a graph point is inside a perimeter node's box - the whole node is a drop target.</summary>
    private static bool InsideNode(GraphNode node, GraphPoint p) =>
        p.X >= node.X && p.X <= node.X + node.EffectiveWidth && p.Y >= node.Y && p.Y <= node.Y + node.EffectiveHeight;
}
