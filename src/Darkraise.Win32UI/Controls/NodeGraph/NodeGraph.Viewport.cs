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
        if (Nodes.Count == 0 || Width <= 0 || Height <= 0)
            return false;

        float padding = options?.Padding ?? new FitViewOptions().Padding;
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;

        foreach (var node in Nodes)
        {
            if (!node.Visible)
                continue;
            var bounds = VisualBounds(node);
            minX = Math.Min(minX, bounds.X);
            minY = Math.Min(minY, bounds.Y);
            maxX = Math.Max(maxX, bounds.Right);
            maxY = Math.Max(maxY, bounds.Bottom);
        }

        if (minX > maxX || minY > maxY)
            return false;

        float boundsW = Math.Max(maxX - minX, 1f);
        float boundsH = Math.Max(maxY - minY, 1f);
        float availableW = Width * (1f - 2f * padding);
        float availableH = Height * (1f - 2f * padding);
        float zoom = Math.Clamp(
            Math.Min(availableW / boundsW, availableH / boundsH),
            Options.Viewport.MinZoom,
            Options.Viewport.MaxZoom
        );

        float centreX = (minX + maxX) / 2f;
        float centreY = (minY + maxY) / 2f;
        SetViewport(new GraphViewport(Width / 2f - centreX * zoom, Height / 2f - centreY * zoom, zoom));
        return true;
    }

    internal void OnNodeMoved(GraphNode node)
    {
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
