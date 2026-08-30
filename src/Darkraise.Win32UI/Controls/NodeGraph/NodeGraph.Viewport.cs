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

    private float _detailFloor = 20f;

    /// <summary>
    /// The screen height, in pixels, below which a node paints as its bare box: background, border
    /// and shape, but none of its content. A card zoomed to ten pixels renders its label and icon
    /// as noise - a 241-node script at fit-to-view sits near a quarter zoom, where nothing inside a
    /// card is legible and the detail only muddies the shapes. A floor on rendered height rather
    /// than a zoom threshold keeps a large node's label longer than a small one's, which is the way
    /// round that reads. Zero paints every node's content at every zoom.
    /// </summary>
    public float DetailFloor
    {
        get => _detailFloor;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), value, "The detail floor must be finite and not negative.");
            if (_detailFloor == value)
                return;
            _detailFloor = value;
            SyncNodeHostBounds();
            Invalidate();
        }
    }

    private float _minZoom = 0.25f;

    private float _maxZoom = 4f;

    /// <summary>Setting this above <see cref="MaxZoom"/> throws; use <see cref="SetZoomRange"/> to move both at once.</summary>
    public float MinZoom
    {
        get => _minZoom;
        set => SetZoomRange(value, _maxZoom);
    }

    /// <summary>Setting this below <see cref="MinZoom"/> throws; use <see cref="SetZoomRange"/> to move both at once.</summary>
    public float MaxZoom
    {
        get => _maxZoom;
        set => SetZoomRange(_minZoom, value);
    }

    /// <summary>
    /// Set both zoom bounds together, re-clamping the current viewport into the new range. The
    /// bounds are validated because every viewport change runs them through
    /// <see cref="Math.Clamp(float, float, float)"/>, which throws outright on an inverted range —
    /// a transposed pair would otherwise turn the next pan into an exception — and because a zero
    /// minimum would make <see cref="ScreenToGraph"/> divide by zero.
    /// </summary>
    public void SetZoomRange(float min, float max)
    {
        if (!float.IsFinite(min) || !float.IsFinite(max))
            throw new ArgumentOutOfRangeException(nameof(min), $"Zoom bounds must be finite, not ({min}, {max}).");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(min);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, min);

        _minZoom = min;
        _maxZoom = max;
        SetViewport(_viewport);
    }

    public bool SnapToGrid { get; set; }

    public Size SnapGrid { get; set; } = new(15, 15);

    public GraphEdgeRouting ConnectionLineRouting { get; set; } = GraphEdgeRouting.Bezier;

    private bool _spreadStepEdges;

    /// <summary>
    /// Give every step-routed edge that turns in the same gap its own channel across that gap,
    /// instead of all of them turning on the midpoint and drawing one line over another. Edges are
    /// grouped by the node side they arrive at; within a group the channels run in source order so
    /// the crossing runs do not cross each other. Off by default: a hand-placed diagram expects the
    /// midpoint. Edges with waypoints, a custom router, or a non-step routing are left alone.
    /// </summary>
    public bool SpreadStepEdges
    {
        get => _spreadStepEdges;
        set
        {
            if (_spreadStepEdges == value)
                return;
            _spreadStepEdges = value;
            InvalidateEdgeGeometry();
            Invalidate();
        }
    }

    private GraphHandleVisibility _handleVisibility;

    /// <summary>When node handles are painted; see <see cref="GraphHandleVisibility"/>.</summary>
    public GraphHandleVisibility HandleVisibility
    {
        get => _handleVisibility;
        set
        {
            if (_handleVisibility == value)
                return;
            _handleVisibility = value;
            Invalidate();
        }
    }

    /// <summary>Final say on whether a proposed link may be created. Runs after structural checks.</summary>
    public Func<GraphConnection, bool>? IsValidConnection { get; set; }

    public bool FitViewOnLoad { get; set; }

    /// <summary>
    /// When false the graph is read-only: no dragging, connecting, marquee selection, node/edge
    /// selection or keyboard commands (delete, select-all, nudge). Pan, zoom and fit-view keep
    /// working, and every programmatic API (including <see cref="DeleteSelection"/>,
    /// <see cref="SelectAll"/>, <see cref="ClearSelection"/>) is unaffected — this gates user
    /// interaction, not the API surface. Per-object Draggable/Connectable/Selectable flags are not
    /// written, so restoring this restores the consumer's configuration exactly. Interaction
    /// features added later are expected to honour this flag as they land.
    /// <para/>
    /// Locking also cancels an open inline label edit, discarding what was typed: a lock means the
    /// model must not change, and a commit is a change.
    /// <para/>
    /// Locking cancels whatever gesture is in flight. Without that the read-only promise is only
    /// half kept: the mouse-up handlers do not consult this flag, so a drag, resize or reconnect
    /// armed before the lock would still commit on release — while the keyboard guard swallows
    /// Escape, leaving the user no way to abandon it either.
    /// </summary>
    public bool Interactive
    {
        get => _interactive;
        set
        {
            if (_interactive == value)
                return;
            _interactive = value;
            if (!value)
            {
                CancelActiveGesture();

                // Panning is deliberately not cancelled — a locked graph stays navigable — but the
                // click-to-clear it armed at press time is a selection change, and locking is meant
                // to freeze the selection as it stands. Disarm it or the release still clears.
                _pressClearedSelection = false;
                _drawAnnotationArmed = false;
                CancelLabelEdit();
            }

            // A programmatic write must not leave the lock button painting the opposite state.
            _zoomControls?.SyncLockIcon();
        }
    }

    private bool _interactive = true;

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

        float zoom = Math.Clamp(viewport.Zoom, MinZoom, MaxZoom);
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

    /// <summary>Zoom about a screen anchor, keeping the graph point under it stationary.</summary>
    public void ZoomAt(float screenX, float screenY, float newZoom)
    {
        float zoom = Math.Clamp(newZoom, MinZoom, MaxZoom);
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
            return MaxZoom > current + epsilon ? MaxZoom : current;
        }

        for (int i = ZoomLadder.Length - 1; i >= 0; i--)
            if (ZoomLadder[i] < current - epsilon)
                return ZoomLadder[i];
        return MinZoom < current - epsilon ? MinZoom : current;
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
            minX = Math.Min(minX, node.X);
            minY = Math.Min(minY, node.Y);
            maxX = Math.Max(maxX, node.X + node.EffectiveWidth);
            maxY = Math.Max(maxY, node.Y + node.EffectiveHeight);
        }

        if (minX > maxX || minY > maxY)
            return false;

        float boundsW = Math.Max(maxX - minX, 1f);
        float boundsH = Math.Max(maxY - minY, 1f);
        float availableW = Width * (1f - 2f * padding);
        float availableH = Height * (1f - 2f * padding);
        float zoom = Math.Clamp(Math.Min(availableW / boundsW, availableH / boundsH), MinZoom, MaxZoom);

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
        if (RouteAroundObstacles)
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
