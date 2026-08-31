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
        if (!Options.Interaction.Interactive)
            return false;

        switch (keyCode)
        {
            case VkDelete:
            case VkBack:
                DeleteSelection();
                return true;

            case VkEscape:
                StopAutoPan();
                if (_mode is InteractionMode.DraggingNodes or InteractionMode.PressPending)
                    CancelNodeDrag();
                else if (_mode == InteractionMode.Marquee)
                    CancelMarquee();
                else if (_mode == InteractionMode.DraggingWaypoint)
                    CancelWaypointDrag();
                else if (_mode is InteractionMode.Connecting or InteractionMode.ConnectPressPending)
                    CancelConnection();
                else if (_mode == InteractionMode.Reconnecting)
                    CancelReconnect();
                else if (_mode == InteractionMode.Resizing)
                    CancelResize();
                else if (_mode is InteractionMode.AnnotationPressPending or InteractionMode.DraggingAnnotation)
                    CancelAnnotationDrag();
                else if (_mode == InteractionMode.ResizingAnnotation)
                    CancelAnnotationResize();
                else if (_mode == InteractionMode.DrawingAnnotation || _drawAnnotationArmed)
                    CancelDrawAnnotation();
                else
                {
                    // Report the key as handled only if it actually did something. With no gesture
                    // and an empty selection Escape means nothing here, and swallowing it would
                    // stop it reaching an ancestor that does have something to close.
                    // The annotation clause matters: without it Escape reports the key as unhandled
                    // and never reaches ClearSelection, so an annotation-only selection has no
                    // keyboard route to being cleared at all.
                    if (_selectedNodes.Count == 0 && _selectedEdges.Count == 0 && _selectedAnnotation is null)
                        return false;
                    ClearSelection();
                }
                return true;

            case VkA when control:
                SelectAll();
                return true;

            case VkLeft:
            case VkRight:
            case VkUp:
            case VkDown:
                // A nudge mid-gesture is undone visually by the very next mouse move, which
                // recomputes from the drag baseline — but NodeDragCompleted has already reported it,
                // putting a move the graph immediately reverses into the undo stream.
                if (_mode != InteractionMode.None)
                    return false;

                Nudge(
                    keyCode == VkLeft ? -1
                        : keyCode == VkRight ? 1
                        : 0,
                    keyCode == VkUp ? -1
                        : keyCode == VkDown ? 1
                        : 0,
                    shift
                );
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
        var selected = _selectedNodes.Where(n => n.Draggable).ToArray();

        // Same reason as BeginNodeDrag: a descendant of another moving node is already moved by that
        // node's cascade, and leaving it here would step it twice — and report a To at twice the
        // step in NodeDragCompleted, poisoning the undo stream the event exists to feed.
        var moving = selected.Where(n => !HasAncestorIn(n, selected)).ToArray();
        if (moving.Length == 0)
            return;

        float stepX,
            stepY;
        if (Options.Viewport.SnapToGrid && Options.Viewport.SnapGrid.Width > 0 && Options.Viewport.SnapGrid.Height > 0)
        {
            stepX = Options.Viewport.SnapGrid.Width;
            stepY = Options.Viewport.SnapGrid.Height;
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
        // A gesture only holds mouse capture, not keyboard focus, so Delete can land mid-drag.
        // Cancel it first — otherwise the eventual mouse-up would commit it against nodes this
        // call is about to remove: EndNodeDrag firing NodeDragCompleted, a connection release
        // naming a node no longer in the graph, EndResize reporting a detached node, or a marquee
        // committing a rectangle swept over the removed nodes.
        CancelActiveGesture();

        var nodes = _selectedNodes.Where(n => n.Deletable).ToArray();
        var edges = _selectedEdges.Where(e => e.Deletable).ToArray();
        var annotation = DeletableSelectedAnnotation;
        if (nodes.Length == 0 && edges.Length == 0 && annotation is null)
            return;

        var annotations = annotation is null ? System.Array.Empty<GraphAnnotation>() : new[] { annotation };
        var args = new GraphDeletionEventArgs(nodes, edges, annotations);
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

            // Removed inside the same selection batch so one delete still reports one
            // SelectionChanged.
            if (annotation is not null)
                Annotations.Remove(annotation);

            ClearSelection();
        }
        finally
        {
            EndSelectionBatch();
        }

        Deleted?.Invoke(this, new GraphDeletionEventArgs(nodes, edges, annotations));
    }

    /// <summary>
    /// Abandon whatever gesture is in flight, leaving the model exactly as it was at press. Panning
    /// is deliberately absent: a locked graph stays navigable, and no delete can strand a pan
    /// because it holds no reference to a node or edge.
    /// </summary>
    private void CancelActiveGesture()
    {
        StopAutoPan();
        switch (_mode)
        {
            case InteractionMode.DraggingNodes:
            case InteractionMode.PressPending:
                CancelNodeDrag();
                break;
            case InteractionMode.Connecting:
            case InteractionMode.ConnectPressPending:
                CancelConnection();
                break;
            case InteractionMode.Reconnecting:
                CancelReconnect();
                break;
            case InteractionMode.DraggingWaypoint:
                CancelWaypointDrag();
                break;
            case InteractionMode.Resizing:
                CancelResize();
                break;
            case InteractionMode.Marquee:
                CancelMarquee();
                break;
            case InteractionMode.AnnotationPressPending:
            case InteractionMode.DraggingAnnotation:
                CancelAnnotationDrag();
                break;
            case InteractionMode.ResizingAnnotation:
                CancelAnnotationResize();
                break;
            case InteractionMode.DrawingAnnotation:
                CancelDrawAnnotation();
                break;
        }
    }

    private static bool IsControlDown() => (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
}
