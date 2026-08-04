namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphRouterTests
{
    private static EdgeRouteContext Context(
        float sx,
        float sy,
        float tx,
        float ty,
        HandleSide from = HandleSide.Right,
        HandleSide to = HandleSide.Left
    ) => new(new GraphPoint(sx, sy), from, new GraphPoint(tx, ty), to, 0.25f, 5f, 20f);

    [Fact]
    public void Context_DefaultsMatchXyflow()
    {
        var ctx = Context(0f, 0f, 100f, 0f);

        Assert.Equal(0.25f, ctx.Curvature, 4);
        Assert.Equal(5f, ctx.BorderRadius, 4);
        Assert.Equal(20f, ctx.Offset, 4);
    }

    [Fact]
    public void Straight_EmitsAMoveThenALine()
    {
        var path = StraightEdgeRouter.Instance.Route(Context(0f, 0f, 100f, 50f));

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(EdgeSegmentKind.MoveTo, path.Segments[0].Kind);
        Assert.Equal(new GraphPoint(0f, 0f), path.Segments[0].To);
        Assert.Equal(EdgeSegmentKind.LineTo, path.Segments[1].Kind);
        Assert.Equal(new GraphPoint(100f, 50f), path.Segments[1].To);
    }

    [Fact]
    public void Straight_AnchorsItsLabelAtTheMidpoint()
    {
        var path = StraightEdgeRouter.Instance.Route(Context(0f, 0f, 100f, 50f));

        Assert.Equal(50f, path.LabelAnchor.X, 3);
        Assert.Equal(25f, path.LabelAnchor.Y, 3);
    }

    [Fact]
    public void Straight_HandlesACoincidentSourceAndTarget()
    {
        var path = StraightEdgeRouter.Instance.Route(Context(10f, 10f, 10f, 10f));

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(new GraphPoint(10f, 10f), path.LabelAnchor);
    }
}
