namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class NodeGraph
{
    /// <summary>What the pointer is currently doing. One state machine owns every drag.</summary>
    internal enum InteractionMode
    {
        None,
        Panning,
        PressPending,
        DraggingNodes,
        Marquee,
        Connecting,
        Reconnecting,
        Resizing,
        DraggingWaypoint,
        AnnotationPressPending,
        DraggingAnnotation,
        ResizingAnnotation,
        DrawingAnnotation,

        /// <summary>
        /// A connect affordance was pressed and the node selected, but the pointer has not yet left
        /// the click-tolerance rectangle. The mirror of <see cref="PressPending"/> for a connection:
        /// a plain click in the middle of a card must select it, not start and abandon an edge.
        /// </summary>
        ConnectPressPending,
    }

    private InteractionMode _mode = InteractionMode.None;

    private int _pressX;

    private int _pressY;

    private GraphViewport _panOrigin;

    /// <summary>The button that armed the current gesture. A second button going down mid-gesture
    /// is ignored by <see cref="OnMouseDown"/>; a mismatched button going up must not be able to
    /// commit or cancel a gesture it did not start.</summary>
    private MouseButton _gestureButton;

    internal InteractionMode CurrentModeForTests => _mode;

    /// <summary>Test seam: drive the wheel path without a live window to synthesise real wheel args.</summary>
    internal bool OnMouseWheelForTests(int delta, int x, int y) => HandleWheel(delta, x, y);

    private bool _pressClearedSelection;

    protected internal override void OnMouseDown(MouseButton button, int x, int y) =>
        PressCanvas(button, x, y, IsShiftDown(), IsControlDown(), IsSpaceDown());

    /// <summary>Test seam: headless callers have no real keyboard state to synthesise modifiers from.</summary>
    internal void OnMouseDownForTests(
        MouseButton button,
        int x,
        int y,
        bool shift = false,
        bool control = false,
        bool space = false
    ) => PressCanvas(button, x, y, shift, control, space);

    /// <summary>Test seams for the move and release halves of a gesture.</summary>
    internal void OnMouseMoveForTests(int x, int y) => OnMouseMove(x, y);

    internal void OnMouseUpForTests(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    internal void CancelActiveGestureForTests() => CancelActiveGesture();

    /// <summary>
    /// Ends the gesture in flight as Esc does, whatever holds the focus, but leaves an armed note draw and the selection
    /// alone, which Esc would disarm or clear; a pan is left alone by both. A host calls it before it changes the
    /// model under a live drag, such as an undo from a toolbar button or a menu, which Esc cannot reach while the
    /// canvas is unfocused. A gesture that has completed has already reset itself, so this never undoes a commit.
    /// </summary>
    public void CancelGesture() => CancelActiveGesture();

    /// <summary>Every capture this graph takes is its own, so a foreign capture loss means the pointer-up that would
    /// finish the gesture is never coming. A gesture's own release never reaches here. Unlike a lock or a delete, a
    /// loss ends a pan too: with no release coming, plain movement would keep panning.</summary>
    protected internal override void OnMouseCaptureLost()
    {
        CancelActiveGesture();
        AbandonPan();
        base.OnMouseCaptureLost();
    }

    /// <summary>
    /// Raised when a node is double-clicked. The canvas has no opinion on what "open" means — a
    /// consumer might rename in place, show an inspector, or drill into a sub-graph — so it reports
    /// the gesture rather than acting on it.
    /// </summary>
    public event EventHandler<GraphNodeEventArgs>? NodeActivated;

    /// <summary>
    /// Raised when an edge that is not label-editable is double-clicked — the mirror of
    /// <see cref="NodeActivated"/>. An editable edge opens the inline label editor instead, so a
    /// consumer picks between the two by setting <see cref="GraphEdge.LabelEditable"/>.
    /// </summary>
    public event EventHandler<GraphEdgeEventArgs>? EdgeActivated;

    /// <summary>
    /// Raised on a right-click anywhere on the canvas — a right press released inside the click
    /// tolerance; a right drag pans instead — carrying the graph-space point of the press and
    /// whatever was under it. The canvas shows no menu of its own: what belongs on one is the
    /// consumer's question, and a graph editor's answer differs from a read-only viewer's.
    /// </summary>
    public event EventHandler<GraphContextEventArgs>? ContextRequested;

    /// <summary>
    /// Asked first about every left press that would select, drag or marquee, with the node under the pointer or null:
    /// on a node the press arrives through the node's host and never reaches an <see cref="OnMouseDown"/> override, so
    /// a consumer running its own click-to-pick step (choosing the far end of a connection from a menu, say) cannot
    /// see it any other way. Returning true consumes the press: nothing is selected and no gesture starts. Not asked
    /// for right or middle presses, on a locked graph, under Space, or while an annotation draw is armed.
    /// </summary>
    public Func<GraphNode?, bool>? LeftPressIntercept { get; set; }

    /// <summary>
    /// A double-click reaches here only when it misses every host's own rectangle — most often
    /// blank canvas, but also an outside caption, which paints past its host's bounds. On a
    /// waypoint grip it removes the waypoint; on a labelled node's caption or an editable edge it
    /// opens the label editor. A node claims the point only when it can act on it: routing keeps
    /// anchoring to the plain footprint rather than an outside caption's strip, so an edge can
    /// legitimately pass under that strip, and a click there must still reach the edge whenever
    /// the node underneath is not itself label-editable.
    /// </summary>
    protected internal override void OnMouseDoubleClick(MouseButton button, int x, int y)
    {
        if (Options.Interaction.Interactive && button == MouseButton.Left && RemoveWaypointAt(x, y))
            return;

        if (Options.Interaction.Interactive && button == MouseButton.Left)
        {
            var node = NodeAt(x, y);
            if (node is { LabelEditable: true })
            {
                BeginLabelEdit(node);
                return;
            }

            // Both entry points must agree, because which one runs is not a property of the gesture:
            // OnHostPressed captures to the GRAPH, and the router resolves a double-click as
            // `_capturedControl ?? HitTest(...)`, so a card that has been pressed sends its
            // double-click here and never to its host. Only the BODY activates, though — NodeAt also
            // answers over an outside caption, and an edge running under one belongs to the edge.
            if (node is not null && InsideNode(node, ScreenToGraph(x, y)))
            {
                // The press Win32 delivers before this one armed a node drag and took capture. End
                // it exactly as OpenLabelEditor does, or a consumer that opens a modal dialog here
                // never sees the matching mouse-up and the node follows the pointer once it closes.
                CancelActiveGesture();
                NodeActivated?.Invoke(this, new GraphNodeEventArgs(node));
                return;
            }

            if (EdgeAt(x, y) is { } edge)
            {
                if (edge.LabelEditable)
                {
                    BeginLabelEdit(edge);
                }
                else
                {
                    // As for a node above: the press before this one may have armed a gesture (a reconnect on a grip) and
                    // taken capture, and a consumer opening a modal dialog here would never see its mouse-up.
                    CancelActiveGesture();
                    EdgeActivated?.Invoke(this, new GraphEdgeEventArgs(edge));
                }

                return;
            }

            // Last, matching the press order: an annotation is painted behind everything, so a node
            // or an edge over it wins the point first. Same target a press takes — border or caption
            // band, or the body of one already selected — so the thing a click selects is the thing
            // a double-click opens.
            var annotation = AnnotationAt(x, y) is { Selectable: true } bordered ? bordered : SelectedAnnotationBodyAt(x, y);
            if (annotation is not null)
            {
                CancelActiveGesture();
                AnnotationActivated?.Invoke(this, new GraphAnnotationEventArgs(annotation));
                return;
            }
        }

        base.OnMouseDoubleClick(button, x, y);
    }

    internal void OnMouseDoubleClickForTests(MouseButton button, int x, int y) => OnMouseDoubleClick(button, x, y);

    internal void OnHostDoubleClickedForTests(GraphNodeHost host, MouseButton button, int hostX, int hostY) =>
        OnHostDoubleClicked(host, button, hostX, hostY);

    internal void OnHostDoubleClicked(GraphNodeHost host, MouseButton button, int hostX, int hostY)
    {
        if (button != MouseButton.Left)
            return;

        // A waypoint sitting over the node is removed the way it would be over blank canvas.
        if (Options.Interaction.Interactive && RemoveWaypointAt(host.X + hostX, host.Y + hostY))
            return;

        // The press that preceded this double-click may have grabbed a connection handle or a
        // resize grip; renaming from there would hijack a gesture the user aimed at something
        // else. A Ctrl press toggled membership and is a selection gesture, not a rename.
        if (
            Options.Interaction.Interactive
            && host.Node.LabelEditable
            && _mode is not (InteractionMode.Connecting or InteractionMode.Resizing)
            && !IsControlDown()
        )
        {
            BeginLabelEdit(host.Node);
            return;
        }

        // Same reason the canvas path cancels: the preceding press armed a gesture and took capture,
        // and a consumer that opens a modal dialog from here never sees the matching mouse-up.
        CancelActiveGesture();
        NodeActivated?.Invoke(this, new GraphNodeEventArgs(host.Node));
    }

    /// <summary>
    /// Resolve what a context request landed on, in the precedence the rest of the control uses:
    /// a node claims the point before an edge does.
    /// </summary>
    private void RaiseContextRequested(int screenX, int screenY)
    {
        if (ContextRequested is null && Options.Interaction.CanvasContextMenu is null)
            return;

        var node = NodeAt(screenX, screenY);
        var edge = node is null ? EdgeAt(screenX, screenY) : null;
        var args = new GraphContextEventArgs(ScreenToGraph(screenX, screenY), node, edge);

        ContextRequested?.Invoke(this, args);

        var menu = Options.Interaction.CanvasContextMenu?.Invoke(args);
        if (menu is not { Items.Count: > 0 })
            return;

        Core.NativeMethods.GetCursorPos(out var cursor);
        if ((OwnerWindow ?? FindOwnerWindow())?.Handle is { } host && host != IntPtr.Zero)
            menu.Show(host, cursor.X, cursor.Y, this);
    }

    private void PressCanvas(MouseButton button, int x, int y, bool shift, bool control, bool space)
    {
        // A gesture already in progress owns the pointer. Without this guard, a second button
        // going down mid-drag (e.g. a middle-button tap during a left-button node drag, which
        // still reaches us because the drag holds capture) would hijack the state machine into
        // Panning and strand whatever gesture was already running.
        if (_mode != InteractionMode.None)
            return;

        if (button is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right))
            return;

        if (_drawAnnotationArmed && button == MouseButton.Left)
        {
            BeginAnnotationDraw(x, y);
            return;
        }

        // A pan press touches nothing under the pointer: no reconnect, grip, handle, edge or
        // annotation check. Right and middle always pan; left pans under Space or on a locked
        // graph. Space is a deliberate "just pan", so it never arms click-to-clear.
        if (WantsPan(button, space))
        {
            _pressClearedSelection = false;
            BeginPan(button, x, y);
            return;
        }

        if (button == MouseButton.Left && LeftPressIntercept is { } intercept && intercept(NodeAt(x, y)))
            return;

        _pressX = x;
        _pressY = y;
        _panOrigin = Viewport;
        _gestureButton = button;

        // Checked before HandleAt: an edge endpoint sits at the same point as its node's connection
        // handle, so without this ordering a drag on an edge end would always be swallowed by the
        // handle check below and start a fresh connection instead of repointing the edge.
        if (
            Options.Interaction.Interactive
            && button == MouseButton.Left
            && ReconnectTargetAt(x, y, shift || control) is { } detach
        )
        {
            BeginReconnect(detach.Edge, detach.AtEnd, x, y);
            return;
        }

        // Grips sit on the same selected edges the reconnect check just claimed the ends of, and
        // must win over EdgeAt: a press on a grip is an edit, not a reselect. A modifier means the
        // press is about selection (Ctrl toggles, Shift marquees), so it falls through untouched.
        if (
            Options.Interaction.Interactive
            && button == MouseButton.Left
            && !shift
            && !control
            && WaypointGripAt(x, y) is { } grip
        )
        {
            BeginWaypointDrag(grip.Edge, grip.Index, grip.IsMidpoint, x, y);
            return;
        }

        if (Options.Interaction.Interactive && button == MouseButton.Left && HandleAt(x, y) is { } handleHit)
        {
            BeginConnection(handleHit.Node, handleHit.Handle, x, y);
            return;
        }

        if (Options.Interaction.Interactive && button == MouseButton.Left && ResizeHandleAt(x, y) is { } resizeHit)
        {
            BeginResize(resizeHit.Node, resizeHit.Handle, x, y);
            return;
        }

        if (Options.Interaction.Interactive && button == MouseButton.Left && EdgeAt(x, y) is { } edge)
        {
            SelectEdge(edge, additive: control);
            _mode = InteractionMode.None;
            return;
        }

        // A caption placed outside its box paints past its host, so a press on it arrives here
        // rather than at the host. NodeAt already resolves it — hover and the context menu have used
        // the visual bounds since outside labels landed — and a name you can hover, right-click and
        // double-click but not click to select reads as a bug. After the edge branch for the reason
        // the double-click path gives: routing anchors to the plain footprint, so an edge can
        // legitimately pass under a caption strip and must keep the point.
        //
        // Selects only. Arming a move would hand the drag machinery a press point outside the host,
        // where its own grip and handle geometry is not defined.
        if (
            Options.Interaction.Interactive
            && button == MouseButton.Left
            && !shift
            && NodeAt(x, y) is { Selectable: true } captioned
        )
        {
            SelectNode(captioned, additive: control);
            _mode = InteractionMode.None;
            return;
        }

        // A corner grip of the selected annotation. After the edge branch, like the body press
        // below: an edge drawn across a corner still wins.
        if (
            Options.Interaction.Interactive
            && button == MouseButton.Left
            && !shift
            && !control
            && AnnotationHandleAt(x, y) is { } annotationGrip
        )
        {
            BeginAnnotationResize(annotationGrip.Annotation, annotationGrip.Handle, x, y);
            return;
        }

        // After the edge branch: an annotation is painted behind everything, so everything painted
        // over it wins the point. A plain press selects and arms a move; a modified press only
        // selects, because Shift and Ctrl are about the selection, not about moving.
        if (Options.Interaction.Interactive && button == MouseButton.Left && !shift && !control)
        {
            var annotation = AnnotationAt(x, y) is { Selectable: true } bordered ? bordered : SelectedAnnotationBodyAt(x, y);
            if (annotation is not null)
            {
                PressAnnotation(annotation, x, y);
                return;
            }
        }
        else if (
            Options.Interaction.Interactive
            && button == MouseButton.Left
            && AnnotationAt(x, y) is { Selectable: true } modifiedAnnotation
        )
        {
            SelectAnnotation(modifiedAnnotation);
            _mode = InteractionMode.None;
            return;
        }

        // Blank canvas with the left button. Pan mode pans unless Shift asks for a marquee; a
        // plain click then clears on release, while a Ctrl-click means "modify the selection" and
        // never "replace it with nothing". Marquee mode marquees: Shift adds, Ctrl toggles, and
        // Shift wins when both are down.
        if (Options.Interaction.CanvasDragMode == CanvasDragMode.Pan && !shift)
        {
            _pressClearedSelection = !control;
            BeginPan(button, x, y);
            return;
        }

        BeginMarquee(x, y, additive: shift, toggle: control && !shift);
    }

    internal void OnHostPressed(GraphNodeHost host, MouseButton button, int hostX, int hostY) =>
        PressHost(host, button, hostX, hostY, IsControlDown(), IsSpaceDown(), IsShiftDown());

    /// <summary>Test seam: headless callers have no real keyboard state to synthesise modifiers from.</summary>
    internal void OnHostPressedForTests(
        GraphNodeHost host,
        MouseButton button,
        int hostX,
        int hostY,
        bool control = false,
        bool space = false,
        bool shift = false
    ) => PressHost(host, button, hostX, hostY, control, space, shift);

    private void PressHost(GraphNodeHost host, MouseButton button, int hostX, int hostY, bool control, bool space, bool shift)
    {
        if (button is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right))
            return;

        int screenX = host.X + hostX;
        int screenY = host.Y + hostY;

        // Claimed as a pan here, before the focus claim below: InputRouter's own rule is that a
        // middle press must not steal keyboard focus, and a middle-drag pan starting over blank
        // canvas takes none. A right press is a pan too now, with the menu decided at release.
        // Ctrl + left on a node stays the membership toggle below, so only Space pans from a host.
        if (button != MouseButton.Left || space)
        {
            BeginPan(button, screenX, screenY);
            return;
        }

        // GraphNodeHost is deliberately not Focusable — it hosts real controls (a TextBox, a
        // Button) that must keep their own focus — so InputRouter's normal "focus the mouse-down
        // target" path never lands on the graph here. Claim focus explicitly instead.
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: false);

        // Locked graphs stay navigable (middle-drag pan above still works) but must not connect,
        // select or arm a drag — those all change the model or the selection.
        if (!Options.Interaction.Interactive)
            return;

        // An armed draw claims the press wherever it lands: arming is an explicit intent, and a
        // note is most often drawn over the nodes it groups.
        if (_drawAnnotationArmed)
        {
            BeginAnnotationDraw(screenX, screenY);
            return;
        }

        if (LeftPressIntercept is { } intercept && intercept(host.Node))
            return;

        // Ordered ahead of HandleAt for the same reason the canvas path orders it first: an edge
        // endpoint sits exactly on its node's handle, and the inner half of that hit disc lies
        // inside the host, so those presses arrive here. Without this the outer half of an endpoint
        // reconnected while the inner half started a brand-new edge from the same pixel-neighbourhood.
        if (ReconnectTargetAt(screenX, screenY, shift || control) is { } detach)
        {
            BeginReconnect(detach.Edge, detach.AtEnd, screenX, screenY);
            return;
        }

        // A handle's in-bounds half sits inside the host's own bounds, so a press there arrives
        // here rather than at the canvas. Without this check, grabbing the inner half of a handle
        // would start a node drag instead of a connection.
        if (HandleAt(screenX, screenY) is { } handleHit)
        {
            BeginConnection(handleHit.Node, handleHit.Handle, screenX, screenY);
            return;
        }

        // A grip's inner half sits inside the host's own bounds too, for the same reason the
        // connection handle check above does — grabbing it here must start a resize, not a drag.
        if (ResizeHandleAt(screenX, screenY) is { } resizeHit)
        {
            BeginResize(resizeHit.Node, resizeHit.Handle, screenX, screenY);
            return;
        }

        // A waypoint dragged over a node is still the user's waypoint: it must stay grabbable from
        // the host, or it could never be moved off again.
        if (!control && WaypointGripAt(screenX, screenY) is { } waypointGrip)
        {
            BeginWaypointDrag(waypointGrip.Edge, waypointGrip.Index, waypointGrip.IsMidpoint, screenX, screenY);
            return;
        }

        // Between the waypoint grips and the Ctrl toggle on purpose. Ahead of it: the resize grips
        // sit on the perimeter and so inside the hover band, and a waypoint dragged over a node has
        // to stay grabbable. Behind it: Ctrl+click is about the selection, and a disc covering a
        // third of the node would otherwise swallow every deselection.
        if (!control && ConnectAffordanceAt(host.Node, screenX, screenY) is { } connectGrip)
        {
            if (!host.Node.Selected)
                SelectNode(host.Node);

            // Arm rather than connect, for the same reason the body press below arms rather than
            // drags: a plain click in the middle of a card must leave the node selected and the
            // graph unchanged, not start an edge that the release then silently throws away.
            _connectionSourceNode = host.Node;
            _connectionSourceHandle = connectGrip;
            _connectionSnap = null;
            _connectionFreeEnd = ScreenToGraph(screenX, screenY);
            _gestureButton = button;
            _pressX = screenX;
            _pressY = screenY;
            _mode = InteractionMode.ConnectPressPending;
            CaptureMouse();
            return;
        }

        // Ctrl+click toggles membership and must never start a drag — a toggle that also armed
        // a drag would move the very node the user is trying to deselect.
        if (control)
        {
            SelectNode(host.Node, additive: true);
            return;
        }

        if (!host.Node.Selected)
            SelectNode(host.Node);

        // Selection is immediate, the drag is not: arm it and wait for the pointer to leave the
        // click-tolerance rectangle. Starting the drag here instead would let the hand-shake of a
        // plain click nudge the node by a pixel and report it as a move.
        _gestureButton = button;
        _pressX = screenX;
        _pressY = screenY;
        _pendingDragNode = host.Node;
        _mode = InteractionMode.PressPending;
        CaptureMouse();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        // Hover only tracks an idle pointer; during a gesture the pointer means something else.
        if (_mode == InteractionMode.None)
            UpdateHover(x, y);

        TrackAutoPan(x, y);

        if (_mode is InteractionMode.Connecting or InteractionMode.Reconnecting)
        {
            UpdateConnection(x, y);
            return;
        }

        if (_mode == InteractionMode.PressPending)
        {
            if (!ExceedsDragThreshold(x, y) || !PromoteToNodeDrag())
                return;

            // Apply this same move rather than waiting for the next one, so the node starts
            // following the pointer on the very message that crossed the threshold — and let the
            // auto-pan see the promoted mode on that same message.
            UpdateNodeDrag(x, y);
            TrackAutoPan(x, y);
            return;
        }

        if (_mode == InteractionMode.ConnectPressPending)
        {
            if (!ExceedsDragThreshold(x, y))
                return;

            // The press only holds a reference: a SelectionChanged handler may have removed the node
            // in the meantime, the same hazard PromoteToNodeDrag guards against.
            if (_connectionSourceNode is not { } armed || !IsStillInGraph(armed))
            {
                ResetConnectionState();
                return;
            }

            _mode = InteractionMode.Connecting;

            // Apply this same move rather than waiting for the next one, so the pending line follows
            // the pointer from the very message that crossed the threshold — and let the auto-pan
            // see the promoted mode on that same message.
            UpdateConnection(x, y);
            TrackAutoPan(x, y);
            return;
        }

        if (_mode == InteractionMode.DraggingNodes)
        {
            UpdateNodeDrag(x, y);
            return;
        }

        if (_mode == InteractionMode.AnnotationPressPending)
        {
            if (!ExceedsDragThreshold(x, y))
                return;

            // The press only holds a reference: a SelectionChanged handler may have removed or
            // replaced the annotation in the meantime, the same hazard PromoteToNodeDrag guards.
            if (_annotation is not { } pending || !IsStillInGraph(pending))
            {
                ResetAnnotationGesture();
                return;
            }

            BeginAnnotationDrag();
            UpdateAnnotationDrag(x, y);
            return;
        }

        if (_mode == InteractionMode.DraggingAnnotation)
        {
            UpdateAnnotationDrag(x, y);
            return;
        }

        if (_mode == InteractionMode.ResizingAnnotation)
        {
            UpdateAnnotationResize(x, y);
            return;
        }

        if (_mode == InteractionMode.DrawingAnnotation)
        {
            UpdateAnnotationDraw(x, y);
            TrackAutoPan(x, y);
            return;
        }

        if (_mode == InteractionMode.DraggingWaypoint)
        {
            UpdateWaypointDrag(x, y);
            TrackAutoPan(x, y);
            return;
        }

        if (_mode == InteractionMode.Resizing)
        {
            UpdateResize(x, y);
            return;
        }

        if (_mode == InteractionMode.Marquee)
        {
            UpdateMarquee(x, y);
            TrackAutoPan(x, y);
            return;
        }

        if (_mode != InteractionMode.Panning)
            return;

        _panMoved |= ExceedsDragThreshold(x, y);
        SetViewport(_panOrigin with { X = _panOrigin.X + (x - _pressX), Y = _panOrigin.Y + (y - _pressY) });
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        // A stray release of another button mid-gesture must not stall the auto-pan any more than
        // it ends the gesture below.
        if (_mode == InteractionMode.None || button == _gestureButton)
            StopAutoPan();

        if (_mode == InteractionMode.Connecting)
        {
            // Only the button that armed the connection may commit it — a right-button release
            // landing here mid-left-drag (capture routes every button's up event to us) must not
            // silently end the gesture. The armed button is still down, so the drag continues.
            if (button != _gestureButton)
                return;

            UpdateConnection(x, y);
            CompleteConnection();
            return;
        }

        if (_mode == InteractionMode.Reconnecting)
        {
            // Same guard as Connecting above: only the button that armed the reconnect may commit it.
            if (button != _gestureButton)
                return;

            // A reach makes the last move's snap outlive the pointer leaving it, so the release point decides, as it
            // does for a fresh connection above. Without a reach the old behaviour stands.
            if (Options.Interaction.ReconnectDropRadius > 0f)
                UpdateConnection(x, y);
            CompleteReconnect();
            return;
        }

        if (_mode == InteractionMode.DraggingWaypoint)
        {
            if (button != _gestureButton)
                return;

            CompleteWaypointDrag();
            return;
        }

        if (_mode == InteractionMode.PressPending)
        {
            // Released inside the tolerance rectangle, so this was a click. The node was already
            // selected on the way down and nothing moved, so there is nothing to report.
            if (button != _gestureButton)
                return;

            _pendingDragNode = null;
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            return;
        }

        if (_mode == InteractionMode.ConnectPressPending)
        {
            if (button != _gestureButton)
                return;

            // Released inside the tolerance rectangle: a click, not a connection. The node was
            // already selected on the way down, so there is nothing further to report.
            ResetConnectionState();
            return;
        }

        if (_mode is InteractionMode.AnnotationPressPending or InteractionMode.DraggingAnnotation)
        {
            if (button != _gestureButton)
                return;

            if (_mode == InteractionMode.AnnotationPressPending)
                ResetAnnotationGesture();
            else
                EndAnnotationDrag();
            return;
        }

        if (_mode == InteractionMode.ResizingAnnotation)
        {
            if (button != _gestureButton)
                return;

            EndAnnotationResize();
            return;
        }

        if (_mode == InteractionMode.DrawingAnnotation)
        {
            if (button != _gestureButton)
                return;

            EndAnnotationDraw(x, y);
            return;
        }

        if (_mode == InteractionMode.DraggingNodes)
        {
            // Only the button that armed the drag may commit it — a right-button release landing
            // here mid-left-drag (capture routes every button's up event to us) must not end the
            // gesture early. The armed button is still down, so the drag simply continues.
            if (button != _gestureButton)
                return;

            // Teardown before the event, matching CompleteConnection and CompleteReconnect: a
            // handler that throws would otherwise leave the mode stuck and the capture held, and
            // one that re-enters the graph would observe a gesture that has already ended.
            _mode = InteractionMode.None;
            RestoreCursor();
            ReleaseMouseCapture();
            EndNodeDrag();
            return;
        }

        if (_mode == InteractionMode.Resizing)
        {
            // Only the button that armed the resize may commit it — same reasoning as the node
            // drag guard just above.
            if (button != _gestureButton)
                return;

            _mode = InteractionMode.None;
            RestoreCursor();
            ReleaseMouseCapture();
            EndResize();
            return;
        }

        if (_mode == InteractionMode.Marquee)
        {
            if (button != _gestureButton)
                return;

            _mode = InteractionMode.None;
            RestoreCursor();
            ReleaseMouseCapture();
            CommitMarquee();
            return;
        }

        if (_mode == InteractionMode.Panning)
        {
            if (button != _gestureButton)
                return;

            EndPan(button, x, y);
        }
    }

    /// <summary>
    /// Hover chrome for this canvas spans its whole subtree — the node hosts and the overlay's
    /// toolbars — but the router hovers one deepest control, so it reports the canvas as left the
    /// moment the pointer moves onto any of them. Clearing hover there would dispose a hover-shown
    /// toolbar exactly as the user reaches for it, the trap Spec 2 §7.4 exists to avoid. Only a
    /// pointer heading outside this subtree has really left.
    /// </summary>
    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (HoverMovedWithinSubtree())
            return;

        ClearHover();
    }

    /// <summary>
    /// Moves over a node arrive at its host, so the canvas learns about them only by forwarding.
    /// Hover still means an idle pointer: during a gesture the pointer means something else.
    /// </summary>
    internal void OnHostHovered(GraphNodeHost host, int hostX, int hostY)
    {
        if (_mode == InteractionMode.None)
            UpdateHover(host.X + hostX, host.Y + hostY);
        else
            TrackAutoPan(host.X + hostX, host.Y + hostY);
    }

    /// <summary>
    /// The host counterpart of <see cref="OnMouseLeave"/>. When the pointer moves off a node the
    /// router leaves the host rather than the canvas, so without this the node would stay hovered
    /// after the pointer had gone somewhere else entirely.
    /// </summary>
    internal void OnHostUnhovered()
    {
        if (!HoverMovedWithinSubtree())
            ClearHover();
    }

    /// <summary>
    /// Cancel an in-flight gesture whose subject has left the graph. Removal reaches the model
    /// through several paths — direct, cascade, replace — and an application refreshing itself from
    /// async data while the user is mid-drag is ordinary. Only the press-pending promotion checked
    /// for this, so every other gesture went on mutating a detached object and then reported
    /// success: a drag completing against nodes no longer in the graph, poisoning the very undo
    /// stream the event exists to feed; a connection release manufacturing a dangling edge naming a
    /// node the application had just deleted; a reconnect repointing an edge that is gone.
    /// Cancelling restores the press-time state, which is the only account of the gesture still true.
    /// </summary>
    private void PruneGesture()
    {
        bool stale = _mode switch
        {
            InteractionMode.PressPending => _pendingDragNode is { } pending && !IsStillInGraph(pending),
            InteractionMode.DraggingNodes => _draggingNodes.Any(node => !IsStillInGraph(node)),
            InteractionMode.Resizing => _resizeNode is { } resizing && !IsStillInGraph(resizing),
            InteractionMode.Connecting => _connectionSourceNode is { } source && !IsStillInGraph(source),
            InteractionMode.ConnectPressPending => _connectionSourceNode is { } armed && !IsStillInGraph(armed),
            InteractionMode.Reconnecting => _reconnectingEdge is { } edge && !IsStillInGraph(edge),
            InteractionMode.DraggingWaypoint => _waypointEdge is { } waypointEdge && !IsStillInGraph(waypointEdge),
            InteractionMode.AnnotationPressPending or InteractionMode.DraggingAnnotation or InteractionMode.ResizingAnnotation =>
                _annotation is { } a && !IsStillInGraph(a),
            _ => false,
        };

        if (stale)
            CancelActiveGesture();

        PruneLabelEditor();
    }

    /// <summary>
    /// Reference equality against the by-id lookup, the same test the selection and hover prunes
    /// use: it tells a removed object apart from one merely replaced by a new instance under the
    /// same id, and both leave the gesture holding something detached.
    /// </summary>
    private bool IsStillInGraph(GraphNode node) => ReferenceEquals(Nodes[node.Id], node);

    private bool IsStillInGraph(GraphEdge edge) => ReferenceEquals(Edges[edge.Id], edge);

    /// <summary>
    /// Whether the control hover is moving to is this canvas or something nested inside it. Valid
    /// only while a leave callback is running, which is the only place it is asked.
    /// </summary>
    private bool HoverMovedWithinSubtree()
    {
        var incoming = (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.IncomingHoverTarget;
        for (Control? control = incoming; control is not null; control = control.Parent)
            if (ReferenceEquals(control, this))
                return true;

        return false;
    }

    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        var (localX, localY) = Core.CoordinateMapper.FromWindow(this, e.X, e.Y);
        return HandleWheel(e.Delta, (int)localX, (int)localY);
    }

    private bool HandleWheel(int delta, int x, int y)
    {
        if (delta == 0)
            return false;

        // A mid-marquee zoom moves the graph content under the screen-space anchor, so the
        // anchor must be converted to graph space BEFORE the viewport changes and restored
        // after — otherwise the rectangle silently covers different content than the user
        // swept out.
        GraphPoint marqueeAnchor = default;
        if (_mode == InteractionMode.Marquee)
            marqueeAnchor = ScreenToGraph(_marqueeStartX, _marqueeStartY);

        // The draw sweeps from the press point, which is screen-space like the marquee's start.
        GraphPoint drawAnchor = default;
        if (_mode == InteractionMode.DrawingAnnotation)
            drawAnchor = ScreenToGraph(_pressX, _pressY);

        // One notch is 120; scale multiplicatively so zooming is symmetric in and out.
        var before = Viewport;
        float factor = MathF.Pow(1.0015f, delta);
        ZoomAt(x, y, Viewport.Zoom * factor);

        // Pinned at MinZoom or MaxZoom, ZoomAt is an exact no-op. Report the notch as unconsumed so
        // it bubbles — a canvas parked in a scrolling page must not swallow the wheel forever once
        // the user reaches a zoom limit. Nothing below needs re-baselining either: nothing moved.
        if (Viewport == before)
            return false;

        // Wheel events reach here by hit test, not by capture, so they land mid-pan too. The
        // invariant OnMouseMove relies on is that _panOrigin plus the delta from _pressX/_pressY
        // to the current pointer always describes the intended viewport — a wheel changes the
        // viewport out from under that invariant, so both halves must be re-baselined together.
        if (_mode == InteractionMode.Panning)
        {
            _panOrigin = Viewport;
            _pressX = x;
            _pressY = y;
        }

        // Same invariant for a node drag: the accumulated screen delta from _dragStartX/Y is
        // divided by the CURRENT zoom, so a mid-drag zoom would reinterpret the whole delta at
        // the new scale and teleport the nodes. Restart the measurement from the wheel point
        // against the nodes' current positions — touching only the measurement baseline, never
        // _dragOrigins: cancel and NodeDragCompleted.From must keep reporting press time.
        if (_mode == InteractionMode.DraggingNodes)
        {
            _dragStartX = x;
            _dragStartY = y;
            for (int i = 0; i < _draggingNodes.Count; i++)
                _dragBaseline[i] = new GraphPoint(_draggingNodes[i].X, _draggingNodes[i].Y);
        }

        // The pending line's free end is graph-space, so after a zoom it sits on the wrong screen
        // point until the next move recomputes it. Cosmetic and self-healing, but the neighbouring
        // modes each get an explicit re-baseline and this one was simply missed.
        if (_mode is InteractionMode.Connecting or InteractionMode.Reconnecting)
            UpdateConnection(x, y);

        if (_mode == InteractionMode.Marquee)
        {
            var anchor = GraphToScreen(marqueeAnchor.X, marqueeAnchor.Y);
            _marqueeStartX = (int)MathF.Round(anchor.X);
            _marqueeStartY = (int)MathF.Round(anchor.Y);
        }

        // A resize divides its accumulated screen delta by the current zoom just as a drag does, so
        // it needs the same treatment and for the same reason: without it the whole delta is
        // reinterpreted at the new scale and the grabbed edge jumps. Only the measurement baseline
        // moves — the press-time origins still have to report From and restore on cancel.
        if (_mode == InteractionMode.Resizing && _resizeNode is { } resizing)
        {
            _resizeStartX = x;
            _resizeStartY = y;
            _resizeBaseX = resizing.X;
            _resizeBaseY = resizing.Y;
            _resizeBaseWidth = resizing.EffectiveWidth;
            _resizeBaseHeight = resizing.EffectiveHeight;
        }

        if (_mode is InteractionMode.DraggingAnnotation or InteractionMode.ResizingAnnotation)
            RebaselineAnnotationGesture(x, y);

        if (_mode == InteractionMode.DrawingAnnotation)
        {
            var anchor = GraphToScreen(drawAnchor.X, drawAnchor.Y);
            _pressX = (int)MathF.Round(anchor.X);
            _pressY = (int)MathF.Round(anchor.Y);
        }

        return true;
    }

    /// <summary>
    /// Direct key-state read rather than a synthesised modifier flag: headless callers (tests) never
    /// have a real keyboard state to synthesise, so they pass the modifiers explicitly through
    /// <c>OnMouseDownForTests</c> instead of going through this check.
    /// </summary>
    private static bool IsShiftDown() => InputState.IsKeyDown(0x10);
}
