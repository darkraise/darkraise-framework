namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Hosts one <see cref="GraphNode"/>'s content. Its own bounds are the node's screen rectangle,
/// rounded once; its children are always arranged at the node's logical size and scaled to the
/// viewport zoom by <see cref="GetChildRenderTransform"/>, so zooming never re-lays-out content.
/// </summary>
internal sealed class GraphNodeHost : ContainerControl
{
    internal GraphNodeHost(GraphNode node)
    {
        Node = node;
        UsesBoxModel = true;
        IsVisualNode = true;
    }

    internal GraphNode Node { get; }

    internal int HandlePaintCountForTests { get; private set; }

    internal int ResizeHandlePaintCountForTests { get; private set; }

    internal int CenterGripPaintCountForTests { get; private set; }

    internal int CaptionPaintCountForTests { get; private set; }

    /// <summary>
    /// Render-time visibility, separate from <see cref="Control.Visible"/>. An off-screen graph
    /// node stays logically visible (so graph ownership, selection and hit-testing remain correct)
    /// but the renderer can skip submitting its complete visual subtree until it intersects the
    /// canvas again.
    /// </summary>
    internal bool IsInViewport { get; private set; } = true;

    /// <summary>
    /// Whether this node is drawn big enough for its content to be worth painting. Below the
    /// graph's detail floor the host paints its own box - background, border, shape - and the
    /// renderer skips the subtree inside it, so a card too small to read renders as its bare
    /// silhouette rather than as a smear of unreadable label. Render-time only, like
    /// <see cref="IsInViewport"/>: the content stays laid out, hit-testable and selectable.
    /// </summary>
    internal bool IsDetailVisible { get; private set; } = true;

    /// <summary>
    /// Publish a change in detail level to content that can draw at two of them. Only on a change:
    /// a pan moves every host every frame, and the content redraws itself, so telling it the same
    /// thing again each time would invalidate the whole graph on every mouse move.
    /// </summary>
    private void SetDetailVisible(bool visible)
    {
        if (IsDetailVisible == visible)
            return;
        IsDetailVisible = visible;
        foreach (var child in Children)
            if (child is IGraphNodeDetail detailed)
                detailed.SetDetailVisible(visible);
    }

    private float _zoom = 1f;

    private float _logicalWidth;

    private float _logicalHeight;

    internal override ChildRenderTransform? GetChildRenderTransform() => new(_zoom, _zoom, 0f, 0f);

    internal void InvalidateBoxStyleForSelection() => InvalidateBoxStyle(animate: false, StateChangeKind.Toggle);

    protected internal override void OnMouseDown(MouseButton button, int x, int y) =>
        (Parent as NodeGraph)?.OnHostPressed(this, button, x, y);

    /// <summary>
    /// A host is a hit-test target in its own right, so the router delivers every move over a node
    /// here and never to the canvas. Forward them the way presses are forwarded — otherwise the
    /// canvas only ever sees moves over blank space and no node could report itself hovered.
    /// </summary>
    protected internal override void OnMouseMove(int x, int y) => (Parent as NodeGraph)?.OnHostHovered(this, x, y);

    /// <summary>Double-clicks land on the host as presses do, and mean "open this node".</summary>
    protected internal override void OnMouseDoubleClick(MouseButton button, int x, int y) =>
        (Parent as NodeGraph)?.OnHostDoubleClicked(this, button, x, y);

