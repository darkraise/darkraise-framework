namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private readonly List<GraphNode> _draggingNodes = [];

    private readonly List<GraphPoint> _dragOrigins = [];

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
            _dragOrigins.Add(new GraphPoint(dragged.X, dragged.Y));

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
        var primaryOrigin = _dragOrigins[primaryIndex];
        float targetX = primaryOrigin.X + dx;
        float targetY = primaryOrigin.Y + dy;

        // Snap the primary node, then shift the rest by the same offset so the
        // selection keeps its relative layout.
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            targetX = MathF.Round(targetX / SnapGrid.Width) * SnapGrid.Width;
            targetY = MathF.Round(targetY / SnapGrid.Height) * SnapGrid.Height;
        }

        float offsetX = targetX - primaryOrigin.X;
        float offsetY = targetY - primaryOrigin.Y;

        for (int i = 0; i < _draggingNodes.Count; i++)
            _draggingNodes[i].SetPosition(_dragOrigins[i].X + offsetX, _dragOrigins[i].Y + offsetY);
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
        _dragPrimary = null;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
    }
}
