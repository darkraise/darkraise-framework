namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// Every deprecated forwarder is exercised here on purpose: these tests are what proves the
// forwarders still reach their group.
#pragma warning disable CS0618

[Collection("ThemeManager")]
public class GraphOptionsForwardingTests
{
    public GraphOptionsForwardingTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void InteractionPropertiesReadThroughToTheGroup()
    {
        var graph = Canvas();

        graph.Options.Interaction.AutoPan = false;
        graph.Options.Interaction.AlignmentGuides = false;
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        graph.Options.Interaction.Interactive = false;

        Assert.False(graph.AutoPan);
        Assert.False(graph.AlignmentGuides);
        Assert.Equal(CanvasDragMode.Pan, graph.CanvasDragMode);
        Assert.False(graph.Interactive);
    }

    [Fact]
    public void InteractionPropertiesWriteThroughToTheGroup()
    {
        var graph = Canvas();

        graph.AutoPan = false;
        graph.AlignmentGuides = false;
        graph.CanvasDragMode = CanvasDragMode.Pan;
        graph.Interactive = false;

        Assert.False(graph.Options.Interaction.AutoPan);
        Assert.False(graph.Options.Interaction.AlignmentGuides);
        Assert.Equal(CanvasDragMode.Pan, graph.Options.Interaction.CanvasDragMode);
        Assert.False(graph.Options.Interaction.Interactive);
    }

    [Fact]
    public void DelegatePropertiesForwardBothWays()
    {
        var graph = Canvas();
        Func<GraphConnection, bool> validator = _ => false;

        graph.IsValidConnection = validator;
        Assert.Same(validator, graph.Options.Interaction.IsValidConnection);

        graph.Options.Interaction.IsValidConnection = null;
        Assert.Null(graph.IsValidConnection);

        Func<GraphContextEventArgs, ContextMenu?> menu = _ => null;

        graph.CanvasContextMenu = menu;
        Assert.Same(menu, graph.Options.Interaction.CanvasContextMenu);

        graph.Options.Interaction.CanvasContextMenu = null;
        Assert.Null(graph.CanvasContextMenu);
    }

    [Fact]
    public void DetailFloorForwardsBothWaysAndKeepsItsValidation()
    {
        var graph = Canvas();

        graph.DetailFloor = 8f;
        Assert.Equal(8f, graph.Options.Viewport.DetailFloor);

        graph.Options.Viewport.DetailFloor = 0f;
        Assert.Equal(0f, graph.DetailFloor);

        Assert.Throws<ArgumentOutOfRangeException>(() => graph.DetailFloor = -1f);
        Assert.Equal(0f, graph.Options.Viewport.DetailFloor);
    }

    [Fact]
    public void ViewportPropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.SnapToGrid = true;
        graph.SnapGrid = new Size(20, 20);
        graph.FitViewOnLoad = true;

        Assert.True(graph.Options.Viewport.SnapToGrid);
        Assert.Equal(new Size(20, 20), graph.Options.Viewport.SnapGrid);
        Assert.True(graph.Options.Viewport.FitViewOnLoad);

