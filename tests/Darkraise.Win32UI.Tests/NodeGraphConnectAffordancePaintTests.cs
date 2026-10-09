namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphConnectAffordancePaintTests
{
    public NodeGraphConnectAffordancePaintTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNodeHost Host) Painted(GraphConnectMode mode, bool selected)
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(mode);
        var node = graph.Nodes["a"]!;
        if (selected)
            graph.SelectNode(node);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        return (graph, host);
    }

    [Fact]
    public void ASelectedCentreModeNodePaintsItsRingAndNotItsPorts()
    {
        var (_, host) = Painted(GraphConnectMode.Center, selected: true);

        Assert.Equal(1, host.CenterGripPaintCountForTests);
        Assert.Equal(0, host.HandlePaintCountForTests);
    }

    [Fact]
    public void AnUnhoveredUnselectedNodePaintsNothingUnderOnHoverVisibility()
    {
        var (_, host) = Painted(GraphConnectMode.Center, selected: false);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
    }

    [Fact]
    public void AlwaysVisibilityPaintsTheRingWithoutSelection()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.Options.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(1, host.CenterGripPaintCountForTests);
    }

    /// <summary>
    /// A centre-connect node never paints ports, drag or no drag. The ring is already the drop
    /// affordance; four dots as well said it twice, on a card usually too small to hold them.
    /// </summary>
    [Fact]
    public void ACentreModeNodePaintsNoPortsEvenMidDrag()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 150, 125);
        graph.UpdateConnectionForTests(450, 125);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "b");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, host.HandlePaintCountForTests);
    }

    /// <summary>
    /// The drag lights up the node it would land on, and only that one. Keying this on the graph's
    /// own IsConnecting painted an affordance on every node at once, which on a large script buried
    /// the one that mattered among hundreds that did not.
    /// </summary>
    [Fact]
    public void OnlyTheDropCandidatePaintsItsRingMidDrag()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 150, 125);
        graph.UpdateConnectionForTests(450, 125);
        Assert.Same(graph.Nodes["b"], graph.ConnectionSnapNode);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "b");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(1, host.CenterGripPaintCountForTests);
    }

    /// <summary>And a node the drag is nowhere near stays quiet.</summary>
    [Fact]
    public void ANodeTheDragIsNotOverPaintsNothing()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 150, 125);
        graph.UpdateConnectionForTests(700, 500);
        Assert.Null(graph.ConnectionSnapNode);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "b");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
        Assert.Equal(0, host.HandlePaintCountForTests);
    }

    [Fact]
    public void ASuppressedNodePaintsNoRingAndKeepsItsPorts()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var node = graph.Nodes["a"]!;
        // A 16-pixel card is under the 20-pixel detail floor, which hides ports for its own reason;
        // this test is about the aiming floor, so the detail floor is switched off.
        graph.Options.Viewport.DetailFloor = 0f;
        node.Width = 16f;
        node.Height = 16f;
        graph.SelectNode(node);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
        Assert.True(host.HandlePaintCountForTests > 0);
    }

    [Fact]
    public void PerimeterHoverLeavesTheHandlePaintingAlone()
    {
        var (_, host) = Painted(GraphConnectMode.PerimeterHover, selected: true);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
        Assert.True(host.HandlePaintCountForTests > 0);
    }

    [Fact]
    public void HoveringTheDiscMarksTheNodeAsTheHoveredAffordance()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);

        graph.UpdateHover(150, 125);

        Assert.Same(graph.Nodes["a"], graph.HoveredConnectNode);
    }

    [Fact]
    public void HoveringTheBodyAwayFromTheDiscDoesNot()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);

        graph.UpdateHover(108, 105);

        Assert.Null(graph.HoveredConnectNode);
        Assert.Same(graph.Nodes["a"], graph.HoveredNode);
    }

    [Fact]
    public void HoveringTheBandMarksTheNodeUnderPerimeterHover()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        // Mid-band on the top edge, not mid-height on a side: at mid-height the band's outer
        // edge coincides with the node's own fixed "in"/"out" handle, which sits exactly on the
        // outline there, so a point close enough to land in the band can also fall inside that
        // handle's own hit radius and must resolve to the handle instead, the same way a press
        // there does. The top edge is clear of both side ports.
        graph.UpdateHover(150, 104);

        Assert.Same(graph.Nodes["a"], graph.HoveredConnectNode);
    }

    [Fact]
    public void MovingOffTheNodeClearsTheAffordance()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(150, 125);

        graph.UpdateHover(700, 500);

        Assert.Null(graph.HoveredConnectNode);
    }

    [Fact]
    public void TheAffordanceChangingRaisesHoverChangedExactlyOnce()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(108, 105);

        int raised = 0;
        graph.HoverChanged += (_, _) => raised++;
        graph.UpdateHover(150, 125);
        graph.UpdateHover(151, 125);

        Assert.Equal(1, raised);
    }

    /// <summary>
    /// Deleting the hovered node with no intervening mouse move must not leave
    /// <see cref="NodeGraph.HoveredConnectNode"/> pointing at a detached object — the same
    /// dangling-reference bug <see cref="NodeGraphHoverTests.RemovingTheHoveredNodeClearsHoverAndRaisesOnce"/>
    /// guards against for <see cref="NodeGraph.HoveredNode"/>, since the two fields are pruned
    /// independently.
    /// </summary>
    [Fact]
    public void RemovingTheHoveredNodeClearsTheAffordance()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(150, 125);
        Assert.NotNull(graph.HoveredConnectNode);

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Null(graph.HoveredConnectNode);
    }

    [Fact]
    public void HoveringTheDiscPaintsTheArmedRingStroke()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(150, 125);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawEllipse");
        Assert.Equal(ThemeManager.Current.Primary.Base, ring.Color);
        Assert.Equal(2f, ring.Thickness);
    }

    /// <summary>
    /// Accent at rest too, not just when armed: this ring is the only affordance a centre-connect
    /// node paints, so a border-coloured one would sink into the card it sits on. Hover is told
    /// apart by weight and by the fill, not by the stroke colour.
    /// </summary>
    [Fact]
    public void HoveringTheBodyAwayFromTheDiscPaintsTheUnarmedRingStroke()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(108, 105);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawEllipse");
        Assert.Equal(ThemeManager.Current.Primary.Base, ring.Color);
        Assert.Equal(1f, ring.Thickness);
    }

    /// <summary>Render after a hover, so the ring paints in whatever state the pointer put it in.</summary>
    private static (RecordingDrawingContext Ctx, NodeGraph Graph) PaintedAfterHover(int x, int y)
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.SelectNode(graph.Nodes["a"]!);
        graph.UpdateHover(x, y);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return (ctx, graph);
    }

    [Fact]
    public void HoveringTheCentreRingFillsItWithTheAccentTone()
    {
        var (ctx, graph) = PaintedAfterHover(150, 125);

        Assert.Same(graph.Nodes["a"], graph.HoveredConnectNode);
        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && r.Color == ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void AnUnhoveredCentreRingIsNotFilled()
    {
        var (ctx, _) = PaintedAfterHover(108, 105);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillEllipse" && r.Color == ThemeManager.Current.SelectionFill);
    }

    /// <summary>
    /// A press on the disc starts a connection, so the pointer has to say so first. The host carries
    /// it too: the disc lies inside the host's own bounds, and WM_SETCURSOR reads the deepest
    /// control the pointer is in.
    /// </summary>
    [Fact]
    public void TheCentreDiscShowsTheHandCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);

        graph.UpdateHover(150, 125);

        Assert.Equal(CursorType.Hand, graph.Cursor);
        Assert.Equal(CursorType.Hand, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    [Fact]
    public void APortShowsTheHandCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);

        // The "in" port sits on the left edge at mid-height: node "a" is 100x50 at (100, 100).
        graph.UpdateHover(100, 125);

        Assert.NotNull(graph.HoveredHandle);
        Assert.Equal(CursorType.Hand, graph.Cursor);
    }

    [Fact]
    public void TheNodeBodyKeepsTheArrowCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);

        graph.UpdateHover(108, 105);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }

    /// <summary>Moving off an affordance has to put the cursor back, or the hand strands behind.</summary>
    [Fact]
    public void LeavingTheDiscRestoresTheArrowCursor()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);

        graph.UpdateHover(150, 125);
        graph.UpdateHover(108, 105);

        Assert.Equal(CursorType.Arrow, graph.Cursor);
        Assert.Equal(CursorType.Arrow, NodeGraphCenterConnectTests.HostOf(graph, "a").Cursor);
    }
}
