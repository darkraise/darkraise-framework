namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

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
}
