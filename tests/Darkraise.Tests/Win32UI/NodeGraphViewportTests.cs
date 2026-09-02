namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphViewportTests
{
    public NodeGraphViewportTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph
        {
            Width = w,
            Height = h,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void Viewport_StartsAtIdentity()
    {
        Assert.Equal(GraphViewport.Identity, Canvas().Viewport);
    }

    [Fact]
    public void ScreenToGraph_AndBack_RoundTrips()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(30f, -40f, 2f));

        var g = graph.ScreenToGraph(130f, 60f);
        var s = graph.GraphToScreen(g.X, g.Y);

        Assert.Equal(50f, g.X, 3);
        Assert.Equal(50f, g.Y, 3);
        Assert.Equal(130f, s.X, 3);
        Assert.Equal(60f, s.Y, 3);
    }

    [Fact]
    public void SetViewport_ClampsZoomToTheConfiguredRange()
    {
        var graph = Canvas();

        graph.SetViewport(new GraphViewport(0f, 0f, 99f));
        Assert.Equal(graph.Options.Viewport.MaxZoom, graph.Viewport.Zoom, 3);

        graph.SetViewport(new GraphViewport(0f, 0f, 0.001f));
        Assert.Equal(graph.Options.Viewport.MinZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void ZoomAt_KeepsTheGraphPointUnderTheAnchorFixed()
    {
        var graph = Canvas();
        var before = graph.ScreenToGraph(200f, 150f);

        graph.ZoomAt(200f, 150f, 2.5f);
        var after = graph.ScreenToGraph(200f, 150f);

        Assert.Equal(2.5f, graph.Viewport.Zoom, 3);
        Assert.Equal(before.X, after.X, 3);
        Assert.Equal(before.Y, after.Y, 3);
    }

    [Fact]
    public void ZoomIn_StepsTheLadderAndStopsAtMax()
    {
        var graph = Canvas();

        graph.ZoomIn();
        Assert.Equal(1.25f, graph.Viewport.Zoom, 3);

        for (int i = 0; i < 20; i++)
            graph.ZoomIn();

        Assert.Equal(graph.Options.Viewport.MaxZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void ZoomOut_StepsTheLadderAndStopsAtMin()
    {
        var graph = Canvas();

        graph.ZoomOut();
        Assert.Equal(0.75f, graph.Viewport.Zoom, 3);

        for (int i = 0; i < 20; i++)
            graph.ZoomOut();

        Assert.Equal(graph.Options.Viewport.MinZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void FitView_CentresTheGraphAndLeavesPadding()
    {
        var graph = Canvas(800, 600);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 100f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 100f,
                Width = 100f,
                Height = 100f,
            }
        );

        graph.FitView();

        // Graph bounds are 400 x 200. With 4% padding a side the usable viewport is 736 x 552,
        // so the limiting axis is x: 736 / 400 = 1.84.
        Assert.Equal(1.84f, graph.Viewport.Zoom, 2);

        // The graph's centre (200, 100) must land at the viewport centre (400, 300).
        var centre = graph.GraphToScreen(200f, 100f);
        Assert.Equal(400f, centre.X, 1);
        Assert.Equal(300f, centre.Y, 1);
    }

    [Fact]
    public void FitView_WithNoNodes_IsANoOp()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(5f, 6f, 2f));

        graph.FitView();

        Assert.Equal(new GraphViewport(5f, 6f, 2f), graph.Viewport);
    }

    [Fact]
    public void FitView_ClampsToMaxZoomForATinyGraph()
    {
        var graph = Canvas(800, 600);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 0f,
                Y = 0f,
                Width = 10f,
                Height = 10f,
            }
        );

        graph.FitView();

        Assert.Equal(graph.Options.Viewport.MaxZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void MovingANode_NotifiesTheOwner()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a" };
        graph.Nodes.Add(node);

        node.SetPosition(40f, 50f);

        Assert.Equal(1, graph.NodeMovedCountForTests);
    }

    [Fact]
    public void Defaults_MatchTheSpecifiedValues()
    {
        var graph = Canvas();

        Assert.Equal(0.25f, graph.Options.Viewport.MinZoom, 3);
        Assert.Equal(4f, graph.Options.Viewport.MaxZoom, 3);
        Assert.False(graph.Options.Viewport.SnapToGrid);
        Assert.Equal(15, graph.Options.Viewport.SnapGrid.Width);
        Assert.Equal(15, graph.Options.Viewport.SnapGrid.Height);
        Assert.Equal(GraphEdgeRouting.Bezier, graph.Options.Edges.Routing);
        Assert.False(graph.Options.Viewport.FitViewOnLoad);
        Assert.Null(graph.Options.Interaction.IsValidConnection);
    }

    /// <summary>
    /// The zoom ladder is fixed but the range is not, and wheel zoom reaches values past either
    /// end of it. Falling back to the ladder's own end there made the buttons run backwards:
    /// zooming in at 5 landed on 4. Every existing ladder test uses the default range, where the
    /// ladder ends and the limits coincide and the bug cannot show.
    /// </summary>
    [Fact]
    public void ZoomIn_AboveTheLadder_MovesTowardTheMaximumNotBackToIt()
    {
        var graph = Canvas();
        graph.SetZoomRange(0.25f, 8f);
        graph.SetViewport(new GraphViewport(0f, 0f, 5f));

        graph.ZoomIn();

        Assert.Equal(8f, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void ZoomOut_BelowTheLadder_MovesTowardTheMinimumNotBackToIt()
    {
        var graph = Canvas();
        graph.SetZoomRange(0.05f, 4f);
        graph.SetViewport(new GraphViewport(0f, 0f, 0.1f));

        graph.ZoomOut();

        Assert.Equal(0.05f, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void ZoomIn_AtTheMaximum_StaysPut()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(0f, 0f, 4f));

        graph.ZoomIn();

        Assert.Equal(4f, graph.Viewport.Zoom, 3);
    }

    /// <summary>
    /// Math.Clamp passes NaN through and the record's equality stores it, after which every
    /// coordinate conversion returns NaN and no gesture can bring the canvas back.
    /// </summary>
    [Theory]
    [InlineData(float.NaN, 0f, 1f)]
    [InlineData(0f, float.NaN, 1f)]
    [InlineData(0f, 0f, float.NaN)]
    [InlineData(float.PositiveInfinity, 0f, 1f)]
    public void SettingANonFiniteViewport_Throws(float x, float y, float zoom)
    {
        var graph = Canvas();

        Assert.Throws<ArgumentException>(() => graph.SetViewport(new GraphViewport(x, y, zoom)));
        Assert.Equal(1f, graph.Viewport.Zoom, 3);
    }
}
