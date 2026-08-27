namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class NodeGraphUnifiedEdgeRouterTests
{
    [Fact]
    public void WalledPreferredPortsFallBackToTheClearAlternatePair()
    {
        var source = new GraphRect(200f, 0f, 40f, 40f);
        var target = new GraphRect(0f, 160f, 40f, 40f);
        GraphRect[] obstacles =
        [
            source,
            target,
            new GraphRect(190f, 40f, 60f, 40f),
            new GraphRect(-10f, 120f, 60f, 40f),
            new GraphRect(110f, 90f, 20f, 20f),
        ];
        var request = new EdgeRouteRequest(
            "edge",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Auto,
            [
                new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0),
                new EdgePortCandidate(HandleSide.Left, HandleSide.Right, 1),
            ],
            IsResidual: false,
            SemanticPriority: 0);

        var route = UnifiedEdgeRouter.Compute([request], obstacles, 6f).Routes.Single();

        Assert.Equal((HandleSide.Left, HandleSide.Right), (route.SourceSide, route.TargetSide));
        Assert.Equal(GraphEdgeRouting.SmoothStep, route.Routing);
    }

    [Fact]
    public void LongLinkDoesNotSamplePastASmallObstacle()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(4226f, 0f, 40f, 40f);
        var blocker = new GraphRect(101f, 2f, 36f, 36f);
        var request = new EdgeRouteRequest(
            "long",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Auto,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            IsResidual: false,
            SemanticPriority: 0);

        var route = UnifiedEdgeRouter.Compute([request], [source, target, blocker], 6f).Routes.Single();

        Assert.NotEqual(GraphEdgeRouting.Straight, route.Routing);
        Assert.False(GraphGeometry.PolylineIntersectsRect(route.Points, blocker));
    }

    [Fact]
    public void ClearRadialSpokeUsesTheExactStraightCandidate()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(240f, 120f, 40f, 40f);
        var request = new EdgeRouteRequest(
            "radial",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Auto,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            IsResidual: false,
            SemanticPriority: 0);

        var route = UnifiedEdgeRouter.Compute([request], [source, target], 6f).Routes.Single();

        Assert.Equal(GraphEdgeRouting.Straight, route.Routing);
        Assert.Equal([new GraphPoint(40f, 20f), new GraphPoint(240f, 140f)], route.Points);
    }

    [Fact]
    public void ChainGeometryPrefersRightToLeftPorts()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 180f, 40f, 40f);
        var request = new EdgeRouteRequest(
            "chain",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Auto,
            [
                new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0),
                new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0),
            ],
            IsResidual: false,
            SemanticPriority: 0);

        var route = UnifiedEdgeRouter.Compute([request], [source, target], 6f).Routes.Single();

        Assert.Equal((HandleSide.Right, HandleSide.Left), (route.SourceSide, route.TargetSide));
    }

    [Fact]
    public void ParallelRoutesMayShareEndpointsButNotInteriorGeometry()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        EdgeRouteRequest Request(string id) => new(
            id,
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            IsResidual: false,
            SemanticPriority: 0);

        var result = UnifiedEdgeRouter.Compute(
            [Request("first"), Request("second")],
            [source, target],
            6f);

        Assert.Single(result.Routes);
        Assert.Contains("second", result.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void RoutesThatOnlyShareAnEndpointAreBothAllowed()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var right = new GraphRect(320f, 0f, 40f, 40f);
        var below = new GraphRect(0f, 320f, 40f, 40f);
        var sourceCorner = new GraphPoint(40f, 40f);
        var toRight = new EdgeRouteRequest(
            "right",
            "source",
            "right-target",
            source,
            right,
            GraphEdgeRouting.Auto,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            IsResidual: false,
            SemanticPriority: 0)
        {
            SourcePort = sourceCorner,
        };
        var toBelow = new EdgeRouteRequest(
            "below",
            "source",
            "below-target",
            source,
            below,
            GraphEdgeRouting.Auto,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            IsResidual: false,
            SemanticPriority: 0)
        {
            SourcePort = sourceCorner,
        };

        var routes = UnifiedEdgeRouter.Compute(
            [toRight, toBelow],
            [source, right, below],
            6f).Routes;

        Assert.Equal(2, routes.Count);
        Assert.All(
            GraphGeometry.PolylineIntersections(routes[0].Points, routes[1].Points),
            intersection => Assert.Equal(SegmentIntersectionKind.SharedEndpoint, intersection.Kind));
    }
}
