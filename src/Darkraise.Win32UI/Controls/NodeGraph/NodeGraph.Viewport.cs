namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

public partial class NodeGraph
{
    private static readonly float[] ZoomLadder = [0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f, 3f, 4f];

    private GraphViewport _viewport = GraphViewport.Identity;

    /// <summary>The pan and zoom transform: <c>screen = graph * Zoom + (X, Y)</c>.</summary>
    public GraphViewport Viewport
    {
        get => _viewport;
        set => SetViewport(value);
    }

    /// <summary>
    /// Raised after the camera actually moved. A change the clamp turns into the viewport already
    /// stored — the same pan, or a zoom already pinned at a limit — raises nothing, so a handler
    /// can treat every event as a real move without comparing against a copy it kept itself.
    /// <para/>
    /// This fires on every frame of a pan or an auto-pan. Handlers must be O(1) and allocate
    /// nothing; the event itself carries <see cref="EventArgs.Empty"/> for that reason.
    /// </summary>
    public event EventHandler<EventArgs>? ViewportChanged;

    /// <summary>
    /// Set both zoom bounds together, re-clamping the current viewport into the new range. The
    /// bounds are validated because every viewport change runs them through
    /// <see cref="Math.Clamp(float, float, float)"/>, which throws outright on an inverted range —
    /// a transposed pair would otherwise turn the next pan into an exception — and because a zero
    /// minimum would make <see cref="ScreenToGraph"/> divide by zero.
    /// </summary>
    public void SetZoomRange(float min, float max) => Options.Viewport.SetZoomRange(min, max);

    internal int NodeMovedCountForTests { get; private set; }

    public GraphPoint ScreenToGraph(float screenX, float screenY) =>
        new((screenX - _viewport.X) / _viewport.Zoom, (screenY - _viewport.Y) / _viewport.Zoom);

    public GraphPoint GraphToScreen(float graphX, float graphY) =>
        new(graphX * _viewport.Zoom + _viewport.X, graphY * _viewport.Zoom + _viewport.Y);

