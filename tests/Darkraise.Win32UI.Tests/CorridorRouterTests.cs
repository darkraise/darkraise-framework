namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class CorridorRouterTests
{
    [Fact]
    public void ExplicitPackingOrderWinsOverEdgeIdForLaneAssignment()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var high = LeftToRight("z", rects, 0, 4) with { Order = 0 };
        var low = LeftToRight("a", rects, 0, 7) with { Order = 1 };

        var route = CorridorRouter.Compute(map, [low, high], false).Routes.Single(item => item.EdgeId == "z");

        Assert.Equal(
            [
                new GraphPoint(100f, 20f),
                new GraphPoint(137.33333f, 20f),
                new GraphPoint(137.33333f, 120f),
                new GraphPoint(200f, 120f),
            ],
            route.Points
        );
    }

    private const float Margin = 6f;

    private static GraphRect Card(float x, float y) => new(x, y, 100f, 40f);

    /// <summary>Three columns of three cards, 200 apart in x and 100 in y; card index = column * 3 + row.</summary>
    internal static List<GraphRect> Grid()
    {
        var rects = new List<GraphRect>();
        for (int c = 0; c < 3; c++)
        for (int r = 0; r < 3; r++)
            rects.Add(Card(c * 200f, r * 100f));
        return rects;
    }

    private static GraphPoint RightPort(GraphRect r) => new(r.Right, r.Y + (r.Height / 2f));

    private static GraphPoint LeftPort(GraphRect r) => new(r.X, r.Y + (r.Height / 2f));

    internal static CorridorRouter.Request LeftToRight(string id, List<GraphRect> rects, int from, int to) =>
        new(id, RightPort(rects[from]), HandleSide.Right, from, LeftPort(rects[to]), HandleSide.Left, to);

    internal static void AssertClear(CorridorMap map, CorridorRouter.Route route, CorridorRouter.Request request)
    {
        var points = route.Points;
        Assert.True(points.Count >= 2);
        Assert.Equal(request.Source, points[0]);
        Assert.Equal(request.Target, points[^1]);
        for (int i = 1; i < points.Count; i++)
        {
            Assert.True(
                MathF.Abs(points[i].X - points[i - 1].X) < 0.001f || MathF.Abs(points[i].Y - points[i - 1].Y) < 0.001f,
                "not axis-aligned"
            );
            Assert.False(
                map.SegmentHitsObstacle(points[i - 1], points[i], request.SourceObstacle, request.TargetObstacle),
                $"segment {i} of {route.EdgeId} runs under a card"
            );
        }
    }

    [Fact]
    public void AnAlignedPairIsOneStraightRun()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 3);
        var result = CorridorRouter.Compute(map, [request], bundleFanIn: false);
        var route = Assert.Single(result.Routes);
        Assert.False(route.Searched);
        Assert.False(route.Occluded);
        Assert.Equal(2, route.Points.Count);
        Assert.Equal(1, result.Metrics.Routed);
        Assert.Equal(0, result.Metrics.Bends);
    }

    [Fact]
    public void TheFastPathKeepsThePlainPolylineWhenNothingIsInTheWay()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 4);
        var route = Assert.Single(CorridorRouter.Compute(map, [request], bundleFanIn: false).Routes);
        Assert.False(route.Searched);
        AssertClear(map, route, request);
        Assert.Equal(4, route.Points.Count);
        Assert.Equal(150f, route.Points[1].X, 0.01f);
        Assert.Equal(150f, route.Points[2].X, 0.01f);
    }

    [Fact]
    public void AnObstructedEdgeIsSearchedRoundTheCard()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        // Card 0 to card 6: the straight line runs through card 3.
        var request = LeftToRight("e", rects, 0, 6);
        var result = CorridorRouter.Compute(map, [request], bundleFanIn: false);
        var route = Assert.Single(result.Routes);
        Assert.True(route.Searched);
        Assert.False(route.Occluded);
        AssertClear(map, route, request);
        Assert.Equal(1, result.Metrics.Searched);
        Assert.True(result.Metrics.Bends >= 2);
    }

    [Fact]
    public void ADiagonalNeighbourIsSearchedWhenTheMidpointRunIsBlocked()
    {
        var rects = Grid();
        // A card parked exactly in the column gap where the plain route would turn.
        rects.Add(Card(120f, 30f));
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 4);
        var route = Assert.Single(CorridorRouter.Compute(map, [request], bundleFanIn: false).Routes);
        Assert.True(route.Searched);
        AssertClear(map, route, request);
    }

    [Fact]
    public void AWalledInPortFallsBackToThePlainPathAndIsCounted()
    {
        var rects = new List<GraphRect> { Card(0f, 0f), Card(104f, 0f), Card(300f, 0f) };
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 2);
        var result = CorridorRouter.Compute(map, [request], bundleFanIn: false);
        var route = Assert.Single(result.Routes);
        Assert.True(route.Occluded);
        Assert.Equal(1, result.Metrics.Occluded);
        var plain = SmoothStepEdgeRouter.Polyline(
            new EdgeRouteContext(request.Source, HandleSide.Right, request.Target, HandleSide.Left)
        );
        Assert.Equal(plain, route.Points);
    }

    [Fact]
    public void RoutesComeBackInOrdinalIdOrderWhateverTheInputOrder()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var a = LeftToRight("a", rects, 0, 6);
        var b = LeftToRight("b", rects, 1, 4);
        var forward = CorridorRouter.Compute(map, [a, b], bundleFanIn: false);
        var reversed = CorridorRouter.Compute(map, [b, a], bundleFanIn: false);
        Assert.Equal(new[] { "a", "b" }, forward.Routes.Select(r => r.EdgeId));
        Assert.Equal(forward.Routes.Select(r => r.Points), reversed.Routes.Select(r => r.Points));
        Assert.Equal(forward.Metrics with { ElapsedMs = 0 }, reversed.Metrics with { ElapsedMs = 0 });
    }

    private static float VerticalRunX(CorridorRouter.Route route)
    {
        var p = route.Points;
        for (int i = 1; i < p.Count; i++)
            if (MathF.Abs(p[i].X - p[i - 1].X) < 0.001f && MathF.Abs(p[i].Y - p[i - 1].Y) > 1f)
                return p[i].X;
        return float.NaN;
    }

    [Fact]
    public void AFanThroughOneGapGetsDistinctLanesOrderedBySourceRow()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        // Rows 0, 1, 2 of column 0 into rows 1, 0, 0 of column 1: three verticals in the gap.
        var requests = new[] { LeftToRight("e1", rects, 0, 4), LeftToRight("e2", rects, 1, 3), LeftToRight("e3", rects, 2, 3) };
        var result = CorridorRouter.Compute(map, requests, bundleFanIn: false);
        var xs = result.Routes.Select(VerticalRunX).ToArray();
        Assert.All(xs, x => Assert.InRange(x, 106f + Margin, 194f - Margin));
        Assert.Equal(3, xs.Distinct().Count());
        Assert.True(xs[0] < xs[1] && xs[1] < xs[2]);
        foreach (var (route, request) in result.Routes.Zip(requests))
            AssertClear(map, route, request);
    }

    [Fact]
    public void ALoneRunKeepsThePlainCoordinate()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var route = Assert.Single(CorridorRouter.Compute(map, [LeftToRight("e", rects, 0, 4)], bundleFanIn: false).Routes);
        Assert.Equal(150f, VerticalRunX(route), 0.01f);
    }

    [Fact]
    public void ANarrowGapCompressesTheLanesAndKeepsThemDistinct()
    {
        // Column gap of 40: the grown rectangles leave 28, the lanes 16.
        var rects = new List<GraphRect>();
        for (int r = 0; r < 5; r++)
            rects.Add(Card(0f, r * 60f));
        rects.Add(Card(140f, 130f));
        var map = CorridorMap.Build(rects, Margin);
        var requests = Enumerable.Range(0, 5).Select(r => LeftToRight($"e{r}", rects, r, 5)).ToList();
        var result = CorridorRouter.Compute(map, requests, bundleFanIn: false);
        var xs = result.Routes.Select(VerticalRunX).ToArray();
        Assert.Equal(5, xs.Distinct().Count());
        Assert.All(xs, x => Assert.InRange(x, 106f, 134f));
        Assert.Equal(0, result.Metrics.Occluded);
    }

    [Fact]
    public void ASearchedRunSharesTheGapWithFastPathRuns()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var requests = new[] { LeftToRight("a", rects, 0, 6), LeftToRight("b", rects, 1, 4), LeftToRight("c", rects, 2, 5) };
        var result = CorridorRouter.Compute(map, requests, bundleFanIn: false);
        foreach (var (route, request) in result.Routes.Zip(requests))
            AssertClear(map, route, request);
        var verticals = result
            .Routes.SelectMany(r => r.Points.Zip(r.Points.Skip(1)))
            .Where(s => MathF.Abs(s.First.X - s.Second.X) < 0.001f)
            .Select(s => (X: s.First.X, Y1: MathF.Min(s.First.Y, s.Second.Y), Y2: MathF.Max(s.First.Y, s.Second.Y)))
            .ToList();
        // No two vertical runs share an x while overlapping in y.
        for (int i = 0; i < verticals.Count; i++)
        for (int j = i + 1; j < verticals.Count; j++)
            Assert.False(
                MathF.Abs(verticals[i].X - verticals[j].X) < 0.001f
                    && verticals[i].Y1 < verticals[j].Y2
                    && verticals[j].Y1 < verticals[i].Y2
            );
    }

    [Fact]
    public void BundlingMergesTheLastRunOfAFanInAndLeavesOtherEdgesAlone()
    {
        var rects = Grid();
        // A target between rows 0 and 1 of column 1, so no source is aligned with it.
        rects.Add(Card(200f, 50f));
        var map = CorridorMap.Build(rects, Margin);
        var fan = new[]
        {
            LeftToRight("e1", rects, 0, 9),
            LeftToRight("e2", rects, 1, 9),
            LeftToRight("e3", rects, 2, 9),
            LeftToRight("e4", rects, 0, 4),
        };
        var apart = CorridorRouter.Compute(map, fan, bundleFanIn: false);
        var bundled = CorridorRouter.Compute(map, fan, bundleFanIn: true);

        var apartXs = apart.Routes.Take(3).Select(VerticalRunX).ToArray();
        Assert.Equal(3, apartXs.Distinct().Count());

        var trunkXs = bundled.Routes.Take(3).Select(VerticalRunX).ToArray();
        Assert.Single(trunkXs.Distinct());
        Assert.Equal(apartXs.OrderBy(x => x).ElementAt(1), trunkXs[0], 0.01f);

        // e4 goes to a different card: untouched.
        Assert.Equal(VerticalRunX(apart.Routes[3]), VerticalRunX(bundled.Routes[3]), 0.01f);
        foreach (var (route, request) in bundled.Routes.Zip(fan))
            AssertClear(map, route, request);
    }

    [Fact]
    public void AGroupOfOneIsNotBundled()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var single = LeftToRight("e", rects, 0, 4);
        var apart = Assert.Single(CorridorRouter.Compute(map, [single], bundleFanIn: false).Routes);
        var bundled = Assert.Single(CorridorRouter.Compute(map, [single], bundleFanIn: true).Routes);
        Assert.Equal(apart.Points, bundled.Points);
    }

    [Fact]
    public void ATopPortRoutesDownwardsFirst()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        // Card 0's bottom port to card 4's top port.
        var request = new CorridorRouter.Request(
            "e",
            new GraphPoint(50f, 40f),
            HandleSide.Bottom,
            0,
            new GraphPoint(250f, 100f),
            HandleSide.Top,
            4
        );
        var route = Assert.Single(CorridorRouter.Compute(map, [request], bundleFanIn: false).Routes);
        AssertClear(map, route, request);
        Assert.True(route.Points[1].Y > 40f && MathF.Abs(route.Points[1].X - 50f) < 0.001f);
    }
}
