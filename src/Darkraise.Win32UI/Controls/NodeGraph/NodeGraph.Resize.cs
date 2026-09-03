namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Which of a node's six resize grips a gesture has hold of. There are deliberately no mid-edge
/// Left/Right grips: those points are where the default connection handles sit, and the press
/// path gives connections precedence, so such grips could never be grabbed. The corners resize
/// both axes anyway.
/// </summary>
public enum GraphResizeHandle
{
    TopLeft,
    Top,
    TopRight,
    BottomRight,
    Bottom,
    BottomLeft,
}

public partial class NodeGraph
{
    [ThemeExempt("resize grip pick radius in graph units - handle geometry, matches HandleHitRadius")]
    internal const float ResizeHandleHitRadius = 6f;

    [ThemeExempt("resize grip visual half-size in graph units - handle geometry, matches HandleVisualRadius")]
    internal const float ResizeHandleVisualRadius = 4f;

    /// <summary>The grip centres, in graph space, for a node's six resize handles.</summary>
    internal static GraphPoint ResizeHandlePosition(GraphNode node, GraphResizeHandle handle)
    {
        float l = node.X,
            t = node.Y;
        float r = node.X + node.EffectiveWidth,
            b = node.Y + node.EffectiveHeight;
        float cx = (l + r) / 2f;
        return handle switch
        {
            GraphResizeHandle.TopLeft => new GraphPoint(l, t),
            GraphResizeHandle.Top => new GraphPoint(cx, t),
            GraphResizeHandle.TopRight => new GraphPoint(r, t),
            GraphResizeHandle.BottomRight => new GraphPoint(r, b),
            GraphResizeHandle.Bottom => new GraphPoint(cx, b),
            _ => new GraphPoint(l, b),
        };
    }

    /// <summary>The resize grip under a screen point, or null. Only selected resizable nodes have them.</summary>
    internal (GraphNode Node, GraphResizeHandle Handle)? ResizeHandleAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (!node.Visible || !node.Resizable || !node.Selected)
                continue;

            // Floored and capped like the connection handles: a corner grip that stays six graph
            // units is a sub-pixel target zoomed out, which is when a resize is hardest to aim.
            float hit = HandleHitRadiusFor(node);