    public void SetViewport(GraphViewport viewport)
    {
        // Math.Clamp passes NaN straight through, and the record's own equality — which counts NaN
        // as equal to itself — would then store it. From there every ScreenToGraph returns NaN,
        // every host lands at (0, 0) through the saturating cast, and no relative gesture can
        // recover, because NaN survives all of them.
        if (!float.IsFinite(viewport.X) || !float.IsFinite(viewport.Y) || !float.IsFinite(viewport.Zoom))
            throw new ArgumentException("Viewport pan and zoom must be finite.", nameof(viewport));

        float zoom = Math.Clamp(viewport.Zoom, Options.Viewport.MinZoom, Options.Viewport.MaxZoom);
        var clamped = viewport with { Zoom = zoom };
        if (clamped == _viewport)
            return;

        // Edge geometry lives in graph space; only SyncNodeHostBounds (screen positions) needs
        // recomputing here. Invalidating it on pan/zoom would rebuild every edge every frame of
        // a drag — see EdgeGeometryRebuildCountForTests in NodeGraphEdgeRenderingTests.
        _viewport = clamped;
        SyncNodeHostBounds();
        ReanchorToolbars();
        Invalidate();
        ViewportChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Test seam: set the camera scale without going through a wheel event or a fit.</summary>
    internal void SetZoomForTests(float zoom) => SetViewport(_viewport with { Zoom = zoom });

    /// <summary>Zoom about a screen anchor, keeping the graph point under it stationary.</summary>
    public void ZoomAt(float screenX, float screenY, float newZoom)
    {
        float zoom = Math.Clamp(newZoom, Options.Viewport.MinZoom, Options.Viewport.MaxZoom);
        var anchor = ScreenToGraph(screenX, screenY);
        SetViewport(new GraphViewport(screenX - anchor.X * zoom, screenY - anchor.Y * zoom, zoom));
    }

    public void ZoomIn() => ZoomAt(Width / 2f, Height / 2f, NextLadderStep(_viewport.Zoom, up: true));

    public void ZoomOut() => ZoomAt(Width / 2f, Height / 2f, NextLadderStep(_viewport.Zoom, up: false));

    /// <summary>
    /// The next ladder stop in the requested direction. The ladder is fixed, but the zoom range is
    /// not: <see cref="SetZoomRange"/> can widen it past either end, and wheel zoom then reaches
    /// values no ladder entry covers. Falling back to the ladder's own end there sent the zoom
    /// BACKWARDS — zooming in at 5 landed on 4 — so past the ladder the step runs to the range
    /// limit instead, and stops only once there is genuinely no headroom left.
    /// </summary>
    private float NextLadderStep(float current, bool up)
    {
        const float epsilon = 0.001f;
        if (up)
        {
            foreach (float step in ZoomLadder)
                if (step > current + epsilon)
                    return step;
            return Options.Viewport.MaxZoom > current + epsilon ? Options.Viewport.MaxZoom : current;
        }

        for (int i = ZoomLadder.Length - 1; i >= 0; i--)
            if (ZoomLadder[i] < current - epsilon)
                return ZoomLadder[i];
        return Options.Viewport.MinZoom < current - epsilon ? Options.Viewport.MinZoom : current;
    }

    /// <summary>
    /// Frame the whole graph in the viewport, leaving <see cref="FitViewOptions.Padding"/> free.
    /// Returns whether it actually adjusted the viewport — <see langword="false"/> when there is
    /// nothing to fit (no nodes, a zero-sized canvas, or every node hidden).
    /// </summary>
    public bool FitView(FitViewOptions? options = null)
    {
        if (FitZoom(options) is not { } raw)
            return false;
        if (!TryVisibleBounds(out float minX, out float minY, out float maxX, out float maxY))
            return false;

        float zoom = Math.Clamp(raw, Options.Viewport.MinZoom, Options.Viewport.MaxZoom);
        float centreX = (minX + maxX) / 2f;
        float centreY = (minY + maxY) / 2f;
        SetViewport(new GraphViewport(Width / 2f - centreX * zoom, Height / 2f - centreY * zoom, zoom));
        return true;
    }

    public bool FitSelection(FitViewOptions? options = null)
    {
        if (
            Width <= 0
            || Height <= 0
            || !TryVisibleBounds(out float minX, out float minY, out float maxX, out float maxY, selectedOnly: true)
        )
            return false;
        float padding = options?.Padding ?? new FitViewOptions().Padding;
        float zoom = Math.Clamp(
            Math.Min(
                Width * (1f - 2f * padding) / Math.Max(maxX - minX, 1f),
                Height * (1f - 2f * padding) / Math.Max(maxY - minY, 1f)
            ),
            Options.Viewport.MinZoom,
            Options.Viewport.MaxZoom
        );
        SetViewport(new GraphViewport(Width / 2f - (minX + maxX) / 2f * zoom, Height / 2f - (minY + maxY) / 2f * zoom, zoom));
        return true;
    }

    /// <summary>
    /// The union of every VISIBLE node's <see cref="VisualBounds"/>, or false when there is none.
    /// Shared by <see cref="FitView"/> and <see cref="FitZoom"/> so the two can never disagree
    /// about what "the content" is — a floor derived from one and applied to the other would drift
    /// the moment an outside caption or a hidden node changed the answer.
    /// </summary>
    private bool TryVisibleBounds(out float minX, out float minY, out float maxX, out float maxY, bool selectedOnly = false)
    {
        minX = float.MaxValue;
        minY = float.MaxValue;
        maxX = float.MinValue;
        maxY = float.MinValue;

        foreach (var node in Nodes)
        {
            if (!node.Visible || selectedOnly && !node.Selected)
                continue;
            var bounds = VisualBounds(node);
            minX = Math.Min(minX, bounds.X);
            minY = Math.Min(minY, bounds.Y);
            maxX = Math.Max(maxX, bounds.Right);
            maxY = Math.Max(maxY, bounds.Bottom);
        }

        return minX <= maxX && minY <= maxY;
    }

    /// <summary>
    /// The zoom <see cref="FitView"/> would use, BEFORE the range clamp — or null when there is
    /// nothing to fit (no nodes, a zero-sized canvas, or every node hidden), the same three
    /// conditions on which <see cref="FitView"/> returns false.
    /// <para/>
    /// The unclamped value is the point. A host deriving a zoom FLOOR from how far out the content
    /// has to be framed cannot read that back off the viewport after a fit: the fit already
    /// clamped against the floor in force, so the floor would only ever confirm itself.
    /// </summary>
    public float? FitZoom(FitViewOptions? options = null)
    {
        if (Nodes.Count == 0 || Width <= 0 || Height <= 0)
            return null;
        if (!TryVisibleBounds(out float minX, out float minY, out float maxX, out float maxY))
            return null;

        float padding = options?.Padding ?? new FitViewOptions().Padding;
        float boundsW = Math.Max(maxX - minX, 1f);
        float boundsH = Math.Max(maxY - minY, 1f);
        return Math.Min(Width * (1f - 2f * padding) / boundsW, Height * (1f - 2f * padding) / boundsH);
    }

    internal void OnNodeMoved(GraphNode node)
    {
        InvalidateMinimapGeometry();
        InvalidateLastGeometryMetrics();
        NodeMovedCountForTests++;
        SyncNodeHostBounds(node);
        if (DeferGeometryChange())
            return;
        InvalidateEdgeGeometryAround(node);

        // After the eviction, never before: a moved node also moves the label anchors of its
        // incident edges, so an edge toolbar must re-anchor against the re-routed path.
        ReanchorToolbars();
        Invalidate();
    }

    /// <summary>
    /// Visibility flips the host and the incident edges' painted/hit-testable state. The cached
    /// edge geometry is untouched — the endpoints have not moved — unless the router is on, where
    /// a hidden card stops being an obstacle.
    /// </summary>
    internal void OnNodeVisibilityChanged(GraphNode node)
    {
        _zoomControls?.SyncState();
        InvalidateMinimapGeometry();
        InvalidateLastGeometryMetrics();
        SyncNodeHostBounds(node);
        if (Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
        Invalidate();
    }

    internal void OnNodeHandlesChanged(GraphNode node)
    {
        InvalidateLastGeometryMetrics();
        InvalidateEdgeGeometryAround(node);
        Invalidate();
    }
}
