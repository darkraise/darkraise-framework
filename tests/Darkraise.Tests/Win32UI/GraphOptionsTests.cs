namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class GraphOptionsTests
{
    [Fact]
    public void Defaults_MatchTheControlsHistoricalValues()
    {
        var options = new GraphOptions();

        Assert.True(options.Interaction.AutoPan);
        Assert.True(options.Interaction.AlignmentGuides);
        Assert.Equal(CanvasDragMode.Marquee, options.Interaction.CanvasDragMode);
        Assert.True(options.Interaction.Interactive);
        Assert.False(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(15, 15), options.Viewport.SnapGrid);
        Assert.False(options.Viewport.FitViewOnLoad);
        Assert.Equal(20f, options.Viewport.DetailFloor);
        Assert.Equal(0.25f, options.Viewport.MinZoom);
        Assert.Equal(4f, options.Viewport.MaxZoom);
        Assert.Equal(GraphEdgeRouting.Bezier, options.Edges.Routing);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.Equal(GraphBackground.None, options.Chrome.Background);
    }

    [Fact]
    public void ValidationLivesOnTheGroupNotTheForwarder()
    {
        var options = new GraphOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.DetailFloor = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Edges.CorridorMargin = float.NaN);

        options.Edges.CorridorMargin = 0.1f;
        Assert.Equal(0.5f, options.Edges.CorridorMargin);
    }

    [Fact]
    public void ZoomBoundsWrittenThroughTheGroupAreValidatedAsAPair()
    {
        var options = new GraphOptions();

        // An inverted pair would throw out of Math.Clamp on the next pan, and a non-positive floor
        // would divide by zero in ScreenToGraph, so the group refuses both rather than storing them.
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.MinZoom = 8f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.MaxZoom = 0.1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.MinZoom = 0f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.MinZoom = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.MinZoom = float.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Viewport.MaxZoom = float.PositiveInfinity);

        Assert.Equal(0.25f, options.Viewport.MinZoom);
        Assert.Equal(4f, options.Viewport.MaxZoom);
    }

    [Fact]
    public void ZoomBoundsThatSwapSidesMoveTogether()
    {
        var options = new GraphOptions();

        // Neither ordering of two single writes can reach (8, 16) from (0.25, 4) without a
        // transiently inverted pair, so the set-both path is the only way to express it.
        options.Viewport.SetZoomRange(8f, 16f);

        Assert.Equal(8f, options.Viewport.MinZoom);
        Assert.Equal(16f, options.Viewport.MaxZoom);
    }

    [Fact]
    public void SettingAPropertyRaisesChangedWithItsName()
    {
        var options = new GraphOptions();
        var seen = new List<string>();
        options.Nodes.Changed = seen.Add;

        options.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        Assert.Equal(["HandleVisibility"], seen);
    }

    [Fact]
    public void SettingAPropertyToItsCurrentValueRaisesNothing()
    {
        var options = new GraphOptions();
        var seen = new List<string>();
        options.Nodes.Changed = seen.Add;

        options.Nodes.HandleVisibility = options.Nodes.HandleVisibility;

        Assert.Empty(seen);
    }
}
