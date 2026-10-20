namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphResizeTests
{
    public NodeGraphResizeTests() => ThemeManager.Initialize();

    private static NodeGraph OneNode()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    /// <summary>"a" at (100,100) 100x50, selected, resizable — the fixture the drag tests grab
    /// their grip presses against.</summary>
    private static NodeGraph SelectedResizableNode()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);
        return graph;
    }

    /// <summary>
    /// A node with no explicit size: Width and Height stay null and the effective bounds come from
    /// the measured content. The other fixtures all set explicit sizes, which is exactly why the
    /// auto-size conversion bug went unnoticed.
    /// </summary>
    private static NodeGraph AutoSizedResizableNode()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Label = "Auto",
        };
        graph.Nodes.Add(node);
        node.Resizable = true;
        graph.SelectNode(node);
        return graph;
    }

    private static void PressGrip(NodeGraph graph, GraphNode node, GraphResizeHandle handle)
    {
        var grip = NodeGraph.ResizeHandlePosition(node, handle);
        var screen = graph.GraphToScreen(grip.X, grip.Y);
        graph.OnMouseDownForTests(MouseButton.Left, (int)MathF.Round(screen.X), (int)MathF.Round(screen.Y));
    }

    /// <summary>
    /// Width/Height are `float?` where null means "measure the content". Capturing through the
    /// Effective* accessors erases that null, so a CANCELLED resize — a gesture the user explicitly
    /// abandoned — would leave the node permanently fixed at its old measured size and no longer
    /// growing with its content.
    /// </summary>
    [Fact]
    public void CancellingAResizeLeavesAnAutoSizedNodeAutoSized()
    {
        var graph = AutoSizedResizableNode();
        var node = graph.Nodes["a"]!;
        Assert.Null(node.Width);
        Assert.Null(node.Height);

        PressGrip(graph, node, GraphResizeHandle.BottomRight);
        graph.OnMouseMove(300, 300);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Null(node.Width);
        Assert.Null(node.Height);
        Assert.Equal(100f, node.X, 3);
        Assert.Equal(100f, node.Y, 3);
    }

    /// <summary>Each axis restores its OWN raw capture, so a node auto on one axis and explicit on
    /// the other round-trips both halves rather than being forced into one mode.</summary>
    [Fact]
    public void CancellingAResizeRestoresEachAxisToItsOwnSizingMode()
    {
        var graph = AutoSizedResizableNode();
        var node = graph.Nodes["a"]!;
        node.Height = 60f;

        PressGrip(graph, node, GraphResizeHandle.BottomRight);
        graph.OnMouseMove(400, 400);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Null(node.Width);
        Assert.Equal(60f, node.Height);
    }

    /// <summary>
    /// A grip that owns only the vertical axis must not write Width. Doing so fixes an axis the
    /// user never dragged, and on an auto-sized node that is a silent, permanent conversion — on a
    /// COMPLETED gesture, so no cancel is even involved.
    /// </summary>
    [Fact]
    public void ABottomGripResizeLeavesTheWidthAxisAuto()
    {
        var graph = AutoSizedResizableNode();
        var node = graph.Nodes["a"]!;
        float measuredWidth = node.EffectiveWidth;

        PressGrip(graph, node, GraphResizeHandle.Bottom);
        var start = graph.GraphToScreen(
            NodeGraph.ResizeHandlePosition(node, GraphResizeHandle.Bottom).X,
            NodeGraph.ResizeHandlePosition(node, GraphResizeHandle.Bottom).Y
        );
        graph.OnMouseMove((int)MathF.Round(start.X), (int)MathF.Round(start.Y) + 30);
        graph.OnMouseUp(MouseButton.Left, (int)MathF.Round(start.X), (int)MathF.Round(start.Y) + 30);

        Assert.Null(node.Width);
        Assert.NotNull(node.Height);
        Assert.Equal(measuredWidth, node.EffectiveWidth, 3);
    }

    [Fact]
    public void ResizeHandlesAreFoundOnlyOnSelectedResizableNodes()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;

        Assert.Null(graph.ResizeHandleAt(200f, 150f)); // bottom-right corner, not resizable

        node.Resizable = true;
        Assert.Null(graph.ResizeHandleAt(200f, 150f)); // resizable but not selected

        graph.SelectNode(node);
        var hit = graph.ResizeHandleAt(200f, 150f);
        Assert.Equal(GraphResizeHandle.BottomRight, hit!.Value.Handle);
    }

    [Fact]
    public void EachOfTheSixHandlesIsPickable()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);

        Assert.Equal(GraphResizeHandle.TopLeft, graph.ResizeHandleAt(100f, 100f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.Top, graph.ResizeHandleAt(150f, 100f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.TopRight, graph.ResizeHandleAt(200f, 100f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.BottomRight, graph.ResizeHandleAt(200f, 150f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.Bottom, graph.ResizeHandleAt(150f, 150f)!.Value.Handle);
        Assert.Equal(GraphResizeHandle.BottomLeft, graph.ResizeHandleAt(100f, 150f)!.Value.Handle);
    }

    /// <summary>
    /// The mid-edge points are where the default connection handles live. No resize grip may claim
    /// them, or dragging a node's connector would start a resize instead of a connection.
    /// </summary>
    [Fact]
    public void TheConnectionHandlePointsCarryNoResizeGrip()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);

        Assert.Null(graph.ResizeHandleAt(200f, 125f)); // "out" handle
        Assert.Null(graph.ResizeHandleAt(100f, 125f)); // "in" handle
        Assert.NotNull(graph.HandleAt(200f, 125f)); // Spec 1 connection handle unchanged
    }

    /// <summary>
    /// The brief's own three tests never exercise "selected but not resizable" against
    /// <see cref="NodeGraph.ResizeHandleAt"/> (only against painting) — without this, dropping the
    /// <c>Resizable</c> check from the hit test would slip through unnoticed.
    /// </summary>
    [Fact]
    public void SelectedNonResizableNodeHasNoResizeHandle()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);

        Assert.Null(graph.ResizeHandleAt(200f, 150f));
    }

    [Fact]
    public void SelectedResizableNodePaintsSixGrips()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNode(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(6, graph.HostFor(node)!.ResizeHandlePaintCountForTests);
    }

    [Fact]
    public void UnselectedResizableNodePaintsNoGrips()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.HostFor(node)!.ResizeHandlePaintCountForTests);
    }

    [Fact]
    public void SelectedNonResizableNodePaintsNoGrips()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.HostFor(node)!.ResizeHandlePaintCountForTests);
    }

    [Fact]
    public void DraggingTheBottomRightGripGrowsTheNode()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(240, 180);
        graph.OnMouseUp(MouseButton.Left, 240, 180);

        Assert.Equal(140f, node.Width);
        Assert.Equal(80f, node.Height);
        Assert.Equal(100f, node.X, 3); // origin unmoved for a bottom-right grip
    }

    [Fact]
    public void DraggingTheTopLeftGripMovesTheOriginToo()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMove(120, 110);
        graph.OnMouseUp(MouseButton.Left, 120, 110);

        Assert.Equal(120f, node.X, 3);
        Assert.Equal(110f, node.Y, 3);
        Assert.Equal(80f, node.Width);
        Assert.Equal(40f, node.Height);
    }

    [Fact]
    public void ResizingStopsAtTheMinimumSize()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        node.MinWidth = 60f;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(100, 150);
        graph.OnMouseUp(MouseButton.Left, 100, 150);

        Assert.Equal(60f, node.Width);
    }

    [Fact]
    public void EscapeRestoresTheOriginalSize()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(300, 250);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(100f, node.Width);
        Assert.Equal(50f, node.Height);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelFromOutsideRestoresTheOriginalSize(bool captureLost)
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        int fired = 0;
        graph.NodeResized += (_, _) => fired++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(300, 250);
        if (captureLost)
            graph.OnMouseCaptureLost();
        else
            graph.CancelGesture();

        Assert.Equal(100f, node.Width);
        Assert.Equal(50f, node.Height);
        Assert.Equal(0, fired);
        Assert.False(graph.HasMouseCapture);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void AResizeThatChangedNothingRaisesNoEvent()
    {
        var graph = SelectedResizableNode();
        int fired = 0;
        graph.NodeResized += (_, _) => fired++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseUp(MouseButton.Left, 200, 150);

        Assert.Equal(0, fired);
    }

    [Fact]
    public void ACompletedResizeReportsBeforeAndAfter()
    {
        var graph = SelectedResizableNode();
        GraphNodeResizeEventArgs? seen = null;
        graph.NodeResized += (_, e) => seen = e;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(240, 180);
        graph.OnMouseUp(MouseButton.Left, 240, 180);

        Assert.NotNull(seen);
        Assert.Equal(100f, seen!.FromWidth);
        Assert.Equal(140f, seen.ToWidth);
    }

    /// <summary>
    /// A top-left grip writes X and Y as well as the size, so an undo consumer replaying only the
    /// dimensions would restore the size and leave the node displaced. The event has to carry both
    /// corners of the before and after rectangle, the way GraphNodeDragEventArgs carries positions.
    /// </summary>
    [Fact]
    public void ATopLeftResizeReportsTheBeforeAndAfterPositionToo()
    {
        var graph = SelectedResizableNode();
        GraphNodeResizeEventArgs? seen = null;
        graph.NodeResized += (_, e) => seen = e;

        graph.OnMouseDownForTests(MouseButton.Left, 100, 100);
        graph.OnMouseMove(120, 110);
        graph.OnMouseUp(MouseButton.Left, 120, 110);

        Assert.NotNull(seen);
        Assert.Equal(100f, seen!.FromPosition.X, 3);
        Assert.Equal(100f, seen.FromPosition.Y, 3);
        Assert.Equal(120f, seen.ToPosition.X, 3);
        Assert.Equal(110f, seen.ToPosition.Y, 3);
        Assert.Equal(80f, seen.ToWidth);
        Assert.Equal(40f, seen.ToHeight);
    }

    /// <summary>A locked graph is read-only: grabbing a grip must not start a resize any more than
    /// a press starts a drag or a connection.</summary>
    [Fact]
    public void ALockedGraphDoesNotStartAResize()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        graph.Options.Interaction.Interactive = false;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(240, 180);
        graph.OnMouseUp(MouseButton.Left, 240, 180);

        Assert.Equal(100f, node.Width);
        Assert.Equal(50f, node.Height);
        Assert.NotEqual(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
    }

    /// <summary>Same read-only invariant as the mid-drag lock: a resize armed before the lock must
    /// not survive it, or releasing the mouse resizes a graph documented as read-only.</summary>
    [Fact]
    public void LockingMidResizeRestoresTheOriginalBounds()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        int fired = 0;
        graph.NodeResized += (_, _) => fired++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(240, 180);
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseUp(MouseButton.Left, 240, 180);

        Assert.Equal(100f, node.Width);
        Assert.Equal(50f, node.Height);
        Assert.Equal(0, fired);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>A press-release on a grip with no move in between must not fire the completion
    /// event — the click-does-not-pollute-undo rule the plain node drag already honours.</summary>
    [Fact]
    public void AResizeThatEndsWhereItStartedRaisesNoEvent()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        int fired = 0;
        graph.NodeResized += (_, _) => fired++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(240, 180);
        graph.OnMouseMove(200, 150); // back to the press point
        graph.OnMouseUp(MouseButton.Left, 200, 150);

        Assert.Equal(0, fired);
        Assert.Equal(100f, node.Width);
        Assert.Equal(50f, node.Height);
    }

    [Fact]
    public void SnapToGridQuantisesAResize()
    {
        var graph = SelectedResizableNode();
        graph.Options.Viewport.SnapToGrid = true;
        var node = graph.Nodes["a"]!;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 150);
        graph.OnMouseMove(208, 150);
        graph.OnMouseUp(MouseButton.Left, 208, 150);

        // Right edge moves from 200 to 208, which snaps to the nearest multiple of 15: 210.
        // Width becomes 210 - 100 = 110.
        Assert.Equal(110f, node.Width!.Value, 3);
    }

    /// <summary>
    /// A resize divides its accumulated screen delta by the CURRENT zoom, so a wheel notch
    /// mid-gesture reinterpreted the whole delta at the new scale and the grabbed edge jumped.
    /// The node drag has had this covered since Spec 1 and resizing was specified to mirror it;
    /// resizing simply was not on the re-baseline list.
    /// </summary>
    [Fact]
    public void WheelZoomMidResize_RebaselinesInsteadOfTeleporting()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        PressGrip(graph, node, GraphResizeHandle.BottomRight);

        graph.OnMouseMove(300, 150);
        Assert.Equal(200f, node.EffectiveWidth, 3);

        graph.OnMouseWheelForTests(delta: 120, x: 300, y: 150);
        float zoom = graph.Viewport.Zoom;

        graph.OnMouseMove(312, 150);
        graph.OnMouseUp(MouseButton.Left, 312, 150);

        // Only the 12 post-wheel device pixels are divided by the new zoom; the 100 accumulated
        // before it stay interpreted at the zoom they happened under.
        Assert.Equal(200f + 12f / zoom, node.EffectiveWidth, 3);
    }

    /// <summary>Re-baselining must move only the measurement, never the press-time provenance the
    /// reported From and a cancel both restore from.</summary>
    [Fact]
    public void WheelZoomMidResize_FromStillReportsThePressSize()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        GraphNodeResizeEventArgs? reported = null;
        graph.NodeResized += (_, e) => reported = e;
        PressGrip(graph, node, GraphResizeHandle.BottomRight);

        graph.OnMouseMove(300, 150);
        graph.OnMouseWheelForTests(delta: 120, x: 300, y: 150);
        graph.OnMouseMove(312, 150);
        graph.OnMouseUp(MouseButton.Left, 312, 150);

        Assert.NotNull(reported);
        Assert.Equal(100f, reported!.FromWidth, 3);
    }

    [Fact]
    public void WheelZoomMidResize_ThenEscape_RestoresThePressSize()
    {
        var graph = SelectedResizableNode();
        var node = graph.Nodes["a"]!;
        PressGrip(graph, node, GraphResizeHandle.BottomRight);

        graph.OnMouseMove(300, 150);
        graph.OnMouseWheelForTests(delta: 120, x: 300, y: 150);
        graph.OnMouseMove(312, 150);
        graph.HandleKeyForTests(0x1B, shift: false); // VK_ESCAPE

        Assert.Equal(100f, node.EffectiveWidth, 3);
        Assert.Equal(50f, node.EffectiveHeight, 3);
    }
}
