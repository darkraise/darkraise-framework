namespace Darkraise.Tests.Win32UI;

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
            graph.SelectNodeForTests(node);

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

    [Fact]
    public void PortsComeBackWhileAConnectionIsInFlightBecauseTheyAreTheDropTargets()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 150, 125);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "b");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.True(host.HandlePaintCountForTests > 0);
    }

    [Fact]
    public void ASuppressedNodePaintsNoRingAndKeepsItsPorts()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var node = graph.Nodes["a"]!;
        node.Width = 16f;
        node.Height = 16f;
        graph.SelectNodeForTests(node);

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

    [Fact]
    public void HoveringTheBodyAwayFromTheDiscPaintsTheUnarmedRingStroke()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(108, 105);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawEllipse");
        Assert.Equal(ThemeManager.Current.Border, ring.Color);
        Assert.Equal(1f, ring.Thickness);
    }
}
