namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAutoPanTests
{
    public NodeGraphAutoPanTests() => ThemeManager.Initialize();

    private static NodeGraph Fixture()
    {
        var graph = NodeGraphGuideTests.TwoNodes();
        graph.AlignmentGuides = false;
        return graph;
    }

    [Fact]
    public void AutoPanIsOnByDefault()
    {
        Assert.True(Fixture().AutoPan);
        Assert.Equal((0f, 0f), Fixture().AutoPanVelocityForTests);
    }

    [Fact]
    public void ANodeDragInsideTheMarginArmsAVelocityTowardThatEdge()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(790, 310); // 10 px from the right edge: overshoot 14 of 24

        var (vx, vy) = graph.AutoPanVelocityForTests;
        Assert.True(vx > 0f);
        Assert.Equal(0f, vy);
        Assert.Equal(NodeGraph.AutoPanMaxSpeed * 14f / 24f, vx, 1);
    }

    [Fact]
    public void ATickScrollsTheViewportAndKeepsTheNodeUnderThePointer()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(800, 310); // on the edge: full speed
        Assert.Equal(NodeGraph.AutoPanMaxSpeed, graph.AutoPanVelocityForTests.X, 1);

        graph.OnFrameTickForTests(100f); // 0.1 s at 800 px/s = 80 px

        Assert.Equal(-80f, graph.Viewport.X, 1);
        // The pointer is still at screen x 800; the node's grab point must be under it.
        Assert.Equal(graph.ScreenToGraph(800f, 310f).X - 10f, b.X, 1);
    }

    [Fact]
    public void LeavingTheMarginStopsThePan()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.OnMouseMoveForTests(400, 310);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);

        var before = graph.Viewport;
        graph.OnFrameTickForTests(100f);
        Assert.Equal(before, graph.Viewport);
    }

    [Fact]
    public void ReleaseStopsThePan()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.OnMouseUpForTests(MouseButton.Left, 795, 310);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void EscapeStopsThePan()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void APanGestureNeverAutoPans()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Middle, 400, 300);
        graph.OnMouseMoveForTests(798, 300);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void DisabledAutoPanNeverArms()
    {
        var graph = Fixture();
        graph.AutoPan = false;
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(798, 310);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void AMarqueeKeepsItsGraphAnchorWhileAutoPanning()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Left, 400, 300);
        graph.OnMouseMoveForTests(799, 300);
        var anchorBefore = graph.ScreenToGraph(graph.MarqueeRectForTests.X, graph.MarqueeRectForTests.Y);

        graph.OnFrameTickForTests(50f);

        var anchorAfter = graph.ScreenToGraph(graph.MarqueeRectForTests.X, graph.MarqueeRectForTests.Y);
        Assert.Equal(anchorBefore.X, anchorAfter.X, 1);
        Assert.True(graph.Viewport.X < 0f);
    }

    [Fact]
    public void AResizeKeepsItsGrabbedEdgeUnderThePointer()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        b.Resizable = true;
        graph.SelectNode(b);
        var grip = graph.GraphToScreen(380f, 340f); // bottom-right
        graph.OnMouseDownForTests(MouseButton.Left, (int)grip.X, (int)grip.Y);
        graph.OnMouseMoveForTests(800, 340);

        graph.OnFrameTickForTests(100f);

        Assert.Equal(graph.ScreenToGraph(800f, 340f).X, b.X + b.Width!.Value, 1);
    }

    [Fact]
    public void AWaypointDragFollowsThePointerWhileAutoPanning()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(800, 60);

        graph.OnFrameTickForTests(100f);

        Assert.Equal(graph.ScreenToGraph(800f, 60f).X, edge.Waypoints[0].X, 1);
    }

    [Fact]
    public void ACornerOvershootPansOnBothAxes()
    {
        var graph = Fixture();
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(2, 2);
        var (vx, vy) = graph.AutoPanVelocityForTests;
        Assert.True(vx < 0f);
        Assert.True(vy < 0f);
    }

    [Fact]
    public void AStrayButtonReleaseDoesNotStallThePan()
    {
        var graph = Fixture();
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.OnMouseUpForTests(MouseButton.Right, 795, 310);
        Assert.Equal(NodeGraph.InteractionMode.DraggingNodes, graph.CurrentModeForTests);
        Assert.NotEqual((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void ASubThresholdPressNearTheEdgeDoesNotArm()
    {
        var graph = Fixture();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 790, 300); // pending marquee, inside the margin
        graph.OnMouseMoveForTests(791, 300);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
        graph.OnFrameTickForTests(100f);
        Assert.Equal(0f, graph.Viewport.X);
        graph.OnMouseUpForTests(MouseButton.Left, 791, 300);
        Assert.Empty(graph.SelectedNodes); // it was a click
    }

    [Fact]
    public void TheMoveThatCrossesTheThresholdArmsOnThatMessage()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Left, 780, 300);
        graph.OnMouseMoveForTests(790, 300); // crosses the 4 px threshold inside the margin
        Assert.True(graph.IsMarqueeActiveForTests);
        Assert.True(graph.AutoPanVelocityForTests.X > 0f);
    }

    [Fact]
    public void AConnectionKeepsItsFreeEndUnderThePointer()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var a = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(a, a.Handles[0], 100, 25);
        graph.OnMouseMoveForTests(800, 25);

        graph.OnFrameTickForTests(100f);

        Assert.Equal(graph.ScreenToGraph(800f, 25f).X, graph.ConnectionFreeEndForTests.X, 1);
        Assert.True(graph.Viewport.X < 0f);
    }

    [Fact]
    public void PromotingAnArmedConnectionArmsTheAutoPanOnThatMessage()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards();
        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);

        graph.OnMouseMoveForTests(790, 125); // crosses the tolerance rectangle inside the margin

        Assert.True(graph.IsConnectingForTests);
        Assert.True(graph.AutoPanVelocityForTests.X > 0f);
    }

    [Fact]
    public void LockingMidGestureStopsThePan()
    {
        var graph = Fixture();
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.Interactive = false;
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
        var before = graph.Viewport;
        graph.OnFrameTickForTests(100f);
        Assert.Equal(before, graph.Viewport);
    }

    [Fact]
    public void RemovingTheDraggedNodeStopsThePan()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.Nodes.Remove(b);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void ATickAfterReleaseLeavesTheViewportAlone()
    {
        var graph = Fixture();
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.OnMouseUpForTests(MouseButton.Left, 795, 310);
        var before = graph.Viewport;
        graph.OnFrameTickForTests(100f);
        Assert.Equal(before, graph.Viewport);
    }

    [Fact]
    public void AtZoomTwoTheGrabPointStaysUnderThePointer()
    {
        var graph = Fixture();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        var b = graph.Nodes["b"]!; // screen (600,600)
        graph.BeginNodeDragForTests(b, 620, 620); // grab 10 graph units in
        graph.OnMouseMoveForTests(800, 620);

        graph.OnFrameTickForTests(100f);

        Assert.Equal(graph.ScreenToGraph(800f, 620f).X - 10f, b.X, 1);
        Assert.Equal(-80f, graph.Viewport.X, 1);
    }

    [Fact]
    public void TheAccumulatorCarriesSubPixelSteps()
    {
        var graph = Fixture();
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(777, 310); // overshoot 1 of 24 -> 33.3 px/s
        graph.OnFrameTickForTests(8f); // 0.27 px
        Assert.Equal(0f, graph.Viewport.X);
        graph.OnFrameTickForTests(8f); // 0.53 px
        Assert.Equal(0f, graph.Viewport.X);
        graph.OnFrameTickForTests(16f); // 1.07 px -> one pixel
        Assert.Equal(-1f, graph.Viewport.X);
    }
}
