namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class NodeGraphUnifiedEdgeRouterTests
{
    [Fact]
    public void RetriedHighPriorityRequestKeepsItsOriginalPackingOrder()
    {
        var obstacles = CorridorRouterTests.Grid();
        var blocker = new EdgeRouteRequest(
            "blocker",
            "source-0",
            "target-4",
            obstacles[0],
            obstacles[4],
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            false,
            20
        );
        var retried = new EdgeRouteRequest(
            "retried",
            "source-0",
            "target-4",
            obstacles[0],
            obstacles[4],
            GraphEdgeRouting.Step,
            [
                new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0),
                new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 1),
            ],
            false,
            10
        );
        var survivor = new EdgeRouteRequest(
            "survivor",
            "source-3",
            "target-1",
            obstacles[3],
            obstacles[1],
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Left, HandleSide.Left, 0)],
            false,
            0
        );

        var result = UnifiedEdgeRouter.Compute([survivor, retried, blocker], obstacles, 6f);

        var route = Assert.Single(result.Routes, item => item.EdgeId == "retried");
        Assert.Equal((HandleSide.Right, HandleSide.Left), (route.SourceSide, route.TargetSide));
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

    [Fact]
    public void FinalPackedGeometryIsRescoredBeforeChoosingTheWinner()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        var first = new EdgeRouteRequest(
            "a",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            false,
            0
        );
        var second = new EdgeRouteRequest(
            "b",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Step,
            [
                new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0),
                new EdgePortCandidate(HandleSide.Top, HandleSide.Bottom, 0),
            ],
            false,
            0
        );

        var result = UnifiedEdgeRouter.Compute([first, second], [source, target], 6f);

        var winner = Assert.Single(result.Routes, route => route.EdgeId == "b");
        Assert.Equal((HandleSide.Right, HandleSide.Left), (winner.SourceSide, winner.TargetSide));
        Assert.Equal(0, winner.Bends);
        Assert.Equal(280f, winner.Length);
    }

    [Fact]
    public void PostPackInvalidWinnerRetriesTheSameRequestsAlternatePort()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        var first = new EdgeRouteRequest(
            "a",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            false,
            0
        );
        var second = new EdgeRouteRequest(
            "b",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Step,
            [
                new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0),
                new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 1),
            ],
            false,
            0
        );

        var result = UnifiedEdgeRouter.Compute([first, second], [source, target], 6f);

        Assert.Equal(2, result.Routes.Count);
        var retried = Assert.Single(result.Routes, route => route.EdgeId == "b");
        Assert.Equal((HandleSide.Bottom, HandleSide.Top), (retried.SourceSide, retried.TargetSide));
    }

    [Fact]
    public void SemanticPriorityControlsFinalPackedLaneOrder()
    {
        var obstacles = CorridorRouterTests.Grid();
        EdgeRouteRequest Request(string id, int from, int to, int priority) =>
            new(
                id,
                $"source-{from}",
                $"target-{to}",
                obstacles[from],
                obstacles[to],
                GraphEdgeRouting.Step,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                IsResidual: false,
                SemanticPriority: priority
            );

        var result = UnifiedEdgeRouter.Compute([Request("a", 0, 7, 0), Request("z", 0, 4, 10)], obstacles, 6f);

        Assert.Equal(
            [
                new GraphPoint(100f, 20f),
                new GraphPoint(137.33333f, 20f),
                new GraphPoint(137.33333f, 120f),
                new GraphPoint(200f, 120f),
            ],
            result.Routes.Single(route => route.EdgeId == "z").Points
        );
    }

    [Fact]
    public void ResidualRoutesPackAfterOrdinaryRoutes()
    {
        var obstacles = CorridorRouterTests.Grid();
        EdgeRouteRequest Request(string id, int from, int to, bool residual) =>
            new(
                id,
                $"source-{from}",
                $"target-{to}",
                obstacles[from],
                obstacles[to],
                GraphEdgeRouting.Step,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                IsResidual: residual,
                SemanticPriority: 0
            );

        var result = UnifiedEdgeRouter.Compute([Request("a", 0, 7, true), Request("z", 0, 4, false)], obstacles, 6f);

        Assert.Equal(
            [
                new GraphPoint(100f, 20f),
                new GraphPoint(137.33333f, 20f),
                new GraphPoint(137.33333f, 120f),
                new GraphPoint(200f, 120f),
            ],
            result.Routes.Single(route => route.EdgeId == "z").Points
        );
    }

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
            SemanticPriority: 0
        );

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
            SemanticPriority: 0
        );

        var route = UnifiedEdgeRouter.Compute([request], [source, target, blocker], 6f).Routes.Single();

        Assert.NotEqual(GraphEdgeRouting.Straight, route.Routing);
        Assert.False(GraphGeometry.PolylineIntersectsRect(route.Points, blocker));
    }

    // A single port pair skips selection with its plain polyline unchecked; the corridor pack
    // that follows must replace it with a validated route or refuse the edge.
    [Theory]
    [InlineData(GraphEdgeRouting.Step)]
    [InlineData(GraphEdgeRouting.SmoothStep)]
    public void ASinglePortStepThroughACardIsReroutedAroundIt(GraphEdgeRouting routing)
    {
        var source = new GraphRect(0f, 0f, 100f, 40f);
        var blocker = new GraphRect(200f, 0f, 100f, 40f);
        var target = new GraphRect(400f, 0f, 100f, 40f);
        var request = new EdgeRouteRequest(
            "edge",
            "source",
            "target",
            source,
            target,
            routing,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            IsResidual: false,
            SemanticPriority: 0
        );

        var route = UnifiedEdgeRouter.Compute([request], [source, blocker, target], 6f).Routes.Single();

        Assert.False(GraphGeometry.PolylineIntersectsRect(route.Points, blocker));
    }

    [Theory]
    [InlineData(GraphEdgeRouting.Step)]
    [InlineData(GraphEdgeRouting.SmoothStep)]
    public void AWalledInSinglePortStepIsRefusedRatherThanDrawnThroughACard(GraphEdgeRouting routing)
    {
        var source = new GraphRect(0f, 0f, 100f, 40f);
        var blocker = new GraphRect(104f, 0f, 100f, 40f);
        var target = new GraphRect(300f, 0f, 100f, 40f);
        var request = new EdgeRouteRequest(
            "edge",
            "source",
            "target",
            source,
            target,
            routing,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            IsResidual: false,
            SemanticPriority: 0
        );

        var result = UnifiedEdgeRouter.Compute([request], [source, blocker, target], 6f);

        Assert.Empty(result.Routes);
        Assert.Contains("edge", result.Failure, StringComparison.Ordinal);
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
            SemanticPriority: 0
        );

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
            SemanticPriority: 0
        );

        var route = UnifiedEdgeRouter.Compute([request], [source, target], 6f).Routes.Single();

        Assert.Equal((HandleSide.Right, HandleSide.Left), (route.SourceSide, route.TargetSide));
    }

    [Fact]
    public void ParallelRoutesMayShareEndpointsButNotInteriorGeometry()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        EdgeRouteRequest Request(string id) =>
            new(
                id,
                "source",
                "target",
                source,
                target,
                GraphEdgeRouting.Step,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                IsResidual: false,
                SemanticPriority: 0
            );

        var result = UnifiedEdgeRouter.Compute([Request("first"), Request("second")], [source, target], 6f);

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
            SemanticPriority: 0
        )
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
            SemanticPriority: 0
        )
        {
            SourcePort = sourceCorner,
        };

        var routes = UnifiedEdgeRouter.Compute([toRight, toBelow], [source, right, below], 6f).Routes;

        Assert.Equal(2, routes.Count);
        Assert.All(
            GraphGeometry.PolylineIntersections(routes[0].Points, routes[1].Points),
            intersection => Assert.Equal(SegmentIntersectionKind.SharedEndpoint, intersection.Kind)
        );
    }
}
