namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("grip geometry in screen pixels, not themed chrome")]
    private const float WaypointGripRadius = 4f;

    [ThemeExempt("grip geometry in screen pixels, not themed chrome")]
    private const float WaypointGripHitRadius = 7f;

    private GraphEdge? _waypointEdge;

    private int _waypointIndex = -1;

    private GraphPoint[] _waypointsBefore = [];

    /// <summary>A midpoint grip inserts its waypoint only once the pointer leaves the click
    /// tolerance: a plain click on a hollow grip must not change the model.</summary>
    private bool _waypointInsertPending;

    /// <summary>Raised once a grip gesture has finished editing an edge's waypoints, with both lists.</summary>
    public event EventHandler<GraphEdgeWaypointsEventArgs>? EdgeWaypointsChanged;

    internal (GraphEdge Edge, int Index, bool IsMidpoint)? WaypointGripAtForTests(float screenX, float screenY) =>
        WaypointGripAt(screenX, screenY);

    /// <summary>
    /// The control points a selected edge shows grips at: its two endpoints with the waypoints
    /// between them. Grips only make sense on polyline routers; a Bezier ignores waypoints, so it
    /// offers none.
    /// </summary>
    private List<GraphPoint>? ControlPoints(GraphEdge edge)
    {
        // Same gates as painting and hit-testing the edge itself: a locked graph offers no edit
        // affordance, and an edge into a hidden node paints nothing to put grips on.
        if (!Options.Interaction.Interactive || !edge.Selected || !EdgeEndpointsVisible(edge))
            return null;
        if (edge.Routing is GraphEdgeRouting.Bezier or GraphEdgeRouting.SimpleBezier)
            return null;

        var source = EndpointFor(edge, atEnd: false);
        var target = EndpointFor(edge, atEnd: true);
        if (source is null || target is null)
            return null;

        List<GraphPoint> points = [source.Value.Point];
        points.AddRange(edge.Waypoints);
        points.Add(target.Value.Point);
        return points;
    }

    /// <summary>A waypoint grip (filled) wins over a midpoint grip (hollow) when both are in reach.</summary>
    internal (GraphEdge Edge, int Index, bool IsMidpoint)? WaypointGripAt(float screenX, float screenY)
    {
        float hit = WaypointGripHitRadius / Viewport.Zoom;
        var p = ScreenToGraph(screenX, screenY);

        foreach (var edge in _selectedEdges)
        {
            if (ControlPoints(edge) is not { } points)
                continue;

            for (int i = 0; i < edge.Waypoints.Count; i++)
                if (Within(p, edge.Waypoints[i], hit))
                    return (edge, i, false);

            for (int i = 1; i < points.Count; i++)
            {
                var mid = new GraphPoint((points[i - 1].X + points[i].X) / 2f, (points[i - 1].Y + points[i].Y) / 2f);

                // Inserting at i-1 puts the new point between points[i-1] and points[i].
                if (Within(p, mid, hit))
                    return (edge, i - 1, true);
            }
        }

        return null;
    }

    private static bool Within(GraphPoint p, GraphPoint q, float radius) =>
        (p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y) <= radius * radius;

    private void BeginWaypointDrag(GraphEdge edge, int index, bool isMidpoint, int screenX, int screenY)
    {
        _waypointEdge = edge;
        _waypointsBefore = edge.Waypoints.ToArray();
        _waypointIndex = index;
        _waypointInsertPending = isMidpoint;
        _pressX = screenX;
        _pressY = screenY;

        _gestureButton = MouseButton.Left;
        _mode = InteractionMode.DraggingWaypoint;
        CaptureMouse();
        ApplyCursor(Options.Cursors.Waypoint, HoveredHost);
    }

    private void UpdateWaypointDrag(int screenX, int screenY)
    {
        if (_waypointEdge is null || _waypointIndex < 0)
            return;

        if (_waypointInsertPending)
        {
            if (!ExceedsDragThreshold(screenX, screenY))
                return;

            _waypointEdge.Waypoints.Insert(_waypointIndex, ScreenToGraph(screenX, screenY));
            _waypointInsertPending = false;
        }

        var p = ScreenToGraph(screenX, screenY);
        if (Options.Viewport.SnapToGrid && Options.Viewport.SnapGrid.Width > 0 && Options.Viewport.SnapGrid.Height > 0)
            p = new GraphPoint(
                MathF.Round(p.X / Options.Viewport.SnapGrid.Width) * Options.Viewport.SnapGrid.Width,
                MathF.Round(p.Y / Options.Viewport.SnapGrid.Height) * Options.Viewport.SnapGrid.Height
            );

        _waypointEdge.Waypoints[_waypointIndex] = p;
    }

    private void CompleteWaypointDrag()
    {
        var edge = _waypointEdge;
        var before = _waypointsBefore;
        ResetWaypointDrag();

        // A click that moved nothing is not an edit: reporting it would put a no-op on an undo stack.
        if (edge is not null && !before.AsSpan().SequenceEqual(edge.Waypoints.ToArray()))
            EdgeWaypointsChanged?.Invoke(this, new GraphEdgeWaypointsEventArgs(edge, before, edge.Waypoints.ToArray()));
    }

    /// <summary>Escape: put the list back exactly as it was and report nothing.</summary>
    private void CancelWaypointDrag()
    {
        _waypointEdge?.Waypoints.Replace(_waypointsBefore);
        ResetWaypointDrag();
    }

    private void ResetWaypointDrag()
    {
        StopAutoPan();
        _waypointEdge = null;
        _waypointIndex = -1;
        _waypointsBefore = [];
        _waypointInsertPending = false;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
    }

    private bool RemoveWaypointAt(int screenX, int screenY)
    {
        if (WaypointGripAt(screenX, screenY) is not { IsMidpoint: false } grip)
            return false;

        // Win32 delivers a double-click as a press followed by the double-click, so the press has
        // already armed a gesture on this very grip: a waypoint drag, or a reconnect where a reconnect
        // grip sits over the waypoint. End it first, or the removal leaves the gesture pointing at a
        // slot that no longer exists. The press never moved, so a cancelled waypoint drag restores
        // the list it already holds.
        CancelActiveGesture();

        var before = grip.Edge.Waypoints.ToArray();
        grip.Edge.Waypoints.RemoveAt(grip.Index);
        EdgeWaypointsChanged?.Invoke(this, new GraphEdgeWaypointsEventArgs(grip.Edge, before, grip.Edge.Waypoints.ToArray()));
        return true;
    }

    /// <summary>Paints in screen space, after the viewport transform is restored, so grips keep a constant size.</summary>
    private void PaintWaypointGrips(IDrawingContext ctx)
    {
        foreach (var edge in _selectedEdges)
        {
            if (ControlPoints(edge) is not { } points)
                continue;

            for (int i = 1; i < points.Count; i++)
            {
                var mid = GraphToScreen((points[i - 1].X + points[i].X) / 2f, (points[i - 1].Y + points[i].Y) / 2f);
                ctx.FillEllipse(
                    mid.X - WaypointGripRadius,
                    mid.Y - WaypointGripRadius,
                    WaypointGripRadius * 2f,
                    WaypointGripRadius * 2f,
                    Tokens.SurfaceRaised
                );
                ctx.DrawEllipse(
                    mid.X - WaypointGripRadius,
                    mid.Y - WaypointGripRadius,
                    WaypointGripRadius * 2f,
                    WaypointGripRadius * 2f,
                    Tokens.Primary.Base,
                    1f
                );
            }

            foreach (var waypoint in edge.Waypoints)
            {
                var at = GraphToScreen(waypoint.X, waypoint.Y);
                ctx.FillEllipse(
                    at.X - WaypointGripRadius,
                    at.Y - WaypointGripRadius,
                    WaypointGripRadius * 2f,
                    WaypointGripRadius * 2f,
                    Tokens.Primary.Base
                );
            }
        }
    }
}