        graph.Options.Viewport.SnapToGrid = false;
        Assert.False(graph.SnapToGrid);
    }

    [Fact]
    public void ZoomRangeKeepsItsPairedValidation()
    {
        var graph = Canvas();

        // A non-default pair: the defaults are 0.25 and 4, so asserting those would hold even if
        // SetZoomRange stopped writing the group entirely.
        graph.SetZoomRange(0.5f, 8f);

        Assert.Equal(0.5f, graph.Options.Viewport.MinZoom);
        Assert.Equal(8f, graph.Options.Viewport.MaxZoom);
        Assert.Equal(0.5f, graph.MinZoom);
        Assert.Equal(8f, graph.MaxZoom);

        // The property setters must route through SetZoomRange's paired validation rather than
        // writing the group directly, so an inverted pair still throws from either side.
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.MaxZoom = 0.25f);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.MinZoom = 16f);
        Assert.Equal(0.5f, graph.Options.Viewport.MinZoom);
        Assert.Equal(8f, graph.Options.Viewport.MaxZoom);
    }

    [Fact]
    public void EdgePropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.ConnectionLineRouting = GraphEdgeRouting.SmoothStep;
        Assert.Equal(GraphEdgeRouting.SmoothStep, graph.Options.Edges.Routing);

        graph.Options.Edges.Routing = GraphEdgeRouting.Bezier;
        Assert.Equal(GraphEdgeRouting.Bezier, graph.ConnectionLineRouting);
    }

    [Fact]
    public void RoutingPropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.RouteAroundObstacles = true;
        graph.BundleFanIn = true;
        graph.CorridorMargin = 12f;
        graph.SpreadStepEdges = true;

        Assert.True(graph.Options.Edges.RouteAroundObstacles);
        Assert.True(graph.Options.Edges.BundleFanIn);
        Assert.Equal(12f, graph.Options.Edges.CorridorMargin);
        Assert.True(graph.Options.Edges.SpreadStepEdges);
    }

    [Fact]
    public void NodeAndChromePropertiesForwardBothWays()
    {
        var graph = Canvas();

        graph.HandleVisibility = GraphHandleVisibility.Always;
        graph.ShowMinimap = true;
        graph.ShowZoomControls = true;
        graph.Background = GraphBackground.Dots;
        graph.BackgroundGap = 24f;

        Assert.Equal(GraphHandleVisibility.Always, graph.Options.Nodes.HandleVisibility);
        Assert.True(graph.Options.Chrome.ShowMinimap);
        Assert.True(graph.Options.Chrome.ShowZoomControls);
        Assert.Equal(GraphBackground.Dots, graph.Options.Chrome.Background);
        Assert.Equal(24f, graph.Options.Chrome.BackgroundGap);

        // The overlay flags construct and destroy real child panels, not just flip a bool.
        Assert.NotNull(graph.MinimapForTests);
        Assert.NotNull(graph.ZoomControlsForTests);

        graph.Options.Chrome.Background = GraphBackground.None;
        Assert.Equal(GraphBackground.None, graph.Background);

        graph.Options.Chrome.ShowMinimap = false;
        Assert.False(graph.ShowMinimap);
        Assert.Null(graph.MinimapForTests);
    }

    [Fact]
    public void PanelPositionPropertiesForwardBothWays()
    {
        var graph = Canvas();

        Assert.Equal(GraphPanelPosition.BottomLeft, graph.ZoomControlsPosition);
        Assert.Equal(GraphPanelPosition.BottomRight, graph.MinimapPosition);

        graph.ZoomControlsPosition = GraphPanelPosition.TopRight;
        graph.MinimapPosition = GraphPanelPosition.TopLeft;

        Assert.Equal(GraphPanelPosition.TopRight, graph.Options.Chrome.ZoomControlsPosition);
        Assert.Equal(GraphPanelPosition.TopLeft, graph.Options.Chrome.MinimapPosition);

        graph.Options.Chrome.ZoomControlsPosition = GraphPanelPosition.BottomRight;
        graph.Options.Chrome.MinimapPosition = GraphPanelPosition.BottomLeft;

        Assert.Equal(GraphPanelPosition.BottomRight, graph.ZoomControlsPosition);
        Assert.Equal(GraphPanelPosition.BottomLeft, graph.MinimapPosition);
    }

    [Fact]
    public void PanelPositionWriteRepositionsALivePanel()
    {
        var graph = Canvas();

        graph.Options.Chrome.ShowZoomControls = true;
        graph.Options.Chrome.ShowMinimap = true;

        graph.Options.Chrome.ZoomControlsPosition = GraphPanelPosition.TopRight;
        graph.MinimapPosition = GraphPanelPosition.TopLeft;

        var zoomPanel = graph.Panels.Single(p => ReferenceEquals(p.Content, graph.ZoomControlsForTests));
        var minimapPanel = graph.Panels.Single(p => ReferenceEquals(p.Content, graph.MinimapForTests));

        Assert.Equal(GraphPanelPosition.TopRight, zoomPanel.Position);
        Assert.Equal(GraphPanelPosition.TopLeft, minimapPanel.Position);
    }
}
#pragma warning restore CS0618
