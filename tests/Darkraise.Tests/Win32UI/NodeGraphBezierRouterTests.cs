namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphBezierRouterTests
{
    private static EdgeRouteContext LeftToRight(float sx, float sy, float tx, float ty) =>
        new(new GraphPoint(sx, sy), HandleSide.Right, new GraphPoint(tx, ty), HandleSide.Left);

    [Fact]
    public void Bezier_EmitsAMoveThenASingleCubic()
    {
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(EdgeSegmentKind.MoveTo, path.Segments[0].Kind);
        Assert.Equal(EdgeSegmentKind.CubicTo, path.Segments[1].Kind);
        Assert.Equal(new GraphPoint(200f, 100f), path.Segments[1].To);
    }

    [Fact]
    public void Bezier_ForwardEdge_UsesHalfDistanceControlOffsets()
    {
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 0f));
        var cubic = path.Segments[1];

        // Right side leaves rightwards by 0.5 * 200; Left side arrives leftwards by the same.
        Assert.Equal(100f, cubic.Control1.X, 3);
        Assert.Equal(0f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.X, 3);
        Assert.Equal(0f, cubic.Control2.Y, 3);
    }

    [Fact]
    public void Bezier_BackwardEdge_UsesTheSqrtCurvatureFallback()
    {
        // Target is behind the source, so the signed distance is negative.
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(200f, 0f, 0f, 0f));
        var cubic = path.Segments[1];

        // curvature * 25 * sqrt(200) = 0.25 * 25 * 14.142 = 88.39
        Assert.Equal(200f + 88.39f, cubic.Control1.X, 1);
        Assert.Equal(0f - 88.39f, cubic.Control2.X, 1);
    }

    [Fact]
    public void Bezier_LabelAnchorUsesTheCubicMidpointWeights()
    {
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 0f));

        // 0.125*0 + 0.375*100 + 0.375*100 + 0.125*200 = 100
        Assert.Equal(100f, path.LabelAnchor.X, 2);
        Assert.Equal(0f, path.LabelAnchor.Y, 2);
    }

    [Fact]
    public void Bezier_VerticalSides_OffsetAlongY()
    {
        var ctx = new EdgeRouteContext(new GraphPoint(0f, 0f), HandleSide.Bottom, new GraphPoint(0f, 200f), HandleSide.Top);
        var cubic = BezierEdgeRouter.Instance.Route(ctx).Segments[1];

        Assert.Equal(0f, cubic.Control1.X, 3);
        Assert.Equal(100f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.Y, 3);
    }

    [Fact]
    public void SimpleBezier_PutsControlPointsOnTheMidAxis()
    {
        var path = SimpleBezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));
        var cubic = path.Segments[1];

        Assert.Equal(100f, cubic.Control1.X, 3);
        Assert.Equal(0f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.X, 3);
        Assert.Equal(100f, cubic.Control2.Y, 3);
    }

    [Fact]
    public void SimpleBezier_VerticalSides_MirrorOnY()
    {
        var ctx = new EdgeRouteContext(new GraphPoint(0f, 0f), HandleSide.Bottom, new GraphPoint(100f, 200f), HandleSide.Top);
        var cubic = SimpleBezierEdgeRouter.Instance.Route(ctx).Segments[1];

        Assert.Equal(0f, cubic.Control1.X, 3);
        Assert.Equal(100f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.X, 3);
        Assert.Equal(100f, cubic.Control2.Y, 3);
    }

    [Fact]
    public void SimpleBezier_MixedSides_EachControlUsesItsOwnAxis()
    {
        // Right->Top: the source control mirrors on X (its own side is horizontal), the target
        // control mirrors on Y (its own side is vertical) — they must not share one axis.
        var ctx = new EdgeRouteContext(new GraphPoint(0f, 0f), HandleSide.Right, new GraphPoint(200f, 100f), HandleSide.Top);
        var cubic = SimpleBezierEdgeRouter.Instance.Route(ctx).Segments[1];

        Assert.Equal(100f, cubic.Control1.X, 3);
        Assert.Equal(0f, cubic.Control1.Y, 3);
        Assert.Equal(200f, cubic.Control2.X, 3);
        Assert.Equal(50f, cubic.Control2.Y, 3);
    }
}
