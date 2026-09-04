namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphUnifiedRoutingConflictTests
{
    public NodeGraphUnifiedRoutingConflictTests() => ThemeManager.Initialize();

    // Production mutation caught: removing stable parallel-lane allocation collapses these routes
    // onto one interior segment (or rejects two of them as the Task 10 handoff did).
    [Fact]
    public void ThreeParallelEdgesUseDistinctDeterministicInteriorLanes()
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
            )
            {
                SourcePort = new GraphPoint(40f, 20f),
                TargetPort = new GraphPoint(320f, 20f),
                ParallelEdgeIds = ["parallel-a", "parallel-b", "parallel-c"],
            };

        var first = UnifiedEdgeRouter.Compute(
            [Request("parallel-c"), Request("parallel-a"), Request("parallel-b")],
            [source, target],
            6f
        );
        var second = UnifiedEdgeRouter.Compute(
            [Request("parallel-b"), Request("parallel-c"), Request("parallel-a")],
            [target, source],
            6f
        );

        Assert.Equal(3, first.Routes.Count);
        Assert.Null(first.Failure);
        Assert.All(
            first.Routes,
            route =>
            {
                Assert.Equal(new GraphPoint(40f, 20f), route.Points[0]);
                Assert.Equal(new GraphPoint(320f, 20f), route.Points[^1]);
            }
        );
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            second.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
        foreach (
            var pair in first.Routes.SelectMany((route, index) => first.Routes.Skip(index + 1).Select(other => (route, other)))
        )
        {
            Assert.DoesNotContain(
                GraphGeometry.PolylineIntersections(pair.route.Points, pair.other.Points),
                intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap
            );
        }
    }

    // Production mutation caught: deriving each lane normal from its own edge direction puts a
    // reverse-stored parallel copy onto the same physical lane as a forward copy.
    [Fact]
    public void MixedDirectionParallelEdgesUseOneCanonicalLaneOrientation()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        string[] ids = ["lane-a", "lane-b", "lane-c", "lane-d"];
        EdgeRouteRequest Request(string id, bool reverse)
        {
            var request = new EdgeRouteRequest(
                id,
                reverse ? "target" : "source",
                reverse ? "source" : "target",
                reverse ? target : source,
                reverse ? source : target,
                GraphEdgeRouting.Step,
                [
                    new EdgePortCandidate(
                        reverse ? HandleSide.Left : HandleSide.Right,
                        reverse ? HandleSide.Right : HandleSide.Left,
                        0
                    ),
                ],
                false,
                0
            )
            {
                SourcePort = reverse ? new GraphPoint(320f, 20f) : new GraphPoint(40f, 20f),
                TargetPort = reverse ? new GraphPoint(40f, 20f) : new GraphPoint(320f, 20f),
                ParallelEdgeIds = ids,
            };
            return request;
        }

        var first = UnifiedEdgeRouter.Compute(
            [Request("lane-d", true), Request("lane-b", true), Request("lane-a", false), Request("lane-c", false)],
            [target, source],
            6f
        );
        var second = UnifiedEdgeRouter.Compute(
            [Request("lane-c", false), Request("lane-a", false), Request("lane-b", true), Request("lane-d", true)],
            [source, target],
            6f
        );

        Assert.Equal(4, first.Routes.Count);
        foreach (
            var pair in first.Routes.SelectMany((route, index) => first.Routes.Skip(index + 1).Select(other => (route, other)))
        )
        {
            Assert.DoesNotContain(
                GraphGeometry.PolylineIntersections(pair.route.Points, pair.other.Points),
                intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap
            );
        }
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            second.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
    }

    // Production mutation caught: accepting a lane offset without exact visibility validation
    // publishes the upper parallel lane through the grown obstacle even though its centreline is clear.
    [Fact]
    public void ShiftedParallelLaneEnteringAGrownObstacleUsesValidatedAlternateSeparation()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        var nearUpperLane = new GraphRect(150f, 29f, 20f, 2f);
        EdgeRouteRequest Request(string id) =>
            new(
                id,
                "source",
                "target",
                source,
                target,
                GraphEdgeRouting.Step,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                false,
                0
            )
            {
                SourcePort = new GraphPoint(40f, 20f),
                TargetPort = new GraphPoint(320f, 20f),
                ParallelEdgeIds = ["lane-a", "lane-b"],
            };

        var result = UnifiedEdgeRouter.Compute([Request("lane-b"), Request("lane-a")], [target, nearUpperLane, source], 6f);

        Assert.Equal(2, result.Routes.Count);
        Assert.Equal(14f, result.Routes.Single(route => route.EdgeId == "lane-b").Points[1].Y);
        Assert.Empty(result.FailureDetails);
    }

    // Production mutation caught: omitting residual-crossing bridge creation leaves the one
    // unavoidable crossing unmarked, or lets input order choose which edge is visually over.
    [Fact]
    public void ResidualCrossingCreatesOneDeterministicBridgeOnTheHigherPriorityEdge()
    {
        var left = new GraphRect(-140f, -20f, 40f, 40f);
        var right = new GraphRect(100f, -20f, 40f, 40f);
        var top = new GraphRect(-20f, -140f, 40f, 40f);
        var bottom = new GraphRect(-20f, 100f, 40f, 40f);
        var horizontal = new EdgeRouteRequest(
            "accepted",
            "left",
            "right",
            left,
            right,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            IsResidual: false,
            SemanticPriority: 10
        );
        var vertical = new EdgeRouteRequest(
            "residual",
            "top",
            "bottom",
            top,
            bottom,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            IsResidual: true,
            SemanticPriority: 1
        );

        var first = UnifiedEdgeRouter.Compute([vertical, horizontal], [bottom, left, top, right], 6f);
        var second = UnifiedEdgeRouter.Compute([horizontal, vertical], [right, top, left, bottom], 6f);

        var bridge = Assert.Single(first.Bridges);
        Assert.Equal(new GraphBridge("accepted", "residual", new GraphPoint(0f, 0f), 6f), bridge);
        Assert.Equal(first.Bridges, second.Bridges);
        Assert.Equal(2, first.Routes.Count);
        Assert.All(first.Routes, route => Assert.Equal(1, route.Crossings));
    }

    // Production mutation caught: the router's former binary32 line-intersection helper changed
    // the bridge coordinates when either physical segment was reversed, even though the exact
    // intersection classifier reported the same Proper contact.
    [Fact]
    public void RouterBridgeContactIsExactAndDirectionIndependentMutation()
    {
        var a = new GraphPoint(1_000f, -109f);
        var b = new GraphPoint(2_000f, 888.989990234375f);
        var c = new GraphPoint(1_000f, 626.4398193359375f);
        var d = new GraphPoint(2_000f, -370.2901916503906f);

        UnifiedRouteResult first = Route(a, b, c, d);
        UnifiedRouteResult reversed = Route(b, a, d, c);

        Assert.Equal(SegmentIntersectionKind.Proper, GraphGeometry.IntersectSegments(a, b, c, d));
        GraphPoint expected = GraphGeometry.ContactPoint(a, b, c, d, SegmentIntersectionKind.Proper);
        GraphBridge bridge = Assert.Single(first.Bridges);
        Assert.Equal(expected, bridge.At);
        Assert.True(float.IsFinite(bridge.At.X) && float.IsFinite(bridge.At.Y));
        Assert.Equal(first.Bridges, reversed.Bridges);

        static UnifiedRouteResult Route(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
        {
            EdgeRouteRequest Request(string id, GraphPoint source, GraphPoint target, bool residual, int priority)
            {
                bool movesRight = target.X >= source.X;
                return new(
                    id,
                    $"{id}-source",
                    $"{id}-target",
                    new GraphRect(source.X, source.Y, 0f, 0f),
                    new GraphRect(target.X, target.Y, 0f, 0f),
                    GraphEdgeRouting.Straight,
                    [
                        new EdgePortCandidate(
                            movesRight ? HandleSide.Right : HandleSide.Left,
                            movesRight ? HandleSide.Left : HandleSide.Right,
                            0
                        ),
                    ],
                    residual,
                    priority
                )
                {
                    SourcePort = source,
                    TargetPort = target,
                };
            }

            return UnifiedEdgeRouter.Compute([Request("accepted", a, b, false, 10), Request("residual", c, d, true, 1)], [], 0f);
        }
    }

    // Production mutation caught: the router's seen set used rounded bridge coordinates and
    // collapsed two exact same-edge-pair contacts whose display GraphPoints are equal.
    [Fact]
    public void RouterRetainsTwoExactContactsWithEqualDisplayPointsMutation()
    {
        GraphPoint x0y0 = new(Float(1199570954), Float(1199570954));
        float unit = MathF.BitIncrement(x0y0.X) - x0y0.X;
        var a = new GraphPoint(x0y0.X - (3f * unit), x0y0.Y);
        var b = new GraphPoint(x0y0.X + unit, x0y0.Y + unit);
        var e = new GraphPoint(x0y0.X - (2f * unit), x0y0.Y);
        var c = x0y0;
        var d = new GraphPoint(x0y0.X, x0y0.Y + unit);

        IReadOnlyList<GraphBridge> forward = Build([a, b, e], [c, d]);
        IReadOnlyList<GraphBridge> reversed = Build([e, b, a], [d, c]);

        Assert.Equal(2, forward.Count);
        Assert.Equal(forward[0], forward[1]);
        Assert.Equal(forward, reversed);

        static IReadOnlyList<GraphBridge> Build(IReadOnlyList<GraphPoint> accepted, IReadOnlyList<GraphPoint> residual)
        {
            EdgeRouteRequest Request(string id, bool isResidual, int priority) =>
                new(
                    id,
                    $"{id}-source",
                    $"{id}-target",
                    new GraphRect(0f, 0f, 0f, 0f),
                    new GraphRect(0f, 0f, 0f, 0f),
                    GraphEdgeRouting.Straight,
                    [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                    isResidual,
                    priority
                );
            var chosen = new (EdgeRouteRequest Request, EdgeRoute Route)[]
            {
                (
                    Request("accepted", false, 10),
                    new EdgeRoute("accepted", accepted, HandleSide.Right, HandleSide.Left, GraphEdgeRouting.Straight, 0, 1, 1f)
                ),
                (
                    Request("residual", true, 1),
                    new EdgeRoute("residual", residual, HandleSide.Bottom, HandleSide.Top, GraphEdgeRouting.Straight, 0, 0, 1f)
                ),
            };
            int candidates = 0;
            return UnifiedEdgeRouter.BuildBridges(chosen, 6f, ref candidates);
        }

        static float Float(int bits) => BitConverter.Int32BitsToSingle(bits);
    }

    // Production mutation caught: exact-only bridge matching rejects a deterministic mark whose
    // serialized point differs from the rendered crossing by the specified 1e-3 tolerance.
    [Fact]
    public void ValidatorMatchesOneBridgeAtTheOneMilligraphUnitTolerance()
    {
        var graph = CrossingGraph();
        graph.Edges["over"]!.BridgeMarks = [new GraphBridge("over", "under", new GraphPoint(50.001f, 50.001f), 6f)];
        var overBefore = graph.PolylineFor(graph.Edges["over"]!).ToArray();
        var underBefore = graph.PolylineFor(graph.Edges["under"]!).ToArray();

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.Bridges);
        Assert.Equal(0, metrics.UnmarkedCrossings);
        Assert.Equal(overBefore, graph.PolylineFor(graph.Edges["over"]!));
        Assert.Equal(underBefore, graph.PolylineFor(graph.Edges["under"]!));
    }

    // Production mutation caught: accepting the first matching mark and ignoring mark cardinality
    // hides both duplicate marks and unrelated extras from the authoritative diagnostics.
    [Fact]
    public void ValidatorReportsExtraAndDuplicateBridgeMarks()
    {
        var extra = CrossingGraph();
        extra.Edges["over"]!.BridgeMarks =
        [
            new GraphBridge("over", "under", new GraphPoint(50f, 50f), 6f),
            new GraphBridge("over", "under", new GraphPoint(80f, 80f), 6f),
        ];
        var duplicate = CrossingGraph();
        duplicate.Edges["over"]!.BridgeMarks =
        [
            new GraphBridge("over", "under", new GraphPoint(50f, 50f), 6f),
            new GraphBridge("over", "under", new GraphPoint(50f, 50f), 6f),
        ];

        var extraMetrics = extra.ValidateGeometry();
        var duplicateMetrics = duplicate.ValidateGeometry();

        Assert.Equal((1, 2, 1), (extraMetrics.Crossings, extraMetrics.Bridges, extraMetrics.UnmarkedCrossings));
        Assert.Equal((1, 2, 1), (duplicateMetrics.Crossings, duplicateMetrics.Bridges, duplicateMetrics.UnmarkedCrossings));
        Assert.Single(extraMetrics.Issues, issue => issue.Kind == GraphGeometryIssueKind.UnmarkedCrossing);
        Assert.Single(duplicateMetrics.Issues, issue => issue.Kind == GraphGeometryIssueKind.UnmarkedCrossing);
    }

    // Production mutation caught: reusing one nearby bridge mark for two same-pair crossings lets
    // both contacts appear marked instead of consuming the mark one-to-one.
    [Fact]
    public void ValidatorConsumesOneNearbyBridgeForOnlyOneOfTwoSamePairCrossings()
    {
        var graph = CrossingGraph(
            [new GraphPoint(-1f, 0f), new GraphPoint(1f, 0f)],
            [new GraphPoint(0f, -1f), new GraphPoint(0f, 1f), new GraphPoint(0.0008f, -1f)]
        );
        graph.Edges["over"]!.BridgeMarks = [new GraphBridge("over", "under", new GraphPoint(0.0002f, 0f), 6f)];

        var metrics = graph.ValidateGeometry();

        Assert.Equal((2, 1, 1), (metrics.Crossings, metrics.Bridges, metrics.UnmarkedCrossings));
        Assert.Single(metrics.Issues, issue => issue.Kind == GraphGeometryIssueKind.UnmarkedCrossing);
    }

    // Production mutation caught: greedy nearest-mark consumption assigns 0.0006 to the x=0
    // contact, stranding x=0.0015 even though assigning -0.0007 first yields a complete bijection.
    [Fact]
    public void ValidatorFindsMaximumDeterministicBridgeBijection()
    {
        var graph = CrossingGraph(
            [new GraphPoint(-1f, 0f), new GraphPoint(1f, 0f)],
            [new GraphPoint(0f, -1f), new GraphPoint(0f, 1f), new GraphPoint(0.003f, -1f)]
        );
        graph.Edges["over"]!.BridgeMarks =
        [
            new GraphBridge("over", "under", new GraphPoint(0.0006f, 0f), 6f),
            new GraphBridge("over", "under", new GraphPoint(-0.0007f, 0f), 6f),
        ];

        var first = graph.ValidateGeometry();
        var second = graph.ValidateGeometry();

        Assert.Equal((2, 2, 0), (first.Crossings, first.Bridges, first.UnmarkedCrossings));
        Assert.Equal(
            (first.Crossings, first.Bridges, first.UnmarkedCrossings),
            (second.Crossings, second.Bridges, second.UnmarkedCrossings)
        );
        Assert.Empty(first.Issues);
        Assert.Empty(second.Issues);
    }

    // Production mutation caught: removing the final bridge overlay paints both semantic strokes
    // straight through the crossing instead of masking the under-edge and arcing only the over-edge.
    [Fact]
    public void RendererAddsAVisualArcOnlyForTheOverEdgeWithoutMutatingSemanticPaths()
    {
        var plain = CrossingGraph();
        var bridged = CrossingGraph();
        bridged.Edges["over"]!.BridgeMarks = [new GraphBridge("over", "under", new GraphPoint(50f, 50f), 6f)];
        var overBefore = bridged.PolylineFor(bridged.Edges["over"]!).ToArray();
        var underBefore = bridged.PolylineFor(bridged.Edges["under"]!).ToArray();
        var plainContext = new RecordingDrawingContext();
        var bridgedContext = new RecordingDrawingContext();

        VisualTreeRenderer.Render(plain, plainContext, 400, 300);
        VisualTreeRenderer.Render(bridged, bridgedContext, 400, 300);

        Assert.Equal(plainContext.PathPoints.Count + 2, bridgedContext.PathPoints.Count);
        Assert.Contains(bridgedContext.PathPointCounts, count => count == 3);
        Assert.Equal(overBefore, bridged.PolylineFor(bridged.Edges["over"]!));
        Assert.Equal(underBefore, bridged.PolylineFor(bridged.Edges["under"]!));
    }

    // Production mutation caught: treating a PlanarEmbedding self-loop as an ordinary source-to-
    // target request collapses it through its own node instead of reserving a deterministic side loop.
    [Fact]
    public void SelfLoopMetadataRoutesOneDedicatedExteriorSideLoop()
    {
        var node = new GraphRect(0f, 0f, 40f, 40f);
        var request = new EdgeRouteRequest(
            "loop",
            "node",
            "node",
            node,
            node,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Bottom, 0)],
            IsResidual: false,
            SemanticPriority: 0
        )
        {
            IsSelfLoop = true,
        };

        var first = UnifiedEdgeRouter.Compute([request], [node], 6f);
        var second = UnifiedEdgeRouter.Compute([request], [node], 6f);

        Assert.Equal(
            [
                new GraphPoint(40f, 20f),
                new GraphPoint(52f, 20f),
                new GraphPoint(52f, 52f),
                new GraphPoint(20f, 52f),
                new GraphPoint(20f, 40f),
            ],
            Assert.Single(first.Routes).Points
        );
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            second.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
        Assert.Empty(first.Bridges);
    }

    // Production mutation caught: including a deferred accepted self-loop in generic accepted
    // recovery publishes one baseline route and then appends the same EdgeId again in the loop phase.
    [Fact]
    public void AcceptedSelfLoopPublishesExactlyOneUniqueRouteWithCleanMetrics()
    {
        var node = new GraphRect(0f, 0f, 40f, 40f);
        var request = new EdgeRouteRequest(
            "accepted-loop",
            "node",
            "node",
            node,
            node,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Bottom, 0)],
            false,
            10
        )
        {
            IsPlanarAccepted = true,
            IsSelfLoop = true,
        };

        var result = UnifiedEdgeRouter.Compute([request], [node], 6f);

        Assert.Null(result.Failure);
        var route = Assert.Single(result.Routes);
        Assert.Equal("accepted-loop", route.EdgeId);
        Assert.Equal(result.Routes.Count, result.Routes.Select(item => item.EdgeId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(0, route.Crossings);
        Assert.Equal((0, 0), (result.Diagnostics.RipUps, result.Diagnostics.ComponentExpansionRetries));
        Assert.Empty(result.FailureDetails);
        Assert.Empty(result.Bridges);
    }

    // Production mutation caught: hard-coding every loop as Right-to-Bottom sends Left-to-Top's
    // literal (0,20)->(52,20) segment through the node and mishandles the other side combinations.
    [Fact]
    public void SelfLoopUsesExteriorSideAwareGeometryForAllSixteenSidePairs()
    {
        var node = new GraphRect(0f, 0f, 40f, 40f);
        var innerNode = new GraphRect(1f, 1f, 38f, 38f);
        GraphPoint Port(HandleSide side) =>
            side switch
            {
                HandleSide.Left => new GraphPoint(0f, 20f),
                HandleSide.Right => new GraphPoint(40f, 20f),
                HandleSide.Top => new GraphPoint(20f, 0f),
                _ => new GraphPoint(20f, 40f),
            };

        foreach (HandleSide sourceSide in Enum.GetValues<HandleSide>())
        {
            foreach (HandleSide targetSide in Enum.GetValues<HandleSide>())
            {
                var request = new EdgeRouteRequest(
                    $"loop-{sourceSide}-{targetSide}",
                    "node",
                    "node",
                    node,
                    node,
                    GraphEdgeRouting.Step,
                    [new EdgePortCandidate(sourceSide, targetSide, 0)],
                    false,
                    0
                )
                {
                    IsSelfLoop = true,
                };

                var route = Assert.Single(UnifiedEdgeRouter.Compute([request], [node], 6f).Routes);

                Assert.Equal(Port(sourceSide), route.Points[0]);
                Assert.Equal(Port(targetSide), route.Points[^1]);
                for (int segment = 1; segment < route.Points.Count; segment++)
                {
                    Assert.False(
                        GraphGeometry.SegmentIntersectsRect(route.Points[segment - 1], route.Points[segment], innerNode),
                        $"{sourceSide}->{targetSide} segment {segment} entered the node interior."
                    );
                }
                if (sourceSide == HandleSide.Left && targetSide == HandleSide.Top)
                {
                    Assert.Equal(
                        [
                            new GraphPoint(0f, 20f),
                            new GraphPoint(-12f, 20f),
                            new GraphPoint(-12f, -12f),
                            new GraphPoint(20f, -12f),
                            new GraphPoint(20f, 0f),
                        ],
                        route.Points
                    );
                }
            }
        }
    }

    // Production mutation caught: shrinking later same-side lobes toward the grown node while
    // expanding their tangent span makes the third feasible loop intersect the first two and vanish.
    [Theory]
    [InlineData(HandleSide.Right)]
    [InlineData(HandleSide.Left)]
    [InlineData(HandleSide.Top)]
    [InlineData(HandleSide.Bottom)]
    public void ThreeSameSideSelfLoopsUseDistinctDeterministicExteriorLobes(HandleSide side)
    {
        var node = new GraphRect(0f, 0f, 40f, 40f);
        var innerNode = new GraphRect(1f, 1f, 38f, 38f);
        GraphPoint port = side switch
        {
            HandleSide.Left => new GraphPoint(0f, 20f),
            HandleSide.Right => new GraphPoint(40f, 20f),
            HandleSide.Top => new GraphPoint(20f, 0f),
            _ => new GraphPoint(20f, 40f),
        };
        GraphPoint normal = side switch
        {
            HandleSide.Left => new GraphPoint(-1f, 0f),
            HandleSide.Right => new GraphPoint(1f, 0f),
            HandleSide.Top => new GraphPoint(0f, -1f),
            _ => new GraphPoint(0f, 1f),
        };
        EdgeRouteRequest Request(string id) =>
            new(id, "node", "node", node, node, GraphEdgeRouting.Step, [new EdgePortCandidate(side, side, 0)], false, 0)
            {
                IsSelfLoop = true,
            };

        var first = UnifiedEdgeRouter.Compute([Request("same-c"), Request("same-a"), Request("same-b")], [node], 6f);
        var reversed = UnifiedEdgeRouter.Compute([Request("same-b"), Request("same-c"), Request("same-a")], [node], 6f);

        Assert.Equal(3, first.Routes.Count);
        Assert.Null(first.Failure);
        Assert.Empty(first.FailureDetails);
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            reversed.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
        Assert.All(
            first.Routes,
            route =>
            {
                Assert.Equal(port, route.Points[0]);
                Assert.Equal(port, route.Points[^1]);
                GraphPoint firstLeg = new(route.Points[1].X - route.Points[0].X, route.Points[1].Y - route.Points[0].Y);
                GraphPoint lastLeg = new(route.Points[^2].X - route.Points[^1].X, route.Points[^2].Y - route.Points[^1].Y);
                Assert.True((firstLeg.X * normal.X) + (firstLeg.Y * normal.Y) > GraphGeometry.Epsilon);
                Assert.True((lastLeg.X * normal.X) + (lastLeg.Y * normal.Y) > GraphGeometry.Epsilon);
                for (int segment = 1; segment < route.Points.Count; segment++)
                {
                    Assert.False(
                        GraphGeometry.SegmentIntersectsRect(route.Points[segment - 1], route.Points[segment], innerNode)
                    );
                }
            }
        );
        foreach (
            var pair in first.Routes.SelectMany((route, index) => first.Routes.Skip(index + 1).Select(other => (route, other)))
        )
        {
            Assert.DoesNotContain(
                GraphGeometry.PolylineIntersections(pair.route.Points, pair.other.Points),
                intersection => intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
            );
        }
    }

    // Production mutation caught: offsetting each self-loop's diagonal entry by its slot makes the
    // (52,20)->(52,52) first loop cross the (40,20)->(58,26) second-loop entry, and never checks obstacles.
    [Fact]
    public void MultipleSelfLoopsUseStableDistinctExteriorSlots()
    {
        var node = new GraphRect(0f, 0f, 40f, 40f);
        var blocker = new GraphRect(50f, 34f, 4f, 4f);
        EdgeRouteRequest Request(string id) =>
            new(
                id,
                "node",
                "node",
                node,
                node,
                GraphEdgeRouting.Step,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Bottom, 0)],
                false,
                0
            )
            {
                IsSelfLoop = true,
            };

        var first = UnifiedEdgeRouter.Compute([Request("loop-c"), Request("loop-a"), Request("loop-b")], [node, blocker], 6f);
        var second = UnifiedEdgeRouter.Compute([Request("loop-b"), Request("loop-c"), Request("loop-a")], [blocker, node], 6f);

        Assert.Equal(3, first.Routes.Count);
        Assert.All(
            first.Routes,
            route =>
            {
                Assert.Equal(new GraphPoint(40f, 20f), route.Points[0]);
                Assert.Equal(new GraphPoint(20f, 40f), route.Points[^1]);
                Assert.False(GraphGeometry.PolylineIntersectsRect(route.Points, blocker));
            }
        );
        foreach (
            var pair in first.Routes.SelectMany((route, index) => first.Routes.Skip(index + 1).Select(other => (route, other)))
        )
        {
            Assert.DoesNotContain(
                GraphGeometry.PolylineIntersections(pair.route.Points, pair.other.Points),
                intersection => intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
            );
        }
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            second.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
    }

    // Production mutation caught: accepting a self-loop after exhausting the finite slot set, or
    // omitting it without a structured detail, hides an obstacle-blocked routing failure.
    [Fact]
    public void SelfLoopWithNoExteriorSlotIsOmittedWithBoundedStructuredFailure()
    {
        var node = new GraphRect(0f, 0f, 40f, 40f);
        var blockers = new[]
        {
            new GraphRect(-100f, -20f, 240f, 10f),
            new GraphRect(-100f, 50f, 240f, 10f),
            new GraphRect(-20f, -100f, 10f, 240f),
            new GraphRect(50f, -100f, 10f, 240f),
        };
        var request = new EdgeRouteRequest(
            "blocked-loop",
            "node",
            "node",
            node,
            node,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Bottom, 0)],
            false,
            0
        )
        {
            IsSelfLoop = true,
        };

        var result = UnifiedEdgeRouter.Compute([request], [node, .. blockers], 6f);

        Assert.Empty(result.Routes);
        var detail = Assert.Single(result.FailureDetails);
        Assert.Equal("blocked-loop", detail.EdgeId);
        Assert.Equal("No deterministic side-loop slot passed exact obstacle and edge validation.", detail.Reason);
        Assert.Equal(0, detail.LocalRound);
        Assert.False(detail.ExpansionRetried);
        Assert.Equal("No valid route for: blocked-loop", result.Failure);
    }

    // Production mutation caught: deleting deterministic local rerouting makes rip-up merely drop
    // the lower-priority planar neighbour instead of retaining both routes on newly feasible geometry.
    [Fact]
    public void PlanarRipUpReroutesAndRetainsTheRemovedNeighbour()
    {
        var left = new GraphRect(-140f, -20f, 40f, 40f);
        var right = new GraphRect(100f, -20f, 40f, 40f);
        var top = new GraphRect(-20f, -140f, 40f, 40f);
        var bottom = new GraphRect(-20f, 100f, 40f, 40f);
        var horizontal = new EdgeRouteRequest(
            "horizontal",
            "left",
            "right",
            left,
            right,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            false,
            100
        )
        {
            IsPlanarAccepted = true,
        };
        var vertical = new EdgeRouteRequest(
            "vertical",
            "top",
            "bottom",
            top,
            bottom,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            false,
            0
        )
        {
            IsPlanarAccepted = true,
        };

        var first = UnifiedEdgeRouter.Compute([vertical, horizontal], [bottom, left, top, right], 6f);
        var second = UnifiedEdgeRouter.Compute([horizontal, vertical], [right, top, left, bottom], 6f);

        Assert.Equal(2, first.Routes.Count);
        Assert.Null(first.Failure);
        Assert.Equal(1, first.Diagnostics.RipUps);
        Assert.Empty(first.FailureDetails);
        Assert.Equal(2, first.Routes.Single(route => route.EdgeId == "horizontal").Points.Count);
        Assert.True(first.Routes.Single(route => route.EdgeId == "vertical").Points.Count > 2);
        Assert.DoesNotContain(
            GraphGeometry.PolylineIntersections(
                first.Routes.Single(route => route.EdgeId == "horizontal").Points,
                first.Routes.Single(route => route.EdgeId == "vertical").Points
            ),
            intersection => intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
        );
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            second.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
    }

    [Fact]
    public void EqualBoundedReroutabilityPreservesTheHigherPriorityRouteMutation()
    {
        var left = new GraphRect(-140f, -20f, 40f, 40f);
        var right = new GraphRect(100f, -20f, 40f, 40f);
        var top = new GraphRect(-20f, -140f, 40f, 40f);
        var bottom = new GraphRect(-20f, 100f, 40f, 40f);
        EdgeRouteRequest Request(
            string id,
            string sourceId,
            string targetId,
            GraphRect source,
            GraphRect target,
            HandleSide sourceSide,
            HandleSide targetSide,
            int priority
        ) =>
            new(
                id,
                sourceId,
                targetId,
                source,
                target,
                GraphEdgeRouting.Step,
                [new EdgePortCandidate(sourceSide, targetSide, 0)],
                false,
                priority
            )
            {
                IsPlanarAccepted = true,
            };
        var horizontal = Request("horizontal", "left", "right", left, right, HandleSide.Right, HandleSide.Left, 100);
        var vertical = Request("vertical", "top", "bottom", top, bottom, HandleSide.Bottom, HandleSide.Top, 0);

        UnifiedRouteResult result = UnifiedEdgeRouter.Compute([vertical, horizontal], [bottom, left, top, right], 6f);

        Assert.Equal(2, result.Routes.Count);
        Assert.Null(result.Failure);
        Assert.Equal(1, result.Diagnostics.RipUps);
        Assert.Empty(result.FailureDetails);
        Assert.Equal(2, result.Routes.Single(route => route.EdgeId == "horizontal").Points.Count);
        Assert.True(result.Routes.Single(route => route.EdgeId == "vertical").Points.Count > 2);
        Assert.DoesNotContain(
            GraphGeometry.PolylineIntersections(
                result.Routes.Single(route => route.EdgeId == "horizontal").Points,
                result.Routes.Single(route => route.EdgeId == "vertical").Points
            ),
            intersection => intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
        );
    }

    [Fact]
    public void OnlyReroutableHigherPriorityRouteIsRippedUpMutation()
    {
        var left = new GraphRect(-140f, -20f, 40f, 40f);
        var right = new GraphRect(100f, -20f, 40f, 40f);
        var top = new GraphRect(-20f, -140f, 40f, 40f);
        var bottom = new GraphRect(-20f, 100f, 40f, 40f);
        EdgeRouteRequest horizontal = new(
            "horizontal",
            "left",
            "right",
            left,
            right,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            false,
            100
        )
        {
            IsPlanarAccepted = true,
        };
        EdgeRouteRequest vertical = new(
            "vertical",
            "top",
            "bottom",
            top,
            bottom,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            false,
            0
        )
        {
            IsPlanarAccepted = true,
        };

        UnifiedRouteResult first = UnifiedEdgeRouter.Compute([vertical, horizontal], [bottom, left, top, right], 6f);
        UnifiedRouteResult reversed = UnifiedEdgeRouter.Compute([horizontal, vertical], [right, top, left, bottom], 6f);

        Assert.Equal(2, first.Routes.Count);
        Assert.Null(first.Failure);
        Assert.Equal(1, first.Diagnostics.RipUps);
        Assert.True(first.Routes.Single(route => route.EdgeId == "horizontal").Points.Count > 2);
        Assert.Equal(2, first.Routes.Single(route => route.EdgeId == "vertical").Points.Count);
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            reversed.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
    }

    [Fact]
    public void NeitherStraightRouteIsReroutableSoLowerPriorityIsStructuredOmittedMutation()
    {
        var left = new GraphRect(-140f, -20f, 40f, 40f);
        var right = new GraphRect(100f, -20f, 40f, 40f);
        var top = new GraphRect(-20f, -140f, 40f, 40f);
        var bottom = new GraphRect(-20f, 100f, 40f, 40f);
        EdgeRouteRequest horizontal = new(
            "horizontal",
            "left",
            "right",
            left,
            right,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            false,
            100
        )
        {
            IsPlanarAccepted = true,
        };
        EdgeRouteRequest vertical = new(
            "vertical",
            "top",
            "bottom",
            top,
            bottom,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            false,
            0
        )
        {
            IsPlanarAccepted = true,
        };

        UnifiedRouteResult first = UnifiedEdgeRouter.Compute([vertical, horizontal], [bottom, left, top, right], 6f);
        UnifiedRouteResult reversed = UnifiedEdgeRouter.Compute([horizontal, vertical], [right, top, left, bottom], 6f);

        EdgeRoute retained = Assert.Single(first.Routes);
        Assert.Equal("horizontal", retained.EdgeId);
        UnifiedRouteFailure failure = Assert.Single(first.FailureDetails);
        Assert.Equal("vertical", failure.EdgeId);
        Assert.Equal(1, first.Diagnostics.RipUps);
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            reversed.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
        Assert.Equal(
            first.FailureDetails.Select(detail => (detail.EdgeId, detail.LocalRound, detail.ExpansionRetried)),
            reversed.FailureDetails.Select(detail => (detail.EdgeId, detail.LocalRound, detail.ExpansionRetried))
        );
    }

    // Production mutation caught: recording an accepted edge's candidate-phase failure only as a
    // string bypasses both bounded local rounds, the expansion attempt, and structured diagnostics.
    [Fact]
    public void AcceptedStraightCandidateFailureReceivesBoundedRecoveryAndStructuredDetail()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var blocker = new GraphRect(150f, -20f, 40f, 80f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        var request = new EdgeRouteRequest(
            "accepted-blocked",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            false,
            10
        )
        {
            IsPlanarAccepted = true,
        };

        var result = UnifiedEdgeRouter.Compute([request], [target, blocker, source], 6f);

        Assert.Empty(result.Routes);
        var failure = Assert.Single(result.FailureDetails);
        Assert.Equal(("accepted-blocked", 1, true), (failure.EdgeId, failure.LocalRound, failure.ExpansionRetried));
        Assert.Equal(1, result.Diagnostics.ComponentExpansionRetries);
    }

    // Production mutation caught: dropping an accepted route during shared-interior removal leaves
    // it outside the common repair machine even though a deterministic local detour can retain it.
    [Fact]
    public void AcceptedPostPackOmissionIsRecoveredWithoutSharedInterior()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        EdgeRouteRequest Request(string id, int priority) =>
            new(
                id,
                "source",
                "target",
                source,
                target,
                GraphEdgeRouting.Step,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                false,
                priority
            )
            {
                IsPlanarAccepted = true,
            };

        var result = UnifiedEdgeRouter.Compute([Request("accepted-low", 1), Request("accepted-high", 10)], [target, source], 6f);

        Assert.Equal(2, result.Routes.Count);
        Assert.Empty(result.FailureDetails);
        Assert.DoesNotContain(
            GraphGeometry.PolylineIntersections(
                result.Routes.Single(route => route.EdgeId == "accepted-high").Points,
                result.Routes.Single(route => route.EdgeId == "accepted-low").Points
            ),
            intersection => intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
        );
    }

    // Production mutation caught: maintaining separate string-only failure paths lets an accepted
    // request disappear without the structured failure required by the final route invariant.
    [Fact]
    public void EveryAbsentAcceptedRequestHasExactlyOneStructuredFailure()
    {
        var source = new GraphRect(0f, 0f, 40f, 40f);
        var blocker = new GraphRect(150f, -20f, 40f, 80f);
        var target = new GraphRect(320f, 0f, 40f, 40f);
        EdgeRouteRequest blocked = new(
            "blocked",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
            false,
            0
        )
        {
            IsPlanarAccepted = true,
        };
        EdgeRouteRequest retained = new(
            "retained",
            "source",
            "target",
            source,
            target,
            GraphEdgeRouting.Step,
            [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
            false,
            100
        )
        {
            IsPlanarAccepted = true,
        };

        var result = UnifiedEdgeRouter.Compute([blocked, retained], [source, blocker, target], 6f);
        string[] absentAccepted = new[] { blocked, retained }
            .Where(request => result.Routes.All(route => route.EdgeId != request.EdgeId))
            .Select(request => request.EdgeId)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(absentAccepted, result.FailureDetails.Select(failure => failure.EdgeId).Order(StringComparer.Ordinal));
        Assert.Equal(result.FailureDetails.Count, result.FailureDetails.Select(failure => failure.EdgeId).Distinct().Count());
    }

    // Production mutation caught: an unbounded conflict loop can remove more than eight routes in
    // one round or enter a third round instead of returning deterministic structured failures.
    [Fact]
    public void PlanarConflictRipUpUsesEightThenOneAcrossExactlyTwoLocalRounds()
    {
        var left = new GraphRect(-140f, -20f, 40f, 40f);
        var right = new GraphRect(100f, -20f, 40f, 40f);
        var obstacles = new List<GraphRect> { left, right };
        var requests = new List<EdgeRouteRequest>
        {
            new(
                "horizontal",
                "left",
                "right",
                left,
                right,
                GraphEdgeRouting.Straight,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                IsResidual: false,
                SemanticPriority: 100
            )
            {
                IsPlanarAccepted = true,
            },
        };
        for (int i = 0; i < 9; i++)
        {
            float x = -72f + (i * 18f);
            var top = new GraphRect(x - 1f, -121f, 2f, 2f);
            var bottom = new GraphRect(x - 1f, 119f, 2f, 2f);
            obstacles.Add(top);
            obstacles.Add(bottom);
            requests.Add(
                new EdgeRouteRequest(
                    $"vertical-{i}",
                    "top",
                    "bottom",
                    top,
                    bottom,
                    GraphEdgeRouting.Straight,
                    [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
                    IsResidual: false,
                    SemanticPriority: i
                )
                {
                    IsPlanarAccepted = true,
                }
            );
        }

        var result = UnifiedEdgeRouter.Compute(requests, obstacles, 6f);

        Assert.Equal(9, result.Diagnostics.RipUps);
        Assert.Equal(8, result.FailureDetails.Count(failure => failure.LocalRound == 1));
        Assert.Equal(1, result.FailureDetails.Count(failure => failure.LocalRound == 2));
        Assert.DoesNotContain(result.FailureDetails, failure => failure.LocalRound > 2);
        Assert.All(result.FailureDetails, failure => Assert.True(failure.ExpansionRetried));
        Assert.Equal(1, result.Diagnostics.ComponentExpansionRetries);
        Assert.Single(result.Routes);
        Assert.Equal("horizontal", result.Routes[0].EdgeId);
        Assert.Empty(result.Bridges);
    }

    // Production mutation caught: stopping after two eight-route removals can publish the remaining
    // accepted/accepted crossings when a conflict component contains more than sixteen neighbours.
    [Fact]
    public void DensePlanarConflictOmitsEveryUnresolvedEdgeAfterSixteenRipUpsAndOneExpansion()
    {
        var left = new GraphRect(-220f, -2f, 2f, 4f);
        var right = new GraphRect(218f, -2f, 2f, 4f);
        var obstacles = new List<GraphRect> { left, right };
        var requests = new List<EdgeRouteRequest>
        {
            new(
                "horizontal",
                "left",
                "right",
                left,
                right,
                GraphEdgeRouting.Straight,
                [new EdgePortCandidate(HandleSide.Right, HandleSide.Left, 0)],
                false,
                100
            )
            {
                IsPlanarAccepted = true,
            },
        };
        for (int index = 0; index < 18; index++)
        {
            float x = -153f + (index * 18f);
            var top = new GraphRect(x - 1f, -121f, 2f, 2f);
            var bottom = new GraphRect(x - 1f, 119f, 2f, 2f);
            obstacles.Add(top);
            obstacles.Add(bottom);
            requests.Add(
                new EdgeRouteRequest(
                    $"vertical-{index:00}",
                    "top",
                    "bottom",
                    top,
                    bottom,
                    GraphEdgeRouting.Straight,
                    [new EdgePortCandidate(HandleSide.Bottom, HandleSide.Top, 0)],
                    false,
                    index
                )
                {
                    IsPlanarAccepted = true,
                }
            );
        }

        var result = UnifiedEdgeRouter.Compute(requests, obstacles, 6f);

        Assert.Equal(16, result.Diagnostics.RipUps);
        Assert.Equal(1, result.Diagnostics.ComponentExpansionRetries);
        Assert.Equal(19, result.FailureDetails.Count);
        Assert.Equal(
            ["horizontal", .. Enumerable.Range(0, 18).Select(index => $"vertical-{index:00}")],
            result.FailureDetails.Select(failure => failure.EdgeId).Order(StringComparer.Ordinal)
        );
        Assert.All(result.FailureDetails, failure => Assert.True(failure.ExpansionRetried));
        Assert.DoesNotContain(result.FailureDetails, failure => failure.LocalRound > 2);
        Assert.Empty(result.Routes);
        Assert.Empty(result.Bridges);
    }

    // Production mutation caught: classifying the residual K3,3 edge as planar either rips it up
    // or leaves its one unavoidable crossing unmarked instead of producing one stable bridge.
    [Fact]
    public void K33ResidualEdgeHasExactlyOneMarkedCrossingDeterministically()
    {
        var points = new Dictionary<string, GraphPoint>(StringComparer.Ordinal)
        {
            ["u0"] = new(-100f, -40f),
            ["u1"] = new(20f, 8f),
            ["u2"] = new(-4f, 56f),
            ["v0"] = new(92f, -40f),
            ["v1"] = new(-28f, 32f),
            ["v2"] = new(20f, -16f),
        };
        var requests = new List<EdgeRouteRequest>();
        foreach (string source in new[] { "u0", "u1", "u2" })
        {
            foreach (string target in new[] { "v0", "v1", "v2" })
            {
                bool residual = source == "u2" && target == "v2";
                requests.Add(
                    FixedStraight(
                        $"{source}-{target}",
                        source,
                        target,
                        points[source],
                        points[target],
                        residual,
                        residual ? 0 : 10
                    )
                );
            }
        }
        var obstacles = points.Values.Select(PointObstacle).ToList();

        var first = UnifiedEdgeRouter.Compute(
            requests.AsEnumerable().Reverse().ToList(),
            obstacles.AsEnumerable().Reverse().ToList(),
            1f
        );
        var second = UnifiedEdgeRouter.Compute(requests, obstacles, 1f);

        Assert.Equal(9, first.Routes.Count);
        Assert.Equal(1, first.Routes.Sum(route => route.Crossings) / 2);
        Assert.Single(first.Bridges);
        Assert.Equal(first.Bridges, second.Bridges);
        Assert.Equal(
            first.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            second.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
    }

    [Fact]
    public void OrderedK36AcceptedBackboneKeepsEveryPublishedRouteMutation()
    {
        string[] sources = ["a", "b", "c"];
        string[] targets = Enumerable.Range(0, 6).Select(index => $"t{index}").ToArray();
        var edges = sources
            .SelectMany(source => targets.Select(target => new LayoutEdge(source, target) { Id = $"{source}-{target}" }))
            .ToArray();
        var layoutGraph = new LayoutGraph(
            sources.Concat(targets).Select(id => new LayoutNode(id, new GraphSize(40f, 20f))).ToArray(),
            edges,
            targets.Zip(targets.Skip(1), (before, after) => new LayoutOrderConstraint(before, after)).ToArray()
        );
        var layout = new OrganicLayout
        {
            Options = new OrganicLayoutOptions
            {
                HintOf = _ => OrganicLayoutHint.Cascade,
                PackingHintOf = _ => new OrganicIslandPackingHint(),
                TargetAspect = 1.25f,
            },
        }.Compute(layoutGraph);
        Assert.True(layout.Applied, layout.Refusal);

        Assert.All(
            layout.EdgeRouting.Values,
            metadata => Assert.True(metadata.IsPlanarAccepted ^ metadata.IsResidual || metadata.IsSelfLoop)
        );
        Assert.All(layout.EdgeRouting.Values, metadata => Assert.Empty(metadata.ParallelEdgeIds));

        var obstacles = layout.Positions.ToDictionary(
            pair => pair.Key,
            pair => new GraphRect(pair.Value.X, pair.Value.Y, 40f, 20f),
            StringComparer.Ordinal
        );
        var ports = Enum.GetValues<HandleSide>()
            .SelectMany(source => Enum.GetValues<HandleSide>().Select(target => new EdgePortCandidate(source, target, 0)))
            .ToArray();
        var requests = edges
            .Select(
                (edge, index) =>
                {
                    LayoutEdgeRoutingMetadata metadata = layout.EdgeRouting[edge.Id!];
                    return new EdgeRouteRequest(
                        edge.Id!,
                        edge.SourceId,
                        edge.TargetId,
                        obstacles[edge.SourceId],
                        obstacles[edge.TargetId],
                        GraphEdgeRouting.Auto,
                        ports,
                        metadata.IsResidual,
                        edges.Length - index
                    )
                    {
                        IsPlanarAccepted = metadata.IsPlanarAccepted,
                        SourceRotationIndex = metadata.SourceRotationIndex,
                        SourceRotationCount = metadata.SourceRotationCount,
                        TargetRotationIndex = metadata.TargetRotationIndex,
                        TargetRotationCount = metadata.TargetRotationCount,
                    };
                }
            )
            .ToArray();

        UnifiedRouteResult routed = UnifiedEdgeRouter.Compute(requests, obstacles.Values.ToArray(), 6f);
        UnifiedRouteResult reversed = UnifiedEdgeRouter.Compute(
            requests.Reverse().ToArray(),
            obstacles.Values.Reverse().ToArray(),
            6f
        );

        Assert.Equal(edges.Length, routed.Routes.Count);
        Assert.Empty(routed.FailureDetails);
        Assert.Equal(
            routed.Routes.Select(route => (route.EdgeId, route.Points.ToArray())),
            reversed.Routes.Select(route => (route.EdgeId, route.Points.ToArray()))
        );
        AssertNoAcceptedRequestCrossings(requests, routed.Routes);
        Assert.Equal(routed.Routes.Sum(route => route.Crossings) / 2, routed.Bridges.Count);

        NodeGraph forwardGraph = IntegratedGraph(reverse: false);
        NodeGraph reversedGraph = IntegratedGraph(reverse: true);
        var forwardRoutes = PublishedRoutes(forwardGraph);
        var reversedRoutes = PublishedRoutes(reversedGraph);
        Assert.Equal(forwardRoutes.Select(route => route.EdgeId), reversedRoutes.Select(route => route.EdgeId));
        for (int route = 0; route < forwardRoutes.Length; route++)
            Assert.Equal(forwardRoutes[route].Points, reversedRoutes[route].Points);
        Assert.Equal(forwardGraph.BridgesForValidation, reversedGraph.BridgesForValidation);
        Assert.Equal(edges.Length, forwardGraph.LastRoutingMetrics!.Routed);
        Assert.Equal(0, forwardGraph.LastRoutingMetrics.Occluded);
        Assert.Empty(forwardGraph.LastRoutingMetrics.WalledIn);
        GraphGeometryMetrics geometry = forwardGraph.ValidateGeometry();
        Assert.Equal(0, geometry.NodeOverlaps);
        Assert.Equal(0, geometry.FootprintOverlaps);
        Assert.Equal(0, geometry.EdgeNodeIntersections);
        Assert.Equal(0, geometry.EdgeOverlaps);
        Assert.Equal(geometry.Crossings, geometry.Bridges);
        Assert.Equal(0, geometry.UnmarkedCrossings);
        Assert.Empty(geometry.Issues);
        AssertNoAcceptedCrossings(forwardGraph);

        NodeGraph IntegratedGraph(bool reverse)
        {
            var graph = new NodeGraph
            {
                Width = 2400,
                Height = 1600,
                IsVisualNode = true,
                Options = { Edges = { RouteAroundObstacles = true } },
            };
            graph.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 2400, 1600));
            IEnumerable<string> nodeIds = reverse ? sources.Concat(targets).Reverse() : sources.Concat(targets);
            foreach (string id in nodeIds)
            {
                graph.Nodes.Add(
                    new GraphNode
                    {
                        Id = id,
                        Width = 40f,
                        Height = 20f,
                        Shape = GraphShape.Rectangle,
                        EdgeAttachment = EdgeAttachment.Perimeter,
                    }
                );
            }
            IEnumerable<LayoutEdge> graphEdges = reverse ? edges.Reverse() : edges;
            foreach (LayoutEdge edge in graphEdges)
            {
                graph.Edges.Add(
                    new GraphEdge
                    {
                        Id = edge.Id!,
                        SourceId = edge.SourceId,
                        TargetId = edge.TargetId,
                        Routing = GraphEdgeRouting.Auto,
                    }
                );
            }
            LayoutResult applied = graph.ApplyLayout(new FixedResultLayout(layout));
            Assert.True(applied.Applied, applied.Refusal);
            graph.EnsureEdgesRouted();
            return graph;
        }

        static (string EdgeId, GraphPoint[] Points)[] PublishedRoutes(NodeGraph graph) =>
            graph
                .Edges.OrderBy(edge => edge.Id, StringComparer.Ordinal)
                .Select(edge => (edge.Id, graph.PolylineFor(edge).ToArray()))
                .ToArray();

        static void AssertNoAcceptedCrossings(NodeGraph graph)
        {
            GraphEdge[] accepted = graph
                .Edges.Where(edge => edge.IsPlanarAcceptedRoute && !edge.IsResidualRoute)
                .OrderBy(edge => edge.Id, StringComparer.Ordinal)
                .ToArray();
            for (int first = 0; first < accepted.Length; first++)
            for (int second = first + 1; second < accepted.Length; second++)
            {
                Assert.DoesNotContain(
                    GraphGeometry.PolylineIntersections(graph.PolylineFor(accepted[first]), graph.PolylineFor(accepted[second])),
                    intersection =>
                        intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
                );
            }
        }

        static void AssertNoAcceptedRequestCrossings(IReadOnlyList<EdgeRouteRequest> requests, IReadOnlyList<EdgeRoute> routes)
        {
            var accepted = requests
                .Where(request => request.IsPlanarAccepted && !request.IsResidual)
                .Select(request => request.EdgeId)
                .ToHashSet(StringComparer.Ordinal);
            for (int first = 0; first < routes.Count; first++)
            for (int second = first + 1; second < routes.Count; second++)
            {
                if (!accepted.Contains(routes[first].EdgeId) || !accepted.Contains(routes[second].EdgeId))
                    continue;
                Assert.DoesNotContain(
                    GraphGeometry.PolylineIntersections(routes[first].Points, routes[second].Points),
                    intersection =>
                        intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
                );
            }
        }
    }

    [Fact]
    public void RenderedBridgeBuilderUsesTheExactTessellatedCrossingMutation()
    {
        var graph = new NodeGraph
        {
            Width = 300,
            Height = 260,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 300, 260));
        graph.Nodes.Add(Node("curve-a", -40f, -20f));
        graph.Nodes.Add(Node("curve-b", 200f, -20f));
        graph.Nodes.Add(Node("line-a", 40f, -60f));
        graph.Nodes.Add(Node("line-b", 40f, 220f));
        GraphEdge curve = Edge(
            "curve",
            "curve-a",
            "curve-b",
            new FixedCubicRouter(
                new GraphPoint(0f, 0f),
                new GraphPoint(0f, 220f),
                new GraphPoint(200f, 160f),
                new GraphPoint(200f, 0f)
            )
        );
        curve.IsResidualRoute = true;
        curve.SemanticRoutingPriority = 2;
        graph.Edges.Add(curve);
        GraphEdge line = Edge(
            "line",
            "line-a",
            "line-b",
            new FixedLineRouter(new GraphPoint(60f, -20f), new GraphPoint(60f, 220f))
        );
        line.IsPlanarAcceptedRoute = true;
        line.SemanticRoutingPriority = 1;
        graph.Edges.Add(line);

        GraphGeometryMetrics without = graph.ValidateGeometry();
        GraphGeometryIssue missing = Assert.Single(
            without.Issues,
            issue => issue.Kind == GraphGeometryIssueKind.UnmarkedCrossing
        );
        GraphBridge bridge = Assert.Single(GraphGeometryValidator.BuildRenderedBridges(graph, 6f));
        Assert.Equal(missing.At, bridge.At);

        graph.Edges[bridge.OverEdgeId]!.BridgeMarks = [bridge];
        GraphGeometryMetrics marked = graph.ValidateGeometry();
        Assert.Equal(1, marked.Crossings);
        Assert.Equal(1, marked.Bridges);
        Assert.Equal(0, marked.UnmarkedCrossings);
    }

    [Fact]
    public void RenderedBridgeBuilderMarksResidualEndpointOnInteriorMutation()
    {
        var graph = new NodeGraph
        {
            Width = 300,
            Height = 260,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 300, 260));
        graph.Nodes.Add(Node("horizontal-a", -40f, -20f));
        graph.Nodes.Add(Node("horizontal-b", 200f, -20f));
        graph.Nodes.Add(Node("vertical-a", 40f, -60f));
        graph.Nodes.Add(Node("vertical-b", 40f, 220f));
        GraphEdge accepted = Edge(
            "accepted",
            "horizontal-a",
            "horizontal-b",
            new FixedLineRouter(new GraphPoint(0f, 50f), new GraphPoint(100f, 50f))
        );
        accepted.IsPlanarAcceptedRoute = true;
        graph.Edges.Add(accepted);
        GraphEdge residual = Edge(
            "residual",
            "vertical-a",
            "vertical-b",
            new FixedLineRouter(new GraphPoint(50f, 0f), new GraphPoint(50f, 50f))
        );
        residual.IsResidualRoute = true;
        graph.Edges.Add(residual);

        GraphGeometryMetrics without = graph.ValidateGeometry();
        Assert.Equal(1, without.Crossings);
        Assert.Equal(1, without.UnmarkedCrossings);
        GraphBridge bridge = Assert.Single(GraphGeometryValidator.BuildRenderedBridges(graph, 6f));
        Assert.Equal(new GraphPoint(50f, 50f), bridge.At);

        graph.Edges[bridge.OverEdgeId]!.BridgeMarks = [bridge];
        GraphGeometryMetrics marked = graph.ValidateGeometry();
        Assert.Equal(1, marked.Crossings);
        Assert.Equal(1, marked.Bridges);
        Assert.Equal(0, marked.UnmarkedCrossings);
    }

    // Production mutation caught: allowing proper intersections between accepted routes makes a
    // planar 3x3 grid report a crossing or bridge despite its literal crossing-free embedding.
    [Fact]
    public void PlanarThreeByThreeGridHasZeroCrossingsAndZeroBridges()
    {
        var points = new Dictionary<string, GraphPoint>(StringComparer.Ordinal);
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 3; column++)
            points[$"n{row}{column}"] = new GraphPoint(column * 80f, row * 80f);
        var requests = new List<EdgeRouteRequest>();
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                if (column < 2)
                    requests.Add(
                        FixedStraight(
                            $"h{row}{column}",
                            $"n{row}{column}",
                            $"n{row}{column + 1}",
                            points[$"n{row}{column}"],
                            points[$"n{row}{column + 1}"],
                            false,
                            0
                        )
                    );
                if (row < 2)
                    requests.Add(
                        FixedStraight(
                            $"v{row}{column}",
                            $"n{row}{column}",
                            $"n{row + 1}{column}",
                            points[$"n{row}{column}"],
                            points[$"n{row + 1}{column}"],
                            false,
                            0
                        )
                    );
            }
        }

        var result = UnifiedEdgeRouter.Compute(requests, points.Values.Select(PointObstacle).ToList(), 1f);

        Assert.Equal(12, result.Routes.Count);
        Assert.Equal(0, result.Routes.Sum(route => route.Crossings) / 2);
        Assert.Empty(result.Bridges);
        Assert.Empty(result.FailureDetails);
    }

    private static EdgeRouteRequest FixedStraight(
        string edgeId,
        string sourceId,
        string targetId,
        GraphPoint source,
        GraphPoint target,
        bool residual,
        int priority
    )
    {
        float dx = target.X - source.X;
        float dy = target.Y - source.Y;
        HandleSide sourceSide =
            MathF.Abs(dx) >= MathF.Abs(dy)
                ? (dx >= 0f ? HandleSide.Right : HandleSide.Left)
                : (dy >= 0f ? HandleSide.Bottom : HandleSide.Top);
        HandleSide targetSide = sourceSide switch
        {
            HandleSide.Left => HandleSide.Right,
            HandleSide.Right => HandleSide.Left,
            HandleSide.Top => HandleSide.Bottom,
            _ => HandleSide.Top,
        };
        return new EdgeRouteRequest(
            edgeId,
            sourceId,
            targetId,
            PointObstacle(source),
            PointObstacle(target),
            GraphEdgeRouting.Straight,
            [new EdgePortCandidate(sourceSide, targetSide, 0)],
            residual,
            priority
        )
        {
            SourcePort = source,
            TargetPort = target,
            IsPlanarAccepted = !residual,
        };
    }

    private static GraphRect PointObstacle(GraphPoint point) => new(point.X - 1f, point.Y - 1f, 2f, 2f);

    private static NodeGraph CrossingGraph()
    {
        var graph = new NodeGraph
        {
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 400, 300));
        graph.Nodes.Add(Node("a", 200f, -100f));
        graph.Nodes.Add(Node("b", 300f, -100f));
        graph.Nodes.Add(Node("c", 200f, 200f));
        graph.Nodes.Add(Node("d", 300f, 200f));
        graph.Edges.Add(Edge("over", "a", "b", new FixedLineRouter(new(0f, 50f), new(100f, 50f))));
        graph.Edges.Add(Edge("under", "c", "d", new FixedLineRouter(new(50f, 0f), new(50f, 100f))));
        return graph;
    }

    private static NodeGraph CrossingGraph(IReadOnlyList<GraphPoint> over, IReadOnlyList<GraphPoint> under)
    {
        var graph = new NodeGraph
        {
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 400, 300));
        graph.Nodes.Add(Node("a", 200f, -100f));
        graph.Nodes.Add(Node("b", 300f, -100f));
        graph.Nodes.Add(Node("c", 200f, 200f));
        graph.Nodes.Add(Node("d", 300f, 200f));
        graph.Edges.Add(Edge("over", "a", "b", new FixedPolylineRouter(over)));
        graph.Edges.Add(Edge("under", "c", "d", new FixedPolylineRouter(under)));
        return graph;
    }

    private static GraphNode Node(string id, float x, float y)
    {
        var node = new GraphNode
        {
            Id = id,
            X = x,
            Y = y,
            Width = 40f,
            Height = 40f,
        };
        node.Handles.Add(
            new GraphHandle
            {
                Id = "out",
                Kind = HandleKind.Source,
                Side = HandleSide.Right,
            }
        );
        node.Handles.Add(
            new GraphHandle
            {
                Id = "in",
                Kind = HandleKind.Target,
                Side = HandleSide.Left,
            }
        );
        return node;
    }

    private static GraphEdge Edge(string id, string source, string target, IEdgeRouter router) =>
        new()
        {
            Id = id,
            SourceId = source,
            TargetId = target,
            SourceHandleId = "out",
            TargetHandleId = "in",
            CustomRouter = router,
        };

    private sealed class FixedLineRouter(GraphPoint start, GraphPoint end) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, start));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, end));
            return path;
        }
    }

    private sealed class FixedCubicRouter(GraphPoint start, GraphPoint control1, GraphPoint control2, GraphPoint end)
        : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context) => BezierEdgeRouter.BuildCubic(start, control1, control2, end);
    }

    private sealed class FixedResultLayout(LayoutResult result) : IGraphLayout
    {
        public LayoutResult Compute(LayoutGraph graph) => result;
    }

    private sealed class FixedPolylineRouter(IReadOnlyList<GraphPoint> points) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, points[0]));
            foreach (GraphPoint point in points.Skip(1))
                path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, point));
            return path;
        }
    }
}