            foreach (var handle in Enum.GetValues<GraphResizeHandle>())
            {
                var centre = ResizeHandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                if (dx * dx + dy * dy <= hit * hit)
                    return (node, handle);
            }
        }

        return null;
    }

    public event EventHandler<GraphNodeResizeEventArgs>? NodeResized;

    private GraphNode? _resizeNode;

    private GraphResizeHandle _resizeHandle;

    private int _resizeStartX;

    private int _resizeStartY;

    /// <summary>Bounds at PRESS time, immutable for the gesture's lifetime: <see cref="CancelResize"/>
    /// restores exactly these, and <see cref="EndResize"/> reports them as From no matter how the
    /// drag got where it ended up — mirrors <see cref="_dragOrigins"/> on the plain node drag.</summary>
    private float _resizeOrigX;

    private float _resizeOrigY;

    private float _resizeOrigWidth;

    private float _resizeOrigHeight;

    /// <summary>The RAW nullable sizes at press, per axis. Null on <see cref="GraphNode.Width"/>
    /// means "measure the content", and the effective values above have already resolved that away
    /// — restoring from them would silently convert a cancelled gesture into a permanent switch
    /// from auto-sized to fixed. <see cref="CancelResize"/> restores these instead, so an axis that
    /// was auto goes back to auto and an axis that was explicit goes back to its own number.</summary>
    private float? _resizeOrigExplicitWidth;

    private float? _resizeOrigExplicitHeight;

    /// <summary>
    /// The bounds the CURRENT measurement runs from. Identical to the press-time origins until a
    /// mid-gesture wheel re-baselines them, exactly as <see cref="_dragBaseline"/> stands apart from
    /// <see cref="_dragOrigins"/> on a plain node drag: the origins have to keep meaning press time
    /// for cancel and for the reported From, while the measurement has to follow the new scale.
    /// </summary>
    private float _resizeBaseX;

    private float _resizeBaseY;

    private float _resizeBaseWidth;

    private float _resizeBaseHeight;

    private void BeginResize(GraphNode node, GraphResizeHandle handle, int screenX, int screenY)
    {
        _resizeNode = node;
        _resizeHandle = handle;
        _resizeStartX = screenX;
        _resizeStartY = screenY;
        _resizeOrigX = node.X;
        _resizeOrigY = node.Y;
        _resizeOrigWidth = node.EffectiveWidth;
        _resizeOrigHeight = node.EffectiveHeight;
        _resizeOrigExplicitWidth = node.Width;
        _resizeOrigExplicitHeight = node.Height;
        _resizeBaseX = node.X;
        _resizeBaseY = node.Y;
        _resizeBaseWidth = node.EffectiveWidth;
        _resizeBaseHeight = node.EffectiveHeight;
        _mode = InteractionMode.Resizing;

        // Mirrors BeginConnection: PressHost reaches here before it assigns _gestureButton itself,
        // so without this a stale value from an earlier gesture (e.g. Middle from a prior pan)
        // would make the OnMouseUp guard reject the legitimate left release.
        _gestureButton = MouseButton.Left;
        CaptureMouse();
        ApplyCursor(ResizeCursorFor(handle), HostFor(node));
    }

    /// <summary>
    /// Recomputes the node's four edges from the ORIGINAL bounds captured at press, moves only the
    /// edges the grabbed grip owns by the zoom-adjusted screen delta, snaps those same edges to the
    /// grid, clamps each moving edge against the one it does not own so the minimum size can never
    /// push the anchor edge, then derives X/Y/Width/Height back out of the resulting rectangle.
    /// Measuring from the original bounds rather than the node's current (already-mutated) ones
    /// keeps every move an absolute placement against the press point, the same reasoning
    /// <see cref="UpdateNodeDrag"/> follows for a plain drag.
    /// </summary>
    private void UpdateResize(int screenX, int screenY)
    {
        if (_resizeNode is null)
            return;

        float dx = (screenX - _resizeStartX) / Viewport.Zoom;
        float dy = (screenY - _resizeStartY) / Viewport.Zoom;

        float left = _resizeBaseX;
        float top = _resizeBaseY;
        float right = _resizeBaseX + _resizeBaseWidth;
        float bottom = _resizeBaseY + _resizeBaseHeight;

        bool movesLeft = _resizeHandle is GraphResizeHandle.TopLeft or GraphResizeHandle.BottomLeft;
        bool movesTop = _resizeHandle is GraphResizeHandle.TopLeft or GraphResizeHandle.Top or GraphResizeHandle.TopRight;
        bool movesRight = _resizeHandle is GraphResizeHandle.TopRight or GraphResizeHandle.BottomRight;
        bool movesBottom =
            _resizeHandle is GraphResizeHandle.BottomRight or GraphResizeHandle.Bottom or GraphResizeHandle.BottomLeft;

        if (movesLeft)
            left += dx;
        if (movesTop)
            top += dy;
        if (movesRight)
            right += dx;
        if (movesBottom)
            bottom += dy;

        if (Options.Viewport.SnapToGrid && Options.Viewport.SnapGrid.Width > 0 && Options.Viewport.SnapGrid.Height > 0)
        {
            if (movesLeft)
                left = MathF.Round(left / Options.Viewport.SnapGrid.Width) * Options.Viewport.SnapGrid.Width;
            if (movesRight)
                right = MathF.Round(right / Options.Viewport.SnapGrid.Width) * Options.Viewport.SnapGrid.Width;
            if (movesTop)
                top = MathF.Round(top / Options.Viewport.SnapGrid.Height) * Options.Viewport.SnapGrid.Height;
            if (movesBottom)
                bottom = MathF.Round(bottom / Options.Viewport.SnapGrid.Height) * Options.Viewport.SnapGrid.Height;
        }

        _activeGuides.Clear();
        GraphNode[] exclude = [_resizeNode];
        if (movesLeft && SnapValueToGuides(left, vertical: true, exclude) is { } snappedLeft)
            left = snappedLeft;
        if (movesRight && SnapValueToGuides(right, vertical: true, exclude) is { } snappedRight)
            right = snappedRight;
        if (movesTop && SnapValueToGuides(top, vertical: false, exclude) is { } snappedTop)
            top = snappedTop;
        if (movesBottom && SnapValueToGuides(bottom, vertical: false, exclude) is { } snappedBottom)
            bottom = snappedBottom;

        // The opposite edge is the anchor: clamp the edge the grip owns against it, never the
        // reverse, or the minimum size would drag the anchor along with the grip.
        if (movesLeft)
            left = MathF.Min(left, right - _resizeNode.MinWidth);
        if (movesRight)
            right = MathF.Max(right, left + _resizeNode.MinWidth);
        if (movesTop)
            top = MathF.Min(top, bottom - _resizeNode.MinHeight);
        if (movesBottom)
            bottom = MathF.Max(bottom, top + _resizeNode.MinHeight);

        // Only the axes the grip owns get written. A Top or Bottom grip that also wrote Width would
        // fix an auto-sized width the user never touched, permanently detaching that axis from the
        // node's content. SetPosition stays unconditional — its equality guard no-ops when the
        // origin did not move.
        _resizeNode.SetPosition(left, top);
        if (movesLeft || movesRight)
            _resizeNode.Width = right - left;
        if (movesTop || movesBottom)
            _resizeNode.Height = bottom - top;

        ApplyCursor(ResizeCursorFor(_resizeHandle), HostFor(_resizeNode));
    }

    /// <summary>
    /// Fires <see cref="NodeResized"/> only when the bounds actually changed — a grip pressed and
    /// released without a move must not put a no-op entry on whatever undo stack consumes the
    /// event, mirroring <see cref="EndNodeDrag"/>. All four components count, not just the two
    /// dimensions: position is part of the payload, so a move without a size change is still a
    /// change the consumer has to see.
    /// </summary>
    private void EndResize()
    {
        ClearGuides();
        var node = _resizeNode;
        _resizeNode = null;
        if (node is null)
            return;

        float toWidth = node.EffectiveWidth;
        float toHeight = node.EffectiveHeight;
        // Unconditional: a resize back to its origin may have built the router's map mid-gesture.
        if (Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
        if (toWidth == _resizeOrigWidth && toHeight == _resizeOrigHeight && node.X == _resizeOrigX && node.Y == _resizeOrigY)
            return;

        NodeResized?.Invoke(
            this,
            new GraphNodeResizeEventArgs(
                node,
                new GraphPoint(_resizeOrigX, _resizeOrigY),
                _resizeOrigWidth,
                _resizeOrigHeight,
                new GraphPoint(node.X, node.Y),
                toWidth,
                toHeight
            )
        );
    }

    private void CancelResize()
    {
        ClearGuides();
        if (_resizeNode is { } node)
        {
            node.SetPosition(_resizeOrigX, _resizeOrigY);
            node.Width = _resizeOrigExplicitWidth;
            node.Height = _resizeOrigExplicitHeight;
        }

        _resizeNode = null;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        if (Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
    }
}
