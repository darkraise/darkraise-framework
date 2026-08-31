namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphValueTypeTests
{
    [Fact]
    public void GraphViewport_Identity_IsOriginAtUnitZoom()
    {
        var vp = GraphViewport.Identity;

        Assert.Equal(0f, vp.X);
        Assert.Equal(0f, vp.Y);
        Assert.Equal(1f, vp.Zoom);
    }

    [Fact]
    public void GraphViewport_IsAValueTypeWithStructuralEquality()
    {
        Assert.Equal(new GraphViewport(3f, 4f, 2f), new GraphViewport(3f, 4f, 2f));
        Assert.NotEqual(new GraphViewport(3f, 4f, 2f), new GraphViewport(3f, 4f, 1f));
    }

    [Fact]
    public void GraphPoint_CarriesFloatCoordinates()
    {
        var p = new GraphPoint(1.25f, -2.5f);

        Assert.Equal(1.25f, p.X);
        Assert.Equal(-2.5f, p.Y);
    }

    /// <summary>Thin on purpose: a fit is meant to fill the canvas, not to frame it.</summary>
    [Fact]
    public void FitViewOptions_DefaultsToAThinPaddingOnEachSide()
    {
        Assert.Equal(0.04f, new FitViewOptions().Padding, 4);
    }

    [Fact]
    public void RoutingEnum_DefaultsToBezier()
    {
        Assert.Equal(GraphEdgeRouting.Bezier, default);
    }
}
