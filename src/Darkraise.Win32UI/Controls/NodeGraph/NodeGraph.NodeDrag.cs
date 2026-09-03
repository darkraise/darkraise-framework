namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class NodeGraph
{
    private readonly List<GraphNode> _draggingNodes = [];

    /// <summary>Positions at PRESS time, immutable for the drag's lifetime: cancel restores to
    /// these and <see cref="NodeDragCompleted"/> reports them as From, no matter how often the
    /// measurement is re-baselined mid-drag.</summary>
    private readonly List<GraphPoint> _dragOrigins = [];

    /// <summary>Positions the current screen delta is measured against. Starts equal to
    /// <see cref="_dragOrigins"/> and moves forward whenever a mid-drag wheel re-baselines the
    /// gesture — keeping measurement and provenance apart.</summary>
    private readonly List<GraphPoint> _dragBaseline = [];

    private GraphNode? _dragPrimary;

    private int _dragStartX;

    private int _dragStartY;

    /// <summary>The node a press has claimed but not yet started dragging — see <see cref="PromoteToNodeDrag"/>.</summary>
    private GraphNode? _pendingDragNode;

    private int _dragThresholdX = SystemDragThreshold.X;

    private int _dragThresholdY = SystemDragThreshold.Y;

    public event EventHandler<GraphNodeDragEventArgs>? NodeDragCompleted;

    /// <summary>
    /// Test seam: pin the threshold rather than inheriting the host machine's mouse settings, which
    /// a headless run has no business depending on. Per-instance on purpose — a static would race
    /// across the parallel suite.
    /// </summary>
    internal void SetDragThresholdForTests(int x, int y) => (_dragThresholdX, _dragThresholdY) = (x, y);

    /// <summary>Whether the pointer has left the click-tolerance rectangle centred on the press point.</summary>
    private bool ExceedsDragThreshold(int x, int y) =>
        SystemDragThreshold.Exceeds(x - _pressX, y - _pressY, _dragThresholdX, _dragThresholdY);

    /// <summary>
    /// Turn a pending press into a real drag once the pointer has travelled far enough. The drag is
    /// measured from the PRESS point, not from here, so the grab point stays under the cursor —
    /// the node catches up by the threshold distance in the same move, which is what every Windows
    /// drag does. Returns false when there was nothing draggable after all, having already given
    /// the capture back.
    /// </summary>
    private bool PromoteToNodeDrag()
    {
        var node = _pendingDragNode;
        _pendingDragNode = null;

        // The press only holds a reference, so the node can have left the graph in the meantime —
        // removed outright, or swapped for another instance carrying the same id. Dragging the
        // detached object would move something nothing paints.
        if (node is not null && ReferenceEquals(Nodes[node.Id], node))
            BeginNodeDrag(node, _pressX, _pressY);

        if (_mode == InteractionMode.DraggingNodes)
            return true;

        // BeginNodeDrag bails to None when nothing in the selection is draggable. It took no
        // capture on that path, but the press did, so releasing here is ours to do.
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        return false;
    }

    internal void BeginNodeDragForTests(GraphNode node, int screenX, int screenY) => BeginNodeDrag(node, screenX, screenY);

    internal void CancelDragForTests() => CancelNodeDrag();

    private void BeginNodeDrag(GraphNode node, int screenX, int screenY)
    {
        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragBaseline.Clear();

        // A node the user cannot drag does not start a drag at all, matching xyflow. The pressed
        // node is the one under the hand, so treating it as a mere member of the selection let a
        // grab on a pinned node move everything around it while the node itself stayed put —
        // grabbing one thing and moving another.
        if (!node.Draggable)
        {
            _dragPrimary = null;
            _mode = InteractionMode.None;
            return;
        }

        // Dragging a node that is part of the selection moves the whole selection.
        if (node.Selected && _selectedNodes.Count > 0)
            _draggingNodes.AddRange(_selectedNodes.Where(n => n.Draggable));
        else if (node.Draggable)
            _draggingNodes.Add(node);

        if (_draggingNodes.Count == 0)
        {
            _dragPrimary = null;
            _mode = InteractionMode.None;
            return;
        }

        // A descendant of another dragged node is already moved by that node's cascade. Left in the
        // list too it would take the delta twice and race ahead by exactly the drag distance. The
        // topmost node of any chain always survives this, so the list cannot become empty.
        //
        // Snapshot first: RemoveAll compacts the list in place, and the BCL leaves predicate access
        // to the list being compacted undefined. HasAncestorIn iterates the candidates it is given,
        // so handing it the live list would be reading a collection mid-mutation.
        if (_draggingNodes.Count > 1)
        {
            var candidates = _draggingNodes.ToArray();
            _draggingNodes.RemoveAll(candidate => HasAncestorIn(candidate, candidates));
        }

        _dragPrimary = _draggingNodes.Contains(node) ? node : _draggingNodes[0];
        foreach (var dragged in _draggingNodes)
        {
            _dragOrigins.Add(new GraphPoint(dragged.X, dragged.Y));
            _dragBaseline.Add(new GraphPoint(dragged.X, dragged.Y));
        }

        _dragStartX = screenX;
        _dragStartY = screenY;
        _mode = InteractionMode.DraggingNodes;
        CaptureMouse();
        ApplyCursor(Options.Cursors.NodeDrag, HostFor(node));
    }

    private void UpdateNodeDrag(int screenX, int screenY)
    {
        if (_dragPrimary is null)
            return;

        float dx = (screenX - _dragStartX) / Viewport.Zoom;
        float dy = (screenY - _dragStartY) / Viewport.Zoom;

        int primaryIndex = _draggingNodes.IndexOf(_dragPrimary);
        var primaryBaseline = _dragBaseline[primaryIndex];
        float targetX = primaryBaseline.X + dx;
        float targetY = primaryBaseline.Y + dy;

        // Snap the primary node, then shift the rest by the same offset so the
        // selection keeps its relative layout.
        if (Options.Viewport.SnapToGrid && Options.Viewport.SnapGrid.Width > 0 && Options.Viewport.SnapGrid.Height > 0)
        {
            targetX = MathF.Round(targetX / Options.Viewport.SnapGrid.Width) * Options.Viewport.SnapGrid.Width;
            targetY = MathF.Round(targetY / Options.Viewport.SnapGrid.Height) * Options.Viewport.SnapGrid.Height;
        }

        // Guides win over the grid: a node aligned with its neighbour reads as intended even when
        // that neighbour is off-grid.
        var (guideDx, guideDy) = SnapRectToGuides(
            targetX,
            targetY,
            _dragPrimary.EffectiveWidth,
            _dragPrimary.EffectiveHeight,
            _draggingNodes
        );
        targetX += guideDx;
        targetY += guideDy;

        float offsetX = targetX - primaryBaseline.X;
        float offsetY = targetY - primaryBaseline.Y;

        for (int i = 0; i < _draggingNodes.Count; i++)
            _draggingNodes[i].SetPosition(_dragBaseline[i].X + offsetX, _dragBaseline[i].Y + offsetY);
    }

    private void EndNodeDrag()
    {
        ClearGuides();
        if (_draggingNodes.Count == 0)
            return;

        var nodes = _draggingNodes.ToArray();
        var from = _dragOrigins.ToArray();
        var to = nodes.Select(n => new GraphPoint(n.X, n.Y)).ToArray();

        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragBaseline.Clear();
        _dragPrimary = null;

        // The drag threshold keeps a plain click from ever reaching here, but a drag that wandered
        // out and back, or one snapped to the same grid cell it started in, still arrives with
        // from == to. Firing then would put a no-op entry on whatever undo stack consumes the
        // event — see the NodeDragCompleted doc comment.
        bool moved = false;
        for (int i = 0; i < from.Length; i++)
            if (from[i] != to[i])
            {
                moved = true;
                break;
            }

        // The drop is where the router runs: every lane may change, not only the moved node's —
        // and a drag back to its origin may have built the map from a mid-drag rectangle.
        if (Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();

        if (moved)
            NodeDragCompleted?.Invoke(this, new GraphNodeDragEventArgs(nodes, from, to));
    }

    /// <summary>
    /// Also the exit for a press that never crossed the threshold: there is nothing to restore in
    /// that case, but the pending node and the capture the press took still have to go.
    /// </summary>
    private void CancelNodeDrag()
    {
        ClearGuides();
        bool wasDragging = _draggingNodes.Count > 0;
        for (int i = 0; i < _draggingNodes.Count; i++)
            _draggingNodes[i].SetPosition(_dragOrigins[i].X, _dragOrigins[i].Y);

        _pendingDragNode = null;
        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragBaseline.Clear();
        _dragPrimary = null;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();

        // The moved edges took the plain path while the drag was live; they route again now. A
        // press that never became a drag moved nothing and keeps the routes.
        if (wasDragging && Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
    }
}
