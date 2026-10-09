namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;

public class NodeGraphStepRouterTests
{
    private static EdgeRouteContext LeftToRight(float sx, float sy, float tx, float ty, float radius = 5f) =>
        new(new GraphPoint(sx, sy), HandleSide.Right, new GraphPoint(tx, ty), HandleSide.Left, 0.25f, radius, 20f);

    private static IReadOnlyList<GraphPoint> Corners(EdgePath path) => path.Segments.Select(s => s.To).ToList();

    [Fact]
    public void Step_StartsAtSourceAndEndsAtTarget()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));
        var pts = Corners(path);

        Assert.Equal(EdgeSegmentKind.MoveTo, path.Segments[0].Kind);
        Assert.Equal(new GraphPoint(0f, 0f), pts[0]);
        Assert.Equal(new GraphPoint(200f, 100f), pts[^1]);
    }

    [Fact]
    public void Step_EmitsOnlyStraightSegments()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.All(path.Segments.Skip(1), s => Assert.Equal(EdgeSegmentKind.LineTo, s.Kind));
    }

    [Fact]
    public void Step_IsOrthogonal_EverySegmentSharesAnAxis()
    {
        var pts = Corners(StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f)));

        for (int i = 1; i < pts.Count; i++)
        {
            bool sharesAxis = Math.Abs(pts[i].X - pts[i - 1].X) < 0.001f || Math.Abs(pts[i].Y - pts[i - 1].Y) < 0.001f;
            Assert.True(sharesAxis, $"segment {i} is diagonal: {pts[i - 1]} -> {pts[i]}");
        }
    }

    [Fact]
    public void Step_ForwardEdge_RoutesThroughTheHorizontalMidpoint()
    {
        var pts = Corners(StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f)));

        // Offsets are at x = 20 and x = 180, so the shared vertical sits at x = 100.
        Assert.Contains(pts, p => Math.Abs(p.X - 100f) < 0.001f);
    }

    [Fact]
    public void Step_BackwardEdge_RoutesThroughTheVerticalMidpoint()
    {
        var pts = Corners(StepEdgeRouter.Instance.Route(LeftToRight(200f, 0f, 0f, 100f)));

        // Doubling back, so the shared horizontal sits at the midpoint of the offset ys.
        Assert.Contains(pts, p => Math.Abs(p.Y - 50f) < 0.001f);
    }

    [Fact]
    public void SmoothStep_RoundsItsCornersWithArcs()
    {
        var path = SmoothStepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.Contains(path.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
        Assert.All(path.Segments.Where(s => s.Kind == EdgeSegmentKind.ArcTo), s => Assert.True(s.Radius > 0f));
    }

    [Fact]
    public void SmoothStep_ClampsTheRadiusToTheShorterAdjoiningSegment()
    {
        // A 4-unit vertical run cannot host a 5-unit corner radius.
        var path = SmoothStepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 4f, radius: 5f));

        Assert.All(path.Segments.Where(s => s.Kind == EdgeSegmentKind.ArcTo), s => Assert.True(s.Radius <= 2.001f));
    }

    [Fact]
    public void SmoothStep_WithZeroRadius_MatchesStep()
    {
        var smooth = SmoothStepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f, radius: 0f));
        var step = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.Equal(step.Segments.Count, smooth.Segments.Count);
    }

    [Fact]
    public void VerticalHandles_RouteThroughTheVerticalMidpoint()
    {
        var ctx = new EdgeRouteContext(
            new GraphPoint(0f, 0f),
            HandleSide.Bottom,
            new GraphPoint(100f, 200f),
            HandleSide.Top,
            0.25f,
            0f,
            20f
        );
        var pts = Corners(StepEdgeRouter.Instance.Route(ctx));

        Assert.Contains(pts, p => Math.Abs(p.Y - 100f) < 0.001f);
    }

    [Fact]
    public void LabelAnchor_SitsOnTheMiddleOfThePolyline()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 0f));

        Assert.Equal(100f, path.LabelAnchor.X, 1);
        Assert.Equal(0f, path.LabelAnchor.Y, 1);
    }

    [Fact]
    public void SmoothStep_CornersClockwiseFlagMatchesDeviceSpaceSweep()
    {
        var path = SmoothStepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));
        var arcs = path.Segments.Where(s => s.Kind == EdgeSegmentKind.ArcTo).ToList();

        Assert.Equal(2, arcs.Count);
        // Corner 1 turns right (+X) then down (+Y) — a clockwise sweep in this y-down space.
        Assert.True(arcs[0].Clockwise);
        // Corner 2 turns down (+Y) then right (+X) — a counter-clockwise sweep.
        Assert.False(arcs[1].Clockwise);
    }

    [Fact]
    public void SmoothStep_RightThenUpCorner_IsCounterClockwise()
    {
        var ctx = new EdgeRouteContext(
            new GraphPoint(0f, 100f),
            HandleSide.Right,
            new GraphPoint(200f, 0f),
            HandleSide.Left,
            0.25f,
            5f,
            20f
        );
        var arcs = SmoothStepEdgeRouter.Instance.Route(ctx).Segments.Where(s => s.Kind == EdgeSegmentKind.ArcTo).ToList();

        // The path turns right (+X) then up (-Y) — a counter-clockwise sweep in this y-down space.
        Assert.NotEmpty(arcs);
        Assert.False(arcs[0].Clockwise);
    }
}
