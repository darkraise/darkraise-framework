namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class NodeGraph
{
    private const int VkBack = 0x08;
    private const int VkEscape = 0x1B;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkA = 0x41;
    private const int VkDelete = 0x2E;

    public event EventHandler<GraphDeletionEventArgs>? Deleting;

    public event EventHandler<GraphDeletionEventArgs>? Deleted;

    internal bool HandleKeyForTests(int keyCode, bool shift, bool control = false) => HandleKey(keyCode, shift, control);

    protected internal override bool OnKeyDown(int keyCode) =>
        (IsCanvasFocused() && HandleKey(keyCode, IsShiftDown(), IsControlDown())) || base.OnKeyDown(keyCode);

    /// <summary>
    /// Canvas commands act only when the canvas itself holds focus. Keys bubble up from the focused
    /// control through every ancestor, and a control hosted inside a node — a Button, a CheckBox —
    /// consumes neither Delete nor the arrows, so without this check interacting with one of those
    /// would delete or nudge the very node it sits in. (A TextBox never showed the problem: its
    /// native EDIT keeps those keys and forwards only Escape.)
    /// </summary>
    private bool IsCanvasFocused() => ReferenceEquals((OwnerWindow ?? FindOwnerWindow())?.InputRouter?.FocusedControl, this);

    private bool HandleKey(int keyCode, bool shift, bool control)
    {
        // A locked graph is read-only: it must not delete, select or nudge from the keyboard any
        // more than it does from a press. Reporting the key as unhandled (rather than swallowing
        // it) lets it bubble to an ancestor instead of vanishing into a control that refuses to
        // act on it.
        if (!Interactive)
            return false;

        switch (keyCode)
        {
            case VkDelete:
            case VkBack:
                DeleteSelection();
                return true;

            case VkEscape:
                if (_mode is InteractionMode.DraggingNodes or InteractionMode.PressPending)
                    CancelNodeDrag();
                else if (_mode == InteractionMode.Marquee)
                    CancelMarquee();
                else if (_mode == InteractionMode.Connecting)
                    CancelConnection();
                else if (_mode == InteractionMode.Reconnecting)
                    CancelReconnect();
                else if (_mode == InteractionMode.Resizing)
                    CancelResize();
                else
                    ClearSelection();
                return true;

            case VkA when control:
                SelectAll();
                return true;

            case VkLeft:
                Nudge(-1, 0, shift);
                return true;
            case VkRight:
                Nudge(1, 0, shift);
                return true;
            case VkUp:
                Nudge(0, -1, shift);
                return true;
            case VkDown:
                Nudge(0, 1, shift);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Move the selection one step. A snapped step is exactly one grid cell, and Shift adds
    /// nothing further — a snapped graph has no meaningful sub-cell position to jump to.
    /// Reports through <see cref="NodeDragCompleted"/> like any other move: an undo stack built on
    /// that event would otherwise lose every keyboard nudge.
    /// </summary>
    private void Nudge(int dx, int dy, bool shift)
    {
        var moving = _selectedNodes.Where(n => n.Draggable).ToArray();
        if (moving.Length == 0)
            return;

        float stepX,
            stepY;
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            stepX = SnapGrid.Width;
            stepY = SnapGrid.Height;
        }
        else
        {
            stepX = stepY = shift ? 10f : 1f;
        }

        var from = moving.Select(n => new GraphPoint(n.X, n.Y)).ToArray();
        foreach (var node in moving)
            node.SetPosition(node.X + dx * stepX, node.Y + dy * stepY);
        var to = moving.Select(n => new GraphPoint(n.X, n.Y)).ToArray();

        NodeDragCompleted?.Invoke(this, new GraphNodeDragEventArgs(moving, from, to));
    }

    /// <summary>Delete every deletable selected node and edge, subject to the cancelable <see cref="Deleting"/> event.</summary>
    public void DeleteSelection()
    {
        // A drag only holds mouse capture, not keyboard focus, so Delete can land mid-drag. Cancel
        // it first — otherwise the eventual mouse-up's EndNodeDrag would fire NodeDragCompleted for
        // nodes this call is about to remove, polluting whatever undo stack consumes that event.
        // A press still short of the drag threshold goes the same way: it holds a capture and a
        // reference to a node this call may remove.
        if (_mode is InteractionMode.DraggingNodes or InteractionMode.PressPending)
            CancelNodeDrag();

        // Same for a connection: deleting its source node would strand the gesture holding a
        // detached node, and the eventual release would add an edge whose SourceId names a node
        // no longer in the graph.
        if (_mode == InteractionMode.Connecting)
            CancelConnection();

        // And a reconnect: deleting either endpoint node mid-gesture would strand the gesture
        // holding a pinned end that no longer exists, and the eventual release would write a snap
        // id (or revert) against an edge whose model may itself be about to be removed.
        if (_mode == InteractionMode.Reconnecting)
            CancelReconnect();

        // And a resize: deleting the grabbed node mid-gesture would strand it holding a detached
        // node, and the eventual release would fire NodeResized against a node no longer in the graph.
        if (_mode == InteractionMode.Resizing)
            CancelResize();

        // And the marquee, for the same reason the other two go: its eventual release would commit
        // a rectangle swept over nodes this call is about to remove.
        if (_mode == InteractionMode.Marquee)
            CancelMarquee();

        var nodes = _selectedNodes.Where(n => n.Deletable).ToArray();
        var edges = _selectedEdges.Where(e => e.Deletable).ToArray();
        if (nodes.Length == 0 && edges.Length == 0)
            return;

        var args = new GraphDeletionEventArgs(nodes, edges);
        Deleting?.Invoke(this, args);
        if (args.Cancel)
            return;

        // One removal per node and edge, each pruning the selection — coalesce them into the single
        // SelectionChanged a consumer expects from one delete.
        BeginSelectionBatch();
        try
        {
            foreach (var edge in edges)
                Edges.Remove(edge);
            foreach (var node in nodes)
                Nodes.Remove(node);

            ClearSelection();
        }
        finally
        {
            EndSelectionBatch();
        }

        Deleted?.Invoke(this, new GraphDeletionEventArgs(nodes, edges));
    }

    private static bool IsControlDown() => (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
}
