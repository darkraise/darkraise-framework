namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    private GraphEdge? _reconnectingEdge;

    private GraphConnection _reconnectOriginal;

    [ThemeExempt("reconnect grip disc radius in screen pixels - interaction geometry, not themed chrome")]
    private const float ReconnectGripPaintRadius = 3.5f;

    public event EventHandler<GraphEdgeReconnectEventArgs>? EdgeReconnecting;

    public event EventHandler<GraphEdgeReconnectEventArgs>? EdgeReconnected;

    /// <summary>The edge a reconnect drag is moving, or null. NodeGraph hides it while the drag runs; a subclass that
    /// paints over edges reads this to hide its own decorations with it.</summary>
    public GraphEdge? ReconnectingEdge => _mode == InteractionMode.Reconnecting ? _reconnectingEdge : null;

    /// <summary>
    /// The reconnectable, SELECTED edge whose source or target endpoint sits under a screen point,
    /// or null. Must be tested before <see cref="HandleAt"/> in <see cref="PressCanvas"/>: an edge
    /// endpoint sits at the same point as its node's connection handle, so this has to win the race
    /// or a grab on an edge end silently starts a fresh connection instead.
    /// <para/>
    /// Restricted to selected edges deliberately: an already-connected handle sits at the exact
    /// same point as that edge's endpoint, and <see cref="IsStructurallyValid"/> places no cap on
    /// fan-out, so without this restriction it would become impossible to start a SECOND connection
    /// from a handle that already has one. Selecting the edge first is the signal that the user
    /// means to grab it rather than start something new; an unselected edge's endpoint behaves
    /// exactly like any other point on the handle.
    /// </summary>
    internal (GraphEdge Edge, bool AtEnd)? ReconnectTargetAt(float screenX, float screenY, bool modifier = false)
    {
        // Set-back grips sit on the edge itself: a modified press does not reconnect; it acts as the same press off the
        // grip would. The plain endpoint grip keeps its old behaviour.
        if (modifier && Options.Edges.ReconnectGripOffset > 0f)
            return null;

        var p = ScreenToGraph(screenX, screenY);

        // Selected edges paint on top regardless of list position (see OnPaintContent), and only
        // a selected edge is eligible at all, so this single pass covers both "topmost" and
        // "eligible" in one sweep.
        for (int i = Edges.Count - 1; i >= 0; i--)
            if (Edges[i].Selected && ReconnectHit(Edges[i], p) is { } hit)
                return hit;

        return null;
    }

    private (GraphEdge Edge, bool AtEnd)? ReconnectHit(GraphEdge edge, GraphPoint p)
    {
        if (!edge.Reconnectable || PathFor(edge) is null)
            return null;

        if (Options.Edges.ReconnectGripOffset > 0f)
            return OffsetGripHit(edge, p);

        if (
            Nodes[edge.TargetId] is { } targetNode
            && EndpointFor(edge, atEnd: true) is { } target
            && WithinHandleRadius(targetNode, p, target.Point)
        )
            return (edge, true);

        if (
            Nodes[edge.SourceId] is { } sourceNode
            && EndpointFor(edge, atEnd: false) is { } source
            && WithinHandleRadius(sourceNode, p, source.Point)
        )
            return (edge, false);

        return null;
    }

    /// <summary>Target end first, as <see cref="ReconnectHit"/> orders the plain grips, so overlapping grips on a short
    /// edge resolve the same way.</summary>
    private (GraphEdge Edge, bool AtEnd)? OffsetGripHit(GraphEdge edge, GraphPoint p)
    {
        if (ReconnectGrips(edge) is not { } grips)
            return null;
        float radius = Options.Edges.ReconnectGripRadius / Viewport.Zoom;
        if (WithinGrip(p, grips.Target, radius))
            return (edge, true);
        if (WithinGrip(p, grips.Source, radius))
            return (edge, false);
        return null;
    }

    private static bool WithinGrip(GraphPoint p, GraphPoint centre, float radius)
    {
        float dx = p.X - centre.X;
        float dy = p.Y - centre.Y;
        return dx * dx + dy * dy <= radius * radius;
    }

    /// <summary>
    /// The set-back grips in graph units: the points <see cref="GraphEdgeOptions.ReconnectGripOffset"/> screen pixels
    /// along the painted segments from each end, clamped to a third of their length so a short edge keeps two grips.
    /// Read off the rendered segments rather than <see cref="EndpointFor"/>, because a self-edge drawn by a custom router
    /// has both of its outline ends on one point; and rather than <see cref="PolylineFor"/>, whose points lose the
    /// boundaries between a custom router's subpaths, so a grip could land on a gap nothing paints.
    /// </summary>
    internal (GraphPoint Source, GraphPoint Target)? ReconnectGrips(GraphEdge edge)
    {
        var segments = RenderedPathFor(edge).Segments;
        if (segments.Count == 0)
            return null;
        float total = 0f;
        foreach (var segment in segments)
            total += SegmentLength(segment);
        if (total <= GraphGeometry.Epsilon)
            return null;
        float offset = MathF.Min(Options.Edges.ReconnectGripOffset / Viewport.Zoom, total / 3f);
        return (GripPointAlong(segments, offset), GripPointAlong(segments, total - offset));
    }

    private static GraphPoint GripPointAlong(IReadOnlyList<RenderedEdgeSegment> segments, float distance)
    {
        float left = distance;
        foreach (var segment in segments)
        {
            float step = SegmentLength(segment);
            if (step > 0f && left <= step)
                return PointToward(segment.Start, segment.End, left / step);
            left -= step;
        }
        return segments[^1].End;
    }

    /// <summary>The edges whose set-back grips paint: selected, reconnectable, drawable, and not the one being moved,
    /// which NodeGraph already hides.</summary>
    internal IEnumerable<GraphEdge> ReconnectGripEdges()
    {
        if (Options.Edges.ReconnectGripOffset <= 0f || !Options.Interaction.Interactive)
            yield break;
        foreach (var edge in _selectedEdges)
            if (edge.Reconnectable && !IsDetachedForReconnect(edge) && EdgeEndpointsVisible(edge))
                yield return edge;
    }

    private void PaintReconnectGrips(IDrawingContext ctx)
    {
        foreach (var edge in ReconnectGripEdges())
        {
            if (ReconnectGrips(edge) is not { } grips)
                continue;
            PaintReconnectGrip(ctx, grips.Source);
            PaintReconnectGrip(ctx, grips.Target);
        }
    }

    private void PaintReconnectGrip(IDrawingContext ctx, GraphPoint at)
    {
        var screen = GraphToScreen(at.X, at.Y);
        ctx.FillEllipse(
            screen.X - ReconnectGripPaintRadius,
            screen.Y - ReconnectGripPaintRadius,
            ReconnectGripPaintRadius * 2f,
            ReconnectGripPaintRadius * 2f,
            Tokens.Primary.Base
        );
    }

    /// <summary>
    /// Same radius the connection handles use, so grabbing an edge end feels identical — including
    /// the zoom floor. Without it the grip stayed six graph units while the port disc under it grew,
    /// and since reconnect is tested BEFORE the ports, pressing a selected edge's end started a new
    /// edge instead of detaching the existing one.
    /// </summary>
    private bool WithinHandleRadius(GraphNode node, GraphPoint p, GraphPoint centre)
    {
        float hit = HandleHitRadiusFor(node);
        float dx = p.X - centre.X;
        float dy = p.Y - centre.Y;
        return dx * dx + dy * dy <= hit * hit;
    }

    /// <summary>
    /// Pins the end the drag did NOT grab as the connection source, so Spec 1's entire connection
    /// machinery — <see cref="UpdateConnection"/>, <see cref="FindSnapTarget"/>, the pending-line
    /// paint in <see cref="OnPaintForeground"/> — runs for the rest of the gesture exactly as it
    /// does for a brand-new connection.
    /// </summary>
    private void BeginReconnect(GraphEdge edge, bool atEnd, int screenX, int screenY)
    {
        _reconnectingEdge = edge;
        _reconnectOriginal = new GraphConnection(edge.SourceId, edge.SourceHandleId, edge.TargetId, edge.TargetHandleId);

        // ReconnectTargetAt only returns a hit once PathFor(edge) has proved both endpoints
        // resolve, so the pinned end is guaranteed to resolve here too.
        _connectionSourceNode = Nodes[atEnd ? edge.SourceId : edge.TargetId]!;
        _connectionSourceHandle =
            (atEnd ? ResolveSourceHandle(edge) : ResolveTargetHandle(edge))
            ?? PerimeterGripFor(_connectionSourceNode, atEnd ? HandleKind.Source : HandleKind.Target);
        _connectionPinnedRole = atEnd ? HandleKind.Source : HandleKind.Target;
        _connectionSnap = null;
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _pressX = screenX;
        _pressY = screenY;
        _connectionMoved = false;
        _mode = InteractionMode.Reconnecting;

        // Mirrors BeginConnection: OnMouseUp's button guard must see the button that actually
        // armed this gesture, not whatever a previous gesture left behind.
        _gestureButton = MouseButton.Left;
        CaptureMouse();
        ApplyCursor(Options.Cursors.ConnectFree, HoveredHost);
    }

    private void CompleteReconnect()
    {
        var edge = _reconnectingEdge;
        var original = _reconnectOriginal;
        var pinnedNode = _connectionSourceNode;
        var pinnedHandle = _connectionSourceHandle;
        var snap = _connectionSnap;
        var role = _connectionPinnedRole;
        var moved = _connectionMoved;
        _reconnectingEdge = null;
        ResetConnectionState();

        if (edge is null || pinnedNode is null || pinnedHandle is null)
            return;

        // A press and release in place is a click on the grip: the drop reach could otherwise snap to a neighbouring port.
        if (snap is null || !moved)
        {
            ApplyConnection(edge, original);
            return;
        }

        // Same shape as CompleteConnection: normalise so source/target and their handle ids stay
        // consistent regardless of which end this drag actually grabbed, then gate the mutation on
        // the same validation hook a brand-new connection is subject to — it is honoured for
        // line-tinting during the drag, but the commit must not silently skip it.
        var proposed = Normalise(pinnedNode, pinnedHandle, role, snap.Value.Node, snap.Value.Handle);
        if (Options.Interaction.IsValidConnection is { } predicate && !predicate(proposed))
        {
            ApplyConnection(edge, original);
            return;
        }

        // Raised BEFORE the mutation, mirroring ConnectionCreating: a handler reading
        // args.Edge.TargetId to decide its veto must see the value the edge still has, and a veto
        // must prevent the repoint outright rather than mutate and revert — which would fire
        // OnEdgeChanged twice (cache eviction, PruneSelection, PruneHover) for a gesture that
        // officially never happened. Nothing mutates the edge during the gesture, so there is
        // nothing to revert here.
        var args = new GraphEdgeReconnectEventArgs(edge, original, proposed);
        EdgeReconnecting?.Invoke(this, args);
        if (args.Cancel)
            return;

        ApplyConnection(edge, proposed);

        // A fresh instance for the post-phase, as Deleted gets: handing back the args the veto ran
        // on lets a Reconnected handler set Cancel on a mutation that has already happened, where it
        // means nothing and reads as though it might.
        EdgeReconnected?.Invoke(this, new GraphEdgeReconnectEventArgs(edge, original, proposed));
    }

    private void CancelReconnect()
    {
        if (_reconnectingEdge is { } edge)
            ApplyConnection(edge, _reconnectOriginal);

        _reconnectingEdge = null;
        ResetConnectionState();
    }

    /// <summary>
    /// Writes all four fields from a resolved connection, not just the loose end — the pinned end's
    /// values already match what the edge carries, so re-writing them is a no-op under each
    /// setter's own equality guard. Handle ids come from the actual resolved <see cref="GraphHandle"/>
    /// objects via <see cref="Normalise"/>, never from a possibly-stale id string, so a repoint
    /// never leaves a handle id pointing at a handle the new node doesn't have.
    /// </summary>
    private static void ApplyConnection(GraphEdge edge, GraphConnection connection)
    {
        edge.SourceId = connection.SourceId;
        edge.SourceHandleId = connection.SourceHandleId;
        edge.TargetId = connection.TargetId;
        edge.TargetHandleId = connection.TargetHandleId;
    }
}
