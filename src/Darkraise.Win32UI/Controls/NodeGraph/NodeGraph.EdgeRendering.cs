namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    private const int BezierFlattenSteps = 24;

    [ThemeExempt("edge-geometry constant, not themed UI chrome — the on-screen visual radius of a handle circle")]
    internal const float HandleVisualRadius = 4f;

    [ThemeExempt("edge-geometry constant, not themed UI chrome — deliberately larger than the visual radius")]
    internal const float HandleHitRadius = 6f;

    private readonly Dictionary<string, EdgePath> _edgePaths = [];

    private readonly Dictionary<string, IReadOnlyList<GraphPoint>> _edgePolylines = [];

    internal int EdgeGeometryRebuildCountForTests { get; private set; }

    internal int EdgePaintCountForTests { get; private set; }

    internal void InvalidateEdgeGeometryForTests() => InvalidateEdgeGeometry();

    /// <summary>The graph-space centre of a handle on a node.</summary>
    internal GraphPoint HandlePosition(GraphNode node, GraphHandle handle)
    {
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

        var sourceHandle = ResolveSourceHandle(edge);
        var targetHandle = ResolveTargetHandle(edge);
        if (sourceHandle is null || targetHandle is null)
            return null;

        var context = new EdgeRouteContext(
            HandlePosition(source, sourceHandle),
            sourceHandle.Side,
            HandlePosition(target, targetHandle),
            targetHandle.Side
        );

        var router = edge.CustomRouter ?? RouterFor(edge.Routing);
        var path = router.Route(context);
        _edgePaths[edge.Id] = path;
        _edgePolylines[edge.Id] = Flatten(path);
        EdgeGeometryRebuildCountForTests++;
        return path;
    }

    internal IReadOnlyList<GraphPoint> PolylineFor(GraphEdge edge)
    {
        PathFor(edge);
        return _edgePolylines.GetValueOrDefault(edge.Id, []);
    }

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
    /// Approximate the path as a polyline for distance-based hit-testing. An <see cref="EdgeSegmentKind.ArcTo"/>
    /// contributes only its endpoint, chording across the fillet rather than subdividing the sweep. At the
    /// routers' default 5-unit corner radius the chord's sagitta is well under two graph units — invisible
    /// at the stroke widths this framework paints edges at, and inconsequential for hit-testing tolerance.
    /// A router configured with a much larger radius would show a visibly cut corner; the fix then is the
    /// same one this method already applies to CubicTo, not a change here.
    /// </summary>
    private static IReadOnlyList<GraphPoint> Flatten(EdgePath path)
    {
        List<GraphPoint> points = [];
        var current = new GraphPoint(0f, 0f);

        foreach (var segment in path.Segments)
        {
            switch (segment.Kind)
            {
                case EdgeSegmentKind.MoveTo:
                    points.Add(segment.To);
                    break;
                case EdgeSegmentKind.LineTo:
                case EdgeSegmentKind.ArcTo:
                    points.Add(segment.To);
                    break;
                case EdgeSegmentKind.CubicTo:
                    for (int i = 1; i <= BezierFlattenSteps; i++)
                        points.Add(
                            CubicAt(current, segment.Control1, segment.Control2, segment.To, i / (float)BezierFlattenSteps)
                        );
                    break;
            }

            current = segment.To;
        }

        return points;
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

    private void InvalidateEdgeGeometry()
    {
        _edgePaths.Clear();
        _edgePolylines.Clear();
    }

    private void InvalidateEdgeGeometryFor(GraphNode node)
    {
        foreach (var edge in Edges)
            if (edge.SourceId == node.Id || edge.TargetId == node.Id)
            {
                _edgePaths.Remove(edge.Id);
                _edgePolylines.Remove(edge.Id);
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

        // Scale before Translate: this context's ops post-multiply (world space), so a
        // translate applied first would itself be scaled by the zoom that follows (the same
        // reason ApplyPopupMotion in CodeDisplay.Rendering.cs re-adds its pivot AFTER scaling).
        // GraphViewport's contract is `screen = graph * Zoom + (X, Y)` with the pan term
        // escaping the zoom, which this order reproduces exactly.
        ctx.Scale(Viewport.Zoom, Viewport.Zoom);
        ctx.Translate(Viewport.X, Viewport.Y);

        foreach (var edge in Edges)
            if (!edge.Selected)
                PaintEdge(ctx, edge);

        foreach (var edge in Edges)
            if (edge.Selected)
                PaintEdge(ctx, edge);

        ctx.RestoreState(state);
    }

    /// <summary>
    /// Whether both endpoints exist and are visible. Handle hit-testing, snapping, FitView and
    /// the marquee all skip hidden nodes; painting or hit-testing an edge into a hidden node
    /// would let the two subsystems disagree about what is on the canvas.
    /// </summary>
    private bool EdgeEndpointsVisible(GraphEdge edge) =>
        Nodes[edge.SourceId] is { Visible: true } && Nodes[edge.TargetId] is { Visible: true };

    private void PaintEdge(IDrawingContext ctx, GraphEdge edge)
    {
        if (!EdgeEndpointsVisible(edge))
            return;

        var polyline = PolylineFor(edge);
        if (polyline.Count < 2)
            return;

        var color = edge.Stroke ?? (edge.Selected ? Tokens.Primary.Base : Tokens.Border);
        float width = edge.Selected ? edge.StrokeWidth * 1.25f : edge.StrokeWidth;

        for (int i = 1; i < polyline.Count; i++)
            ctx.DrawLine(polyline[i - 1].X, polyline[i - 1].Y, polyline[i].X, polyline[i].Y, color, width);

        EdgePaintCountForTests++;
    }

    /// <summary>
    /// The marquee overlay, painted after <see cref="OnPaintContent"/> restores its viewport transform
    /// — the marquee is tracked in screen space and must not be scaled/panned like the graph content.
    /// </summary>
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        bool connecting =
            _mode == InteractionMode.Connecting && _connectionSourceNode is not null && _connectionSourceHandle is not null;
        if (!connecting && !_marqueeActive)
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

            var points = Flatten(path);
            for (int i = 1; i < points.Count; i++)
            {
                var a = GraphToScreen(points[i - 1].X, points[i - 1].Y);
                var b = GraphToScreen(points[i].X, points[i].Y);
                ctx.DrawLine(a.X, a.Y, b.X, b.Y, color, 2f);
            }
        }

        if (_marqueeActive)
        {
            var (x, y, w, h) = MarqueeScreenRect();
            ctx.FillRectangle(x, y, w, h, Tokens.SelectionFill);
            ctx.DrawRectangle(x, y, w, h, Tokens.Primary.Base, 1f);
        }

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

            foreach (var handle in node.Handles)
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
}
