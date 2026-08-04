namespace Darkraise.Win32UI.Controls;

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

    public event EventHandler<GraphNodeDragEventArgs>? NodeDragCompleted;

    internal void BeginNodeDragForTests(GraphNode node, int screenX, int screenY) => BeginNodeDrag(node, screenX, screenY);

    internal void CancelDragForTests() => CancelNodeDrag();

    private void BeginNodeDrag(GraphNode node, int screenX, int screenY)
    {
        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragBaseline.Clear();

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
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            targetX = MathF.Round(targetX / SnapGrid.Width) * SnapGrid.Width;
            targetY = MathF.Round(targetY / SnapGrid.Height) * SnapGrid.Height;
        }

        float offsetX = targetX - primaryBaseline.X;
        float offsetY = targetY - primaryBaseline.Y;

        for (int i = 0; i < _draggingNodes.Count; i++)
            _draggingNodes[i].SetPosition(_dragBaseline[i].X + offsetX, _dragBaseline[i].Y + offsetY);
    }

    private void EndNodeDrag()
    {
        if (_draggingNodes.Count == 0)
            return;

        var nodes = _draggingNodes.ToArray();
        var from = _dragOrigins.ToArray();
        var to = nodes.Select(n => new GraphPoint(n.X, n.Y)).ToArray();

        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragBaseline.Clear();
        _dragPrimary = null;

        // A click with no movement (the brief deliberately skips the OS drag threshold) reaches
        // here with from == to for every node. Firing in that case would let a plain click pollute
        // an undo stack — see the NodeDragCompleted doc comment — with a no-op entry.
        bool moved = false;
        for (int i = 0; i < from.Length; i++)
            if (from[i] != to[i])
            {
                moved = true;
                break;
            }

        if (moved)
            NodeDragCompleted?.Invoke(this, new GraphNodeDragEventArgs(nodes, from, to));
    }

    private void CancelNodeDrag()
    {
        for (int i = 0; i < _draggingNodes.Count; i++)
            _draggingNodes[i].SetPosition(_dragOrigins[i].X, _dragOrigins[i].Y);

        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragBaseline.Clear();
        _dragPrimary = null;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
    }
}