    /// <summary>Leaving a node is reported to the host, not the canvas, so pass it along too.</summary>
    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        (Parent as NodeGraph)?.OnHostUnhovered();
    }

    /// <summary>Recompute this host's screen rectangle from the model. Rounds exactly once.</summary>
    internal void SyncBounds(NodeGraph graph)
    {
        _zoom = graph.Viewport.Zoom;
        float previousWidth = _logicalWidth;
        float previousHeight = _logicalHeight;
        _logicalWidth = Node.EffectiveWidth;
        _logicalHeight = Node.EffectiveHeight;

        // Content is added before its logical size is known, so it would otherwise stay
        // arranged at 0 x 0 forever in production.
        if (_logicalWidth != previousWidth || _logicalHeight != previousHeight)
            PerformLayout();

        var origin = graph.GraphToScreen(Node.X, Node.Y);
        int x = (int)MathF.Round(origin.X);
        int y = (int)MathF.Round(origin.Y);
        int width = (int)MathF.Round(_logicalWidth * _zoom);
        int height = (int)MathF.Round(_logicalHeight * _zoom);

        // A pan/zoom moves every host. Going through four public geometry setters per host made
        // each mouse move enqueue thousands of redundant host invalidations on large graphs; the
        // graph invalidates once after the batch instead. Content still lays out above whenever its
        // logical (rather than screen) size changes.
        SetVisualBoundsSilently(x, y, width, height);

        // Culled on the rectangle the user can SEE, not the one layout reserves: an outside caption
        // paints past its host, so a node whose box has just left the canvas is often still showing
        // its name. The two rectangles are the same for every node without one, so this costs
        // nothing where there is nothing extra to keep.
        var visual = graph.VisualBounds(Node);
        var visualOrigin = graph.GraphToScreen(visual.X, visual.Y);
        IsInViewport =
            Node.Visible
            && graph.IntersectsViewport(
                (int)MathF.Round(visualOrigin.X),
                (int)MathF.Round(visualOrigin.Y),
                (int)MathF.Round(visual.Width * _zoom),
                (int)MathF.Round(visual.Height * _zoom)
            );
        SetDetailVisible(graph.Options.Viewport.DetailFloor <= 0f || height >= graph.Options.Viewport.DetailFloor);
        Visible = Node.Visible;
    }

    /// <summary>
    /// Children occupy the node's logical content box — the logical box less its padding — never the
    /// scaled one; the child render transform does the scaling at paint time. A host with no graph
    /// parent has no padding to ask about, so it falls back to the whole box.
    /// </summary>
    public override void PerformLayout()
    {
        var content = Parent is NodeGraph graph
            ? graph.ContentRect(Node)
            : new GraphBounds(0f, 0f, _logicalWidth, _logicalHeight);

        int x = (int)MathF.Round(content.X);
        int y = (int)MathF.Round(content.Y);
        int w = (int)MathF.Round(content.Width);
        int h = (int)MathF.Round(content.Height);
        foreach (var child in Children)
            child.ArrangeOverride(new Rectangle(x, y, w, h));
    }

    /// <summary>
    /// Paints in the foreground pass, after children, so a handle's inner half is not hidden behind
    /// the node's own content. This is the host's own painting, not its children's, so it runs in the
    /// host's local space and needs the zoom applied explicitly — <see cref="GetChildRenderTransform"/>
    /// only scales children. Handles overhang the border on purpose; that is safe because
    /// <see cref="BoxStyle.ClipContent"/> defaults to false, so this painting is never clipped to bounds.
    /// </summary>
    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        if (Parent is not NodeGraph graph)
            return;

        HandlePaintCountForTests = 0;
        ResizeHandlePaintCountForTests = 0;
        CenterGripPaintCountForTests = 0;
        CaptionPaintCountForTests = 0;

        // A shape paints its own caption from inside its content control. A card template has no
        // graph-side label path at all, so the host draws it here: the foreground pass is not clipped
        // to the host's bounds, which is what lets a Below caption sit outside the box the same way
        // the connection handles overhang it.
        if (Node.Shape is null && graph.HasOutsideLabel(Node) && graph.CaptionText(Node) is { Length: > 0 } caption)
        {
            var rect = graph.CaptionRect(Node);
            float fontSize = (Node.Style.FontSize ?? Tokens.FontSizeBody) * _zoom;
            float roomWidth = rect.Width * _zoom;
            var (textWidth, textHeight) = ctx.MeasureText(caption, Tokens.FontFamily, fontSize, 0);

            // A caption wider than its strip is elided the same way a shape's own label is — left
            // full it would paint past both the strip and the visual bounds fit view and hover rely on.
            string shown = textWidth <= roomWidth ? caption : ShapeMath.Elide(ctx, caption, roomWidth, fontSize);
            var (shownWidth, _) = ctx.MeasureText(shown, Tokens.FontFamily, fontSize, 0);
            float tx = rect.X * _zoom + (roomWidth - shownWidth) / 2f;
            float ty = rect.Y * _zoom + (rect.Height * _zoom - textHeight) / 2f;

            // Measured and drawn at the same size through the same context: the two text APIs in this
            // framework disagree about weight, and mixing them clips the tail of a string.
            ctx.DrawText(
                shown,
                Tokens.FontFamily,
                fontSize,
                0,
                Node.Style.TextColor ?? Tokens.Foreground,
                tx,
                ty,
                shownWidth + 1f,
                textHeight + 1f
            );
            CaptionPaintCountForTests++;
        }

        float radius = NodeGraph.HandleVisualRadius * _zoom;

        // A node that cannot be connected has no grabbable handles at all — painting them anyway
        // would offer the user targets that NodeGraph.HandleAt and FindSnapTarget both refuse.
        bool active = Node.Selected || ReferenceEquals(graph.HoveredNode, Node);
        bool showGrips = Node.EdgeAttachment == EdgeAttachment.Perimeter && active;

        // A drag lights up the node it would land on, not the whole graph. IsConnecting is true of
        // the GRAPH, so keying on it painted an affordance on every node at once — on a 241-node
        // script the canvas filled with rings and ports the moment a link was picked up, and the one
        // that mattered was indistinguishable from the 240 that did not.
        bool dropCandidate = graph.IsConnecting && ReferenceEquals(graph.ConnectionSnapNode, Node);
        bool showHandles = graph.Options.Nodes.HandleVisibility == GraphHandleVisibility.Always || active || dropCandidate;

        // A node that connects from its centre never paints ports. They are not press targets at
        // rest, and during a drag the ring is already the drop affordance — four dots as well only
        // told the user a second time, on top of a card too small to hold them.
        bool centreMode = graph.EffectiveConnectMode(Node) == GraphConnectMode.Center;

        // The camera, not the node, took the affordance away. Hit-testing keeps the fallback -- a
        // press still resolves to a port -- but PAINTING the ports it fell back to is noise at this
        // size: they are as unhittable as the ring they replaced, and they smear the outline that is
        // all a card zoomed this far out still has to say. A node that is merely SMALL keeps its
        // ports, because there the node shrank and the camera did not.
        bool belowAimingFloor = graph.ConnectAffordanceLostToZoom(Node);

        IReadOnlyList<GraphHandle> handles =
            centreMode ? []
            : Node.EdgeAttachment == EdgeAttachment.Perimeter ? (showGrips ? graph.ActiveGrips(Node) : [])
            : Node.Handles;

        // Below the detail floor the card is its outline and nothing else. Four dots on a ten-pixel
        // box are noise, and unlike the aiming floor above this one is reached under Ports mode too,
        // where ConnectAffordanceLostToZoom is always false. Hit-testing keeps the ports, as it does
        // below the aiming floor.
        if (Node.Connectable && showHandles && !belowAimingFloor && IsDetailVisible)
            foreach (var handle in handles)
            {
                if (!handle.Connectable)
                    continue;

                var centre = graph.HandlePosition(Node, handle);
                float cx = (centre.X - Node.X) * _zoom;
                float cy = (centre.Y - Node.Y) * _zoom;

                bool handleHovered = graph.HoveredHandle is { } h && ReferenceEquals(h.Handle, handle);
                var fill = handleHovered ? Tokens.Primary.Base : Tokens.SurfaceRaised;

                // FillEllipse/DrawEllipse take a bounding box, not a centre and radius (IDrawingContext.cs:46,145).
                ctx.FillEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f, fill);
                ctx.DrawEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f, Tokens.Border, 1f);
                HandlePaintCountForTests++;
            }

        if (Node.Connectable && showHandles && centreMode)
        {
            var centre = NodeGraph.NodeCentre(Node);
            float ringRadius = graph.CenterGripRadiusFor(Node) * _zoom;
            float cx = (centre.X - Node.X) * _zoom;
            float cy = (centre.Y - Node.Y) * _zoom;

            // A ring rather than a filled disc: the node's own content sits under it, and a solid
            // patch in the middle of a card would read as damage rather than as an affordance.
            bool armed = graph.HoveredConnectNode is { } hovered && ReferenceEquals(hovered, Node);

            // Accent whether armed or not. This ring is the ONLY affordance a centre-connect node
            // offers — its ports are not painted at rest — so drawing it in the border colour would
            // sink it into the card it sits on and leave the node looking like it cannot be
            // connected at all. Hover then fills it at selection strength: enough to confirm the
            // target, sheer enough that the content underneath still reads.
            if (armed)
                ctx.FillEllipse(cx - ringRadius, cy - ringRadius, ringRadius * 2f, ringRadius * 2f, Tokens.SelectionFill);

            ctx.DrawEllipse(
                cx - ringRadius,
                cy - ringRadius,
                ringRadius * 2f,
                ringRadius * 2f,
                Tokens.Primary.Base,
                armed ? 2f : 1f
            );
            CenterGripPaintCountForTests++;
        }

        // Gated on Resizable && Selected, not Connectable — a node can be resizable without being
        // connectable, and a grip painted on an unselected node would be invisible but grabbable.
        if (!Node.Resizable || !Node.Selected)
            return;

        float gripRadius = NodeGraph.ResizeHandleVisualRadius * _zoom;
        foreach (var handle in Enum.GetValues<GraphResizeHandle>())
        {
            var centre = NodeGraph.ResizeHandlePosition(Node, handle);
            float cx = (centre.X - Node.X) * _zoom;
            float cy = (centre.Y - Node.Y) * _zoom;

            ctx.FillRectangle(cx - gripRadius, cy - gripRadius, gripRadius * 2f, gripRadius * 2f, Tokens.Primary.Base);
            ctx.DrawRectangle(cx - gripRadius, cy - gripRadius, gripRadius * 2f, gripRadius * 2f, Tokens.Border, 1f);
            ResizeHandlePaintCountForTests++;
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // A shape paints its own outline and its own selection ring; the card chrome would frame
        // a circle with a rectangle. Children are left unclipped so a Below/Above label shows, and
        // so does anything else a shaped node hangs outside its box — a badge above the top edge,
        // a port dot overhanging a side.
        //
        // Geometry counts as a shape here. It is the outline for painting, edge attachment, hover
        // and routing everywhere else, so a consumer that brings its own shape vocabulary rather
        // than picking from the registry was getting a card drawn behind every node it painted.
        if (Node.IsShaped)
            return new() { ClipChildren = false };

        bool hovered = Parent is NodeGraph graph && ReferenceEquals(graph.HoveredNode, Node);

        // Two different jobs, deliberately not merged. ShowBackground is paint-only and leaves the
        // node exactly the size it was; Chrome also drops the padding and the measurement floor, so
        // a node without it occupies only its content. Either one alone means "no card", and the
        // selection ring survives both — a node the user selected has to look selected even when
        // there is no box to draw it on.
        bool boxless = !Node.ShowBackground || (Parent as NodeGraph)?.ResolvedChrome(Node) == NodeChrome.None;
        if (boxless)
            return new()
            {
                BorderColor =
                    Node.Selected ? Tokens.Primary.Base
                    : hovered ? Tokens.BorderHover
                    : null,
                BorderWidth = Node.Selected ? 2f : 1f,
                Radius = new CornerRadius(Tokens.RadiusMd),
                ClipChildren = true,
            };

        return new()
        {
            Background = Tokens.SurfaceRaised,
            BorderColor =
                Node.Selected ? Tokens.Primary.Base
                : hovered ? Tokens.BorderHover
                : Tokens.Border,
            BorderWidth = Node.Selected ? 2f : 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
        };
    }
}
