namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class GraphPresetTests
{
    [Fact]
    public void N8nSnapsToGridAndAlwaysShowsHandles()
    {
        var options = GraphOptions.N8n();

        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(GraphHandleVisibility.Always, options.Nodes.HandleVisibility);
        Assert.Equal(GraphEdgeRouting.Bezier, options.Edges.Routing);
    }

    [Fact]
    public void DrawIoAndUmlRouteWithRightAngles()
    {
        Assert.Equal(GraphEdgeRouting.Step, GraphOptions.DrawIo().Edges.Routing);
        Assert.Equal(GraphEdgeRouting.Step, GraphOptions.Uml().Edges.Routing);
        Assert.True(GraphOptions.DrawIo().Viewport.SnapToGrid);
    }

    [Fact]
    public void RScriptLeavesTheGridOff()
    {
        var options = GraphOptions.RScript();

        Assert.False(options.Viewport.SnapToGrid);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
    }

    [Fact]
    public void EachCallReturnsAnIndependentInstance()
    {
        var first = GraphOptions.N8n();
        var second = GraphOptions.N8n();

        first.Viewport.SnapToGrid = false;

        Assert.True(second.Viewport.SnapToGrid);
    }
}
