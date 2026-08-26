namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    private const int BezierFlattenSteps = 24;

    /// <summary>Fewer steps than a full bezier: a fillet spans a quarter turn of a small radius.</summary>
    private const int ArcFlattenSteps = 6;

    [ThemeExempt("edge-geometry constant, not themed UI chrome — the on-screen visual radius of a handle circle")]
    internal const float HandleVisualRadius = 4f;

    [ThemeExempt("edge-geometry constant, not themed UI chrome — deliberately larger than the visual radius")]
    internal const float HandleHitRadius = 6f;

    private readonly Dictionary<string, EdgePath> _edgePaths = [];

    private readonly Dictionary<string, IReadOnlyList<GraphPoint>> _edgePolylines = [];

    // Direct2D path geometry belongs to the process-wide factory, not to one paint pass. Like Icon's
    // cached glyph path, retaining it means panning and zooming can issue DrawGeometry directly rather
    // than allocating a COM path and replaying every routed segment on every frame.
    private readonly Dictionary<string, IPathBuilder> _edgeStrokePaths = [];

    internal int EdgeGeometryRebuildCountForTests { get; private set; }

    internal int EdgePaintCountForTests { get; private set; }

    internal int EdgeStrokeGeometryBuildCountForTests { get; private set; }

    internal void InvalidateEdgeGeometryForTests() => InvalidateEdgeGeometry();

    // Channel assignments for SpreadStepEdges, built lazily from live geometry and dropped whole
    // whenever anything that feeds them changes. Groups are kept so a node drag can evict only
    // the edges that turn in the same gap as its own, rather than every path in the graph.
    private Dictionary<string, float>? _stepChannels;

    private Dictionary<string, string[]>? _stepChannelGroups;

    [ThemeExempt("routing geometry: the least gap, in graph units, a channel needs on each side")]
    private const float ChannelMargin = 1f;

    private float? StepChannelFor(GraphEdge edge)
    {
        if (!SpreadStepEdges)
            return null;
        if (RouteAroundObstacles && RouterEligible(edge))
        {
            // The router places this edge's channel — unless it was walled in, in which case the
            // plain path shares the gap with the other unrouted edges as before.
            if (_corridorRoutes is null)
                BuildCorridorRoutes();
            if (_corridorRoutes!.ContainsKey(edge.Id))
                return null;
        }

        if (_stepChannels is null)
            BuildStepChannels();
        return _stepChannels!.TryGetValue(edge.Id, out float at) ? at : null;
    }

    /// <summary>
    /// Group every channel-eligible edge by the side it arrives at (the axis, the direction and the
    /// target coordinate along that axis), then hand each group's members evenly spaced positions
    /// across the gap between the nearest source and the target, in source order. A group whose
    /// gap has no room gets no channels and routes on the midpoint as before.
    /// </summary>
    private void BuildStepChannels()
    {
        var channels = new Dictionary<string, float>();
        var groups = new Dictionary<(bool Horizontal, int Direction, int Target), List<(GraphEdge Edge, float SourceAlong, float SourceAcross, float TargetAlong, float TargetAcross)>>();

        foreach (var edge in Edges)
        {
            if (edge.Routing is not (GraphEdgeRouting.Step or GraphEdgeRouting.SmoothStep) || edge.CustomRouter is not null || edge.Waypoints.Count > 0)
                continue;

            // An edge the router placed does not share the gap with the channels here. The routes
            // are built by StepChannelFor before it asks for channels; an eviction that only needs
            // the groups sees them as null and keeps every edge, which evicts more, never less.
            if (RouteAroundObstacles && _corridorRoutes is { } routed && routed.ContainsKey(edge.Id))
                continue;
            if (EndpointFor(edge, atEnd: false) is not { } source || EndpointFor(edge, atEnd: true) is not { } target)
                continue;

            bool horizontal = source.Side is HandleSide.Left or HandleSide.Right;
            var (sAlong, sAcross) = horizontal ? (source.Point.X, source.Point.Y) : (source.Point.Y, source.Point.X);
            var (tAlong, tAcross) = horizontal ? (target.Point.X, target.Point.Y) : (target.Point.Y, target.Point.X);
            int direction = (source.Side, target.Side) switch
            {
                (HandleSide.Right, HandleSide.Left) when sAlong < tAlong => 1,
                (HandleSide.Left, HandleSide.Right) when sAlong > tAlong => -1,
                (HandleSide.Bottom, HandleSide.Top) when sAlong < tAlong => 1,
                (HandleSide.Top, HandleSide.Bottom) when sAlong > tAlong => -1,
                _ => 0,
            };
            if (direction == 0)
                continue;

            var key = (horizontal, direction, (int)MathF.Round(tAlong));
            if (!groups.TryGetValue(key, out var members))
                groups[key] = members = [];
            members.Add((edge, sAlong, sAcross, tAlong, tAcross));
        }

        var groupOf = new Dictionary<string, string[]>();
        foreach (var ((_, direction, _), members) in groups)
        {
            // The gap runs from the source nearest the target to the target itself; every member
            // reaches it, and no card sits inside it.
            float nearest = direction > 0 ? members.Max(m => m.SourceAlong) : members.Min(m => m.SourceAlong);
            float targetAlong = direction > 0 ? members.Min(m => m.TargetAlong) : members.Max(m => m.TargetAlong);
            float width = MathF.Abs(targetAlong - nearest);
            var ids = members.Select(m => m.Edge.Id).ToArray();
            foreach (var id in ids)
                groupOf[id] = ids;
            if (width <= 2f * ChannelMargin)
                continue;

            var ordered = members
                .OrderBy(m => m.SourceAcross)
                .ThenBy(m => m.TargetAcross)
                .ThenBy(m => m.Edge.Id, StringComparer.Ordinal)
                .ToList();
            float lo = MathF.Min(nearest, targetAlong);
            float hi = MathF.Max(nearest, targetAlong);
            for (int i = 0; i < ordered.Count; i++)
                channels[ordered[i].Edge.Id] = LaneSpacing.Spread(lo, hi, direction > 0 ? i : ordered.Count - 1 - i, ordered.Count);
        }

        _stepChannels = channels;
        _stepChannelGroups = groupOf;
    }

    /// <summary>Drop the cached paths of every edge that shares a channel group with <paramref name="edgeId"/>,
    /// then the assignments themselves, so the group is re-spaced on the next route.</summary>
    private void InvalidateStepChannelGroupOf(string edgeId)
    {
        if (!SpreadStepEdges)
            return;
        if (_stepChannelGroups is null)
            BuildStepChannels();
        if (_stepChannelGroups!.TryGetValue(edgeId, out var members))
        {
            foreach (var id in members)
            {
                _edgePaths.Remove(id);
                _edgePolylines.Remove(id);
                RemoveStrokeGeometry(id);
            }
        }

        _stepChannels = null;
        _stepChannelGroups = null;
    }

    [ThemeExempt("screen-space safety gutter for conservative edge viewport culling")]
    private const float EdgeCullMarginPixels = 96f;

    /// <summary>The graph-space centre of a handle on a node.</summary>
    internal GraphPoint HandlePosition(GraphNode node, GraphHandle handle)
    {
        if (IsSyntheticPerimeterHandle(handle))
            return NodeCentre(node);
        if (IsPerimeterGrip(node, handle))
            return GripPosition(node, handle);

        float w = node.EffectiveWidth;
        float h = node.EffectiveHeight;
        return handle.Side switch
        {
            HandleSide.Left => new GraphPoint(node.X + handle.Offset.X, node.Y + h * handle.Alignment + handle.Offset.Y),
            HandleSide.Right => new GraphPoint(node.X + w + handle.Offset.X, node.Y + h * handle.Alignment + handle.Offset.Y),
            HandleSide.Top => new GraphPoint(node.X + w * handle.Alignment + handle.Offset.X, node.Y + handle.Offset.Y),
            _ => new GraphPoint(node.X + w * handle.Alignment + handle.Offset.X, node.Y + h + handle.Offset.Y),
        };
    }

    internal GraphHandle? ResolveSourceHandle(GraphEdge edge)
    {
        var node = Nodes[edge.SourceId];
        if (node is null)
            return null;
        return edge.SourceHandleId is { } id
            ? node.Handles.FirstOrDefault(h => h.Id == id)
            : node.Handles.FirstOrDefault(h => h.Kind == HandleKind.Source);
    }

    internal GraphHandle? ResolveTargetHandle(GraphEdge edge)
    {
        var node = Nodes[edge.TargetId];
        if (node is null)
            return null;
        return edge.TargetHandleId is { } id
            ? node.Handles.FirstOrDefault(h => h.Id == id)
            : node.Handles.FirstOrDefault(h => h.Kind == HandleKind.Target);
    }

    /// <summary>The edge's path in graph space. Cached; pan and zoom never invalidate it.</summary>
    internal EdgePath? PathFor(GraphEdge edge)
    {
        if (_edgePaths.TryGetValue(edge.Id, out var cached))
            return cached;

        var source = Nodes[edge.SourceId];
        var target = Nodes[edge.TargetId];
        if (source is null || target is null)
            return null;

        var sourceEnd = EndpointFor(edge, atEnd: false);
        var targetEnd = EndpointFor(edge, atEnd: true);
        if (sourceEnd is null || targetEnd is null)
            return null;

        if (CorridorRouteFor(edge) is { } routed)
        {
            var routedPath = SmoothStepEdgeRouter.Emit(new List<GraphPoint>(routed), edge.Routing == GraphEdgeRouting.Step ? 0f : edge.CornerRadius);
            _edgePaths[edge.Id] = routedPath;
            _edgePolylines[edge.Id] = Flatten(routedPath);
            EdgeGeometryRebuildCountForTests++;
            return routedPath;
        }

        var context = new EdgeRouteContext(
            sourceEnd.Value.Point,
            sourceEnd.Value.Side,
            targetEnd.Value.Point,
            targetEnd.Value.Side,
            BorderRadius: edge.CornerRadius,
            Waypoints: edge.Waypoints.Count > 0 ? edge.Waypoints : null,
            StepAt: StepChannelFor(edge)
        );

        var router = edge.CustomRouter ?? RouterFor(edge.Routing);
        var path = router.Route(context);
        _edgePaths[edge.Id] = path;
        _edgePolylines[edge.Id] = Flatten(path);
        EdgeGeometryRebuildCountForTests++;
        return path;
    }

    /// <summary>
    /// The flattened graph-space path currently painted for <paramref name="edge"/>. This deliberately
    /// reads the same cached route that painting builds, so validation and hit-testing cannot silently
    /// reconstruct a different custom, waypoint, channel, or corridor route.
    /// </summary>
    internal IReadOnlyList<GraphPoint> RenderedPathFor(GraphEdge edge)
    {
        PathFor(edge);
        return _edgePolylines.GetValueOrDefault(edge.Id, []);
    }

    internal IReadOnlyList<GraphPoint> PolylineFor(GraphEdge edge) => RenderedPathFor(edge);

    private static IEdgeRouter RouterFor(GraphEdgeRouting routing) =>
        routing switch
        {
            GraphEdgeRouting.Straight => StraightEdgeRouter.Instance,
            GraphEdgeRouting.SimpleBezier => SimpleBezierEdgeRouter.Instance,
            GraphEdgeRouting.Step => StepEdgeRouter.Instance,
            GraphEdgeRouting.SmoothStep => SmoothStepEdgeRouter.Instance,
            _ => BezierEdgeRouter.Instance,
        };

    /// <summary>
    /// Approximate the path as a polyline for distance-based hit-testing only — painting replays the
    /// real curves through <see cref="Replay"/>. Curved segments are subdivided rather than chorded so
    /// the grab area follows what is actually on screen; a chord across a fillet would leave the pick
    /// region cutting a corner the stroke does not.
    /// </summary>
    private static IReadOnlyList<GraphPoint> Flatten(EdgePath path)
    {
        List<GraphPoint> points = [];
        var previous = new GraphPoint(0f, 0f);
        var current = new GraphPoint(0f, 0f);

        foreach (var segment in path.Segments)
        {
            switch (segment.Kind)
            {
                case EdgeSegmentKind.MoveTo:
                case EdgeSegmentKind.LineTo:
                    points.Add(segment.To);
                    break;
                case EdgeSegmentKind.CubicTo:
                    AppendCubic(points, current, segment.Control1, segment.Control2, segment.To, BezierFlattenSteps);
                    break;
                case EdgeSegmentKind.ArcTo:
                    if (ArcCorner(previous, current, segment.To, segment.Clockwise) is { } corner)
                    {
                        var (c1, c2) = ArcControls(current, segment.To, corner);
                        AppendCubic(points, current, c1, c2, segment.To, ArcFlattenSteps);
                    }
                    else
                    {
                        points.Add(segment.To);
                    }

                    break;
            }

            previous = current;
            current = segment.To;
        }

        return points;
    }

    private static void AppendCubic(
        List<GraphPoint> points,
        GraphPoint p0,
        GraphPoint c1,
        GraphPoint c2,
        GraphPoint p3,
        int steps
    )
    {
        for (int i = 1; i <= steps; i++)
            points.Add(CubicAt(p0, c1, c2, p3, i / (float)steps));
    }

    private static GraphPoint CubicAt(GraphPoint p0, GraphPoint p1, GraphPoint p2, GraphPoint p3, float t)
    {
        float u = 1f - t;
        float a = u * u * u,
            b = 3f * u * u * t,
            c = 3f * u * t * t,
            d = t * t * t;
        return new GraphPoint(a * p0.X + b * p1.X + c * p2.X + d * p3.X, a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
    }

    /// <summary>
    /// Where the two runs a fillet joins would have met. <see cref="EdgeSegment"/> stores an arc as an
    /// endpoint plus a radius, so the tangent intersection has to be recovered from the direction the
    /// path arrives in: an arc always follows the line segment feeding it, and the routers only ever
    /// fillet a turn between axis-aligned runs.
    /// <para/>
    /// The incoming direction vanishes when a run is exactly consumed by the two radii clamped to
    /// it: the second fillet's lead-in then lands precisely on the first one's arc end, leaving a
    /// zero-length segment and no direction to read. That is the very regime the radius clamp
    /// exists for, so rather than chording it — which painted a visible diagonal where an arc
    /// belonged — the corner is recovered from the arc's own stored sweep. Both candidates are
    /// tangent-consistent; only one turns the way the router recorded.
    /// <para/>
    /// Still null when the incoming run is not axis-aligned and no sweep resolves it: a custom
    /// router's arc this reconstruction cannot describe, which the callers chord instead.
    /// </summary>
    private static GraphPoint? ArcCorner(GraphPoint previous, GraphPoint from, GraphPoint to, bool clockwise)
    {
        const float epsilon = 0.001f;
        if (MathF.Abs(from.Y - previous.Y) < epsilon && MathF.Abs(from.X - previous.X) > epsilon)
            return new GraphPoint(to.X, from.Y);
        if (MathF.Abs(from.X - previous.X) < epsilon && MathF.Abs(from.Y - previous.Y) > epsilon)
            return new GraphPoint(from.X, to.Y);

        if (MathF.Abs(to.X - from.X) < epsilon || MathF.Abs(to.Y - from.Y) < epsilon)
            return null;

        var horizontalFirst = new GraphPoint(to.X, from.Y);
        return TurnsClockwise(from, horizontalFirst, to) == clockwise ? horizontalFirst : new GraphPoint(from.X, to.Y);
    }

    /// <summary>
    /// Sign of the 2D cross product at a corner. Device space is y-down, which mirrors the plane, so
    /// a positive cross product is the CLOCKWISE turn here — the same convention
    /// <see cref="SmoothStepEdgeRouter"/> records the flag under.
    /// </summary>
    private static bool TurnsClockwise(GraphPoint from, GraphPoint corner, GraphPoint to) =>
        (corner.X - from.X) * (to.Y - corner.Y) - (corner.Y - from.Y) * (to.X - corner.X) > 0f;

    /// <summary>
    /// The cubic control points that reproduce a quarter-circle fillet, using the standard circular-arc
    /// constant. Emitting the fillet as a Bézier rather than through <see cref="IPathBuilder.ArcTo"/>
    /// keeps one representation for every curved segment, and costs about 0.02% of the radius in
    /// deviation — orders of magnitude below the chord it replaces.
    /// </summary>
    private static (GraphPoint C1, GraphPoint C2) ArcControls(GraphPoint from, GraphPoint to, GraphPoint corner)
    {
        const float kappa = 0.5522847498f;
        return (
            new GraphPoint(from.X + (corner.X - from.X) * kappa, from.Y + (corner.Y - from.Y) * kappa),
            new GraphPoint(to.X + (corner.X - to.X) * kappa, to.Y + (corner.Y - to.Y) * kappa)
        );
    }

    /// <summary>
    /// Replay a routed path into a geometry builder, mapping graph space onto the target space with
    /// <c>p * scale + (offsetX, offsetY)</c>. The edge layer paints under the viewport transform and
    /// passes the identity; the connection overlay paints untransformed and passes the viewport.
    /// </summary>
    private static void Replay(EdgePath path, IPathBuilder builder, float scale, float offsetX, float offsetY)
    {
        var previous = new GraphPoint(0f, 0f);
        var current = new GraphPoint(0f, 0f);

        float MapX(float x) => x * scale + offsetX;
        float MapY(float y) => y * scale + offsetY;

        foreach (var segment in path.Segments)
        {
            switch (segment.Kind)
            {
                case EdgeSegmentKind.MoveTo:
                    builder.MoveTo(MapX(segment.To.X), MapY(segment.To.Y));
                    break;
                case EdgeSegmentKind.LineTo:
                    builder.LineTo(MapX(segment.To.X), MapY(segment.To.Y));
                    break;
                case EdgeSegmentKind.CubicTo:
                    builder.BezierTo(
                        MapX(segment.Control1.X),
                        MapY(segment.Control1.Y),
                        MapX(segment.Control2.X),
                        MapY(segment.Control2.Y),
                        MapX(segment.To.X),
                        MapY(segment.To.Y)
                    );
                    break;
                case EdgeSegmentKind.ArcTo:
                    if (ArcCorner(previous, current, segment.To, segment.Clockwise) is { } corner)
                    {
                        var (c1, c2) = ArcControls(current, segment.To, corner);
                        builder.BezierTo(MapX(c1.X), MapY(c1.Y), MapX(c2.X), MapY(c2.Y), MapX(segment.To.X), MapY(segment.To.Y));
                    }
                    else
                    {
                        builder.LineTo(MapX(segment.To.X), MapY(segment.To.Y));
                    }

                    break;
            }

            previous = current;
            current = segment.To;
        }
    }

    /// <summary>
    /// Returns a retained stroke geometry for a routed edge. The geometry remains in graph space,
    /// so the existing viewport transform continues to move and scale it without a rebuild.
    /// </summary>
    private IPathBuilder StrokeGeometryFor(IDrawingContext ctx, GraphEdge edge, EdgePath path)
    {
        if (_edgeStrokePaths.TryGetValue(edge.Id, out var cached))
            return cached;

        var geometry = ctx.CreatePath();
        Replay(path, geometry, 1f, 0f, 0f);
        _edgeStrokePaths.Add(edge.Id, geometry);
        EdgeStrokeGeometryBuildCountForTests++;
        return geometry;
    }

    /// <summary>
    /// Tests a path's conservative control hull against the visible graph-space viewport. Cubic
    /// Béziers never escape the hull of their endpoints and control points, making this safe for
    /// the common routers. An arc that cannot be represented by that hull simply opts out of
    /// culling: preserving a rare custom-router pixel is more important than skipping it.
    /// </summary>
    private bool PathIntersectsViewport(EdgePath path)
    {
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;

        void Include(GraphPoint point)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }

        foreach (var segment in path.Segments)
        {
            if (segment.Kind == EdgeSegmentKind.ArcTo)
                return true;

            Include(segment.To);
            if (segment.Kind == EdgeSegmentKind.CubicTo)
            {
                Include(segment.Control1);
                Include(segment.Control2);
            }
        }

        if (minX > maxX || minY > maxY)
            return false;

        float graphMargin = EdgeCullMarginPixels / Viewport.Zoom;
        var topLeft = ScreenToGraph(-EdgeCullMarginPixels, -EdgeCullMarginPixels);
        var bottomRight = ScreenToGraph(Width + EdgeCullMarginPixels, Height + EdgeCullMarginPixels);
        return maxX + graphMargin >= topLeft.X
            && minX - graphMargin <= bottomRight.X
            && maxY + graphMargin >= topLeft.Y
            && minY - graphMargin <= bottomRight.Y;
    }

    private void RemoveStrokeGeometry(string edgeId)
    {
        if (_edgeStrokePaths.Remove(edgeId, out var geometry))
            geometry.Dispose();
    }

    private void InvalidateEdgeGeometry()
    {
        foreach (var geometry in _edgeStrokePaths.Values)
            geometry.Dispose();
        _edgeStrokePaths.Clear();
        _edgePaths.Clear();
        _edgePolylines.Clear();
        _stepChannels = null;
        _stepChannelGroups = null;
        _corridorRoutes = null;
        LastRoutingMetrics = null;
        LastGeometryMetrics = null;
    }

    /// <summary>
    /// Node id to the ids of every edge touching it. Maintained through edge add, remove, replace
    /// and endpoint reconnection.
    /// <para/>
    /// Without it <see cref="InvalidateEdgeGeometryFor"/> scanned every edge in the graph, and it is
    /// called once per node moved — so an attachment cascade over 199 children on a 1,176-edge script
    /// cost about 234,000 comparisons per position write, which a drag performs on every mouse move.
    /// The child index removed the same shape of cost from the traversal; this removes it from the
    /// invalidation the traversal drives.
    /// </summary>
    private readonly Dictionary<string, List<string>> _edgeIdsByNode = [];

    private void IndexEdgeEndpoints(GraphEdge edge)
    {
        AddEdgeToNodeIndex(edge.SourceId, edge.Id);

        // A self-link names the same node twice; indexing it twice would evict its geometry twice
        // and, worse, leave one entry behind when the edge is removed.
        if (!string.Equals(edge.TargetId, edge.SourceId, StringComparison.Ordinal))
            AddEdgeToNodeIndex(edge.TargetId, edge.Id);
    }

    private void UnindexEdgeEndpoints(GraphEdge edge)
    {
        RemoveEdgeFromNodeIndex(edge.SourceId, edge.Id);
        RemoveEdgeFromNodeIndex(edge.TargetId, edge.Id);
    }

    /// <summary>
    /// Re-file an edge after one endpoint was repointed. The old id is passed in because the edge
    /// already holds the new one by the time this runs — the same reason the attachment event carries
    /// its previous parent.
    /// </summary>
    internal void ReindexEdgeEndpoint(GraphEdge edge, string previousEndpointId)
    {
        RemoveEdgeFromNodeIndex(previousEndpointId, edge.Id);
        IndexEdgeEndpoints(edge);
    }

    private void AddEdgeToNodeIndex(string nodeId, string edgeId)
    {
        if (!_edgeIdsByNode.TryGetValue(nodeId, out var edges))
            _edgeIdsByNode[nodeId] = edges = [];
        if (!edges.Contains(edgeId))
            edges.Add(edgeId);
    }

    private void RemoveEdgeFromNodeIndex(string nodeId, string edgeId)
    {
        if (!_edgeIdsByNode.TryGetValue(nodeId, out var edges))
            return;

        edges.Remove(edgeId);
        if (edges.Count == 0)
            _edgeIdsByNode.Remove(nodeId);
    }

    private void InvalidateEdgeGeometryFor(GraphNode node)
    {
        if (!_edgeIdsByNode.TryGetValue(node.Id, out var edgeIds))
            return;

        foreach (string id in edgeIds)
        {
            _edgePaths.Remove(id);
            _edgePolylines.Remove(id);
            RemoveStrokeGeometry(id);
            InvalidateStepChannelGroupOf(id);
        }
    }

    /// <summary>
    /// Paint the edge layer beneath the node hosts, under the viewport transform so cached
    /// graph-space geometry needs no rebuild when panning or zooming.
    /// </summary>
    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // Save and restore rather than applying an inverse transform: the inverse of a
        // fractional scale does not round-trip exactly.
        uint state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);

        // Compose about THIS canvas's origin, not the window's. Ops post-multiply (world space),
        // so the ancestor translation already in the matrix is applied to a point before our
        // scale and would be multiplied by the zoom — putting the edge layer at
        // `origin * Zoom` while the node hosts, positioned as ordinary children, sit at `origin`.
        // The two would drift apart by `origin * (Zoom - 1)`: invisible only at zoom 1 or at a
        // canvas mounted at (0, 0). Translating to the origin first and re-adding it after the
        // scale is the same pivot dance VisualTreeRenderer does for a child render transform and
        // ApplyPopupMotion does for its pivot. Within that bracket, Scale precedes Translate so
        // the pan term escapes the zoom, matching GraphViewport's `screen = graph * Zoom + (X, Y)`.
        var (originX, originY) = ctx.TransformPoint(0f, 0f);
        ctx.Translate(-originX, -originY);
        ctx.Scale(Viewport.Zoom, Viewport.Zoom);
        ctx.Translate(originX + Viewport.X, originY + Viewport.Y);

        PaintBackground(ctx);

        // Behind the edges because an annotation is backdrop, in front of the background because
        // the pattern must show around it rather than through it.
        PaintAnnotations(ctx);

        foreach (var edge in Edges)
            if (!edge.Selected && !IsDetachedForReconnect(edge))
                PaintEdge(ctx, edge);

        foreach (var edge in Edges)
            if (edge.Selected && !IsDetachedForReconnect(edge))
                PaintEdge(ctx, edge);

        ctx.RestoreState(state);
    }

    /// <summary>
    /// The edge whose end is currently being dragged elsewhere. Spec 2 §8.1 calls the gesture a
    /// detach, and the model deliberately stays untouched until the drop — so the detachment only
    /// exists if painting shows it. Left drawn, the original stayed attached to its old endpoint
    /// while the pending line followed the cursor, making a reconnect look exactly like drawing a
    /// new edge right up until release.
    /// </summary>
    private bool IsDetachedForReconnect(GraphEdge edge) =>
        _mode == InteractionMode.Reconnecting && ReferenceEquals(_reconnectingEdge, edge);

    /// <summary>
    /// Whether both endpoints exist and are visible. Handle hit-testing, snapping, FitView and
    /// the marquee all skip hidden nodes; painting or hit-testing an edge into a hidden node
    /// would let the two subsystems disagree about what is on the canvas.
    /// </summary>
    internal bool EdgeEndpointsVisible(GraphEdge edge) =>
        Nodes[edge.SourceId] is { Visible: true } && Nodes[edge.TargetId] is { Visible: true };

    private void PaintEdge(IDrawingContext ctx, GraphEdge edge)
    {
        if (!EdgeEndpointsVisible(edge))
            return;

        if (PathFor(edge) is not { } path || path.Segments.Count < 2 || !PathIntersectsViewport(path))
            return;

        bool hovered = ReferenceEquals(_hoveredEdge, edge);
        var color =
            edge.Stroke
            ?? (
                edge.Selected ? Tokens.Primary.Base
                : hovered ? Tokens.BorderHover
                : Tokens.Border
            );
        float width = edge.Selected ? edge.StrokeWidth * 1.25f : edge.StrokeWidth;

        // The context already carries the viewport transform here, so the retained path is built
        // in graph space. Panning/zooming therefore only changes the transform; it does not create
        // and replay a fresh Direct2D geometry per edge per frame.
        var geometry = StrokeGeometryFor(ctx, edge, path);
        var dash = GraphDashStyles.Resolve(edge.Dash, edge.CustomDash);
        if (dash.Equals(DashStyle.Solid))
            ctx.StrokePath(geometry, color, width);
        else
            ctx.StrokePath(geometry, color, width, dash);

        // Same resolved width the line was stroked with: a selected edge thickens by 1.25x, and
        // arrowheads left at the plain width read as thinner tips on a heavier line.
        PaintMarker(ctx, edge, atEnd: false, color, width);
        PaintMarker(ctx, edge, atEnd: true, color, width);
        PaintEdgeLabel(ctx, edge);

        EdgePaintCountForTests++;
    }

    /// <summary>
    /// The marquee overlay, painted after <see cref="OnPaintContent"/> restores its viewport transform
    /// — the marquee is tracked in screen space and must not be scaled/panned like the graph content.
    /// </summary>
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // Reconnecting pins the opposite end as the connection source (see NodeGraph.Reconnect.cs),
        // so the same pending line that a fresh connection paints applies unchanged to a reconnect.
        bool connecting =
            _mode is InteractionMode.Connecting or InteractionMode.Reconnecting
            && _connectionSourceNode is not null
            && _connectionSourceHandle is not null;
        bool hasGrips = _selectedEdges.Count > 0;
        bool hasGuides = _activeGuides.Count > 0;
        bool drawing = _mode == InteractionMode.DrawingAnnotation;
        if (!connecting && !_marqueeActive && !hasGrips && !hasGuides && !drawing)
            return;

        // The renderer releases the ClipChildren bracket before this pass, so without an
        // explicit clip a connection line or marquee dragged past the canvas edge would paint
        // over sibling controls.
        uint state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);

        if (connecting && _connectionSourceNode is { } sourceNode && _connectionSourceHandle is { } sourceHandle)
        {
            var start = HandlePosition(sourceNode, sourceHandle);
            var context = new EdgeRouteContext(start, sourceHandle.Side, _connectionFreeEnd, Opposite(sourceHandle.Side));
            var path = RouterFor(ConnectionLineRouting).Route(context);
            var color =
                _connectionSnap is null ? Tokens.Border
                : _connectionSnapIsValid ? Tokens.Primary.Base
                : Tokens.Destructive.Base;

            // This pass paints untransformed, so the replay carries the viewport itself. GraphToScreen
            // is a uniform scale plus a translation, so mapping the control points maps the curve.
            using var geometry = ctx.CreatePath();
            Replay(path, geometry, Viewport.Zoom, Viewport.X, Viewport.Y);
            ctx.StrokePath(geometry, color, 2f);
        }

        if (_marqueeActive)
        {
            var (x, y, w, h) = MarqueeScreenRect();
            ctx.FillRectangle(x, y, w, h, Tokens.SelectionFill);
            ctx.DrawRectangle(x, y, w, h, Tokens.Primary.Base, 1f);
        }

        if (drawing)
            PaintPendingAnnotation(ctx);

        if (hasGuides)
            PaintGuides(ctx);

        if (hasGrips)
            PaintWaypointGrips(ctx);

        ctx.RestoreState(state);
    }

    private static HandleSide Opposite(HandleSide side) =>
        side switch
        {
            HandleSide.Left => HandleSide.Right,
            HandleSide.Right => HandleSide.Left,
            HandleSide.Top => HandleSide.Bottom,
            _ => HandleSide.Top,
        };

    /// <summary>The connectable handle within the press radius of a screen point, or null.</summary>
    internal (GraphNode Node, GraphHandle Handle)? HandleAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (!node.Visible || !node.Connectable)
                continue;

            foreach (var handle in node.EdgeAttachment == EdgeAttachment.Perimeter ? ActiveGrips(node) : node.Handles)
            {
                if (!handle.Connectable)
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                if (dx * dx + dy * dy <= HandleHitRadius * HandleHitRadius)
                    return (node, handle);
            }
        }

        return null;
    }

    /// <summary>The topmost edge within the pick tolerance of a screen point, or null.</summary>
    internal GraphEdge? EdgeAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        // OnPaintContent draws every selected edge over every unselected one regardless of list
        // position, so the selected pass must be tested first to match what is visibly on top.
        for (int i = Edges.Count - 1; i >= 0; i--)
            if (Edges[i].Selected && HitsEdge(Edges[i], p))
                return Edges[i];

        for (int i = Edges.Count - 1; i >= 0; i--)
            if (!Edges[i].Selected && HitsEdge(Edges[i], p))
                return Edges[i];

        return null;
    }

    private bool HitsEdge(GraphEdge edge, GraphPoint p)
    {
        if (!EdgeEndpointsVisible(edge))
            return false;

        var polyline = PolylineFor(edge);
        if (polyline.Count < 2)
            return false;

        // Keep the grab area a constant width on screen regardless of zoom.
        float tolerance = MathF.Max(edge.StrokeWidth, 12f / Viewport.Zoom) / 2f;

        for (int s = 1; s < polyline.Count; s++)
            if (DistanceToSegment(p, polyline[s - 1], polyline[s]) <= tolerance)
                return true;

        return false;
    }

    private static float DistanceToSegment(GraphPoint p, GraphPoint a, GraphPoint b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 0f)
            return MathF.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));

        float t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0f, 1f);
        float cx = a.X + t * dx;
        float cy = a.Y + t * dy;
        return MathF.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
    }

    protected override void OnDisposing()
    {
        InvalidateEdgeGeometry();
        base.OnDisposing();
    }
}
