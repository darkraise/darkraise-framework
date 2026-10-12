namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicLayoutTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static GraphPoint Centre(LayoutResult r, string id) => new(r.Positions[id].X + 20f, r.Positions[id].Y + 10f);

    private static OrganicLayout EqualCoordinateLayout() =>
        new()
        {
            Options = new()
            {
                HintOf = _ => OrganicLayoutHint.Cascade,
                PackingHintOf = _ => new OrganicIslandPackingHint(),
                LayerSpacing = 0f,
                NodeSpacing = 0f,
                MinimumGap = 0f,
            },
        };

    private static float Distance(GraphPoint a, GraphPoint b) =>
        MathF.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    [Fact]
    public void AChainCascadesIntoARow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var result = new OrganicLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(result.Positions["a"].Y, result.Positions["b"].Y);
        Assert.Equal(result.Positions["b"].Y, result.Positions["c"].Y);
        Assert.True(result.Positions["a"].X < result.Positions["b"].X && result.Positions["b"].X < result.Positions["c"].X);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void AnIslandOfOneBodyIsTheCascadeAlone()
    {
        // One source, everything private to it: the cascade's columns and rows, untouched by any
        // simulation — a at r's row a column right, b below a, c a column right of a.
        var graph = new LayoutGraph(
            [Node("r"), Node("a"), Node("b"), Node("c"), Node("d")],
            [new("r", "a"), new("r", "b"), new("a", "c"), new("b", "d")]
        );
        var result = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } }.Compute(graph);
        Assert.True(result.Applied);
        var p = result.Positions;
        Assert.Equal(p["r"].Y, p["a"].Y);
        Assert.Equal(p["a"].X, p["b"].X);
        Assert.True(p["b"].Y > p["a"].Y);
        Assert.True(p["a"].X >= p["r"].X + 40f + 32f - 0.01f, $"a at {p["a"].X}, r at {p["r"].X}");
        Assert.True(p["c"].X >= p["a"].X + 40f + 32f - 0.01f);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void ASharedCardStandsRightOfAndBetweenItsParents()
    {
        // p and q are sources; j is reached from both, so it is a body of its own, pulled between
        // them by its two springs: within a few gaps of each.
        var graph = new LayoutGraph([Node("p"), Node("q"), Node("j")], [new("p", "j"), new("q", "j")]);
        var result = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } }.Compute(graph);
        Assert.True(result.Applied);
        foreach (var parent in new[] { "p", "q" })
        {
            float d = Distance(Centre(result, parent), Centre(result, "j"));
            Assert.True(d <= 40f + (4f * 40f), $"j is {d} from {parent}");
        }
    }

    [Fact]
    public void ATreeBodyStaysRigidThroughTheGatherAndTighten()
    {
        // r → a, r → b and s → a: a is shared, b is r's own, so the bodies are {r, b}, {s} and {a}.
        // Whatever the passes do to the bodies, b keeps its column and row against r.
        var graph = new LayoutGraph([Node("r"), Node("s"), Node("a"), Node("b")], [new("r", "a"), new("r", "b"), new("s", "a")]);
        var result = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } }.Compute(graph);
        Assert.True(result.Applied);
        var p = result.Positions;
        Assert.Equal(40f + 40f, p["b"].X - p["r"].X);
        Assert.Equal(p["r"].Y, p["b"].Y);
    }

    [Fact]
    public void TheCascadeInsideABodyStaysRigidWhileItsFanGathers()
    {
        // r → h (a hub with three leaves that fan all round) and r → a → b, a chain that cascades
        // east. The in-body gather may slide the fan against the cascade, but a and b keep their
        // column and row against r.
        var nodes = new List<LayoutNode> { Node("r"), Node("h"), Node("a"), Node("b"), Node("l0"), Node("l1"), Node("l2") };
        var edges = new List<LayoutEdge>
        {
            new("r", "h"),
            new("r", "a"),
            new("a", "b"),
            new("h", "l0"),
            new("h", "l1"),
            new("h", "l2"),
        };
        var result = new OrganicLayout { Options = new() { FanOf = id => id == "h" ? FanSpan.Full : FanSpan.East } }.Compute(
            new LayoutGraph(nodes, edges)
        );
        Assert.True(result.Applied);
        var p = result.Positions;
        Assert.True(p["b"].X - p["a"].X >= 40f + 40f, $"b at {p["b"].X} is not a column right of a at {p["a"].X}");
        Assert.Equal(p["a"].Y, p["b"].Y);
        Assert.True(p["a"].X > p["r"].X);
    }

    [Fact]
    public void APlanetSitsAtItsStarNotAtTheRimOfTheStarsFan()
    {
        // Two groups lead to one planet, the planet to a star with eight places. The star's fan
        // leaves the planet's sector free and the planet's card ends within a few gaps of the
        // star's card, not a fan radius away.
        var nodes = new List<LayoutNode> { Node("g1"), Node("g2"), Node("planet"), Node("star") };
        var edges = new List<LayoutEdge> { new("g1", "planet"), new("g2", "planet"), new("planet", "star") };
        for (int i = 0; i < 8; i++)
        {
            nodes.Add(Node($"p{i}"));
            edges.Add(new($"p{i}", "star"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        float d = Distance(Centre(result, "planet"), Centre(result, "star"));
        Assert.True(d <= 40f + (4f * 40f), $"planet is {d} from its star");
    }

    [Fact]
    public void AFanInsideATreeBodyKeepsItsCircle()
    {
        // r links to h and to x, so r is a hub of its own rather than a spoke of h; h's six leaves
        // fan round h, and the body {r, h} puts h a column right of r.
        var nodes = new List<LayoutNode> { Node("r"), Node("h"), Node("x") };
        var edges = new List<LayoutEdge> { new("r", "h"), new("r", "x") };
        for (int i = 0; i < 6; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        var hub = Centre(result, "h");
        var radii = Enumerable.Range(0, 6).Select(i => Distance(hub, Centre(result, $"l{i}"))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(result.Positions["r"].X < result.Positions["h"].X);
    }

    [Fact]
    public void TighteningKeepsTheCascadesColumns()
    {
        // A root, three children, each with two chains of two: before the flow rule the tightening
        // pass slid every chain into its parent's column.
        var nodes = new List<LayoutNode>();
        var edges = new List<LayoutEdge>();
        int n = 0;
        string Add()
        {
            var id = $"n{n++:00}";
            nodes.Add(new(id, new GraphSize(120f, 40f)));
            return id;
        }

        var root = Add();
        var leaves = new HashSet<string>();
        for (int i = 0; i < 3; i++)
        {
            var child = Add();
            edges.Add(new(root, child));
            for (int j = 0; j < 2; j++)
            {
                var grandchild = Add();
                edges.Add(new(child, grandchild));
                var leaf = Add();
                leaves.Add(leaf);
                edges.Add(new(grandchild, leaf));
            }
        }

        // A leaf is its grandchild's lone spoke and sits on that hub's fan, opposite the hub's
        // parent — fan geometry, not a column; the columns under test are the cascade's own links.
        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        foreach (var edge in edges.Where(e => !leaves.Contains(e.TargetId)))
        {
            float source = result.Positions[edge.SourceId].X,
                target = result.Positions[edge.TargetId].X;
            Assert.True(
                target >= source + 120f + 40f - 0.01f,
                $"{edge.TargetId} at {target} is not a column right of {edge.SourceId} at {source}"
            );
        }
    }

    [Fact]
    public void TwoLinkedHubsSitAGapApartNotTwoRadii()
    {
        var nodes = new List<LayoutNode> { Node("a"), Node("b") };
        var edges = new List<LayoutEdge> { new("a", "b") };
        for (int i = 0; i < 5; i++)
        {
            nodes.Add(Node($"a{i}"));
            edges.Add(new("a", $"a{i}"));
            nodes.Add(Node($"b{i}"));
            edges.Add(new("b", $"b{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        var left = new[] { "a", "a0", "a1", "a2", "a3", "a4" };
        var right = new[] { "b", "b0", "b1", "b2", "b3", "b4" };
        float nearest = float.PositiveInfinity;
        foreach (var l in left)
        foreach (var r in right)
        {
            var pl = result.Positions[l];
            var pr = result.Positions[r];
            if (pl.Y < pr.Y + 20f + 16f && pr.Y < pl.Y + 20f + 16f)
                nearest = MathF.Min(nearest, MathF.Abs(pr.X - pl.X) - 40f);
        }

        Assert.True(nearest <= 80f + 1f, $"nearest horizontal gap between the fans is {nearest}");
    }

    /// <summary>Body separation, edge-body clearance and edge-pair crossing are all checked before
    /// the rotation invariant, so a body map that fails only there is already a planar drawing. It
    /// just realizes a different cyclic order than the embedding did before the order correction
    /// moved the bodies, which is the compactor's contract while it optimizes, not a property the
    /// finished drawing owes. Refusing it cost begin.svr a layout that had no overlap and no
    /// crossing.</summary>
    /// <summary>Body validation compares whole body boxes, so two cards colliding inside one body
    /// are invisible to it - and nothing downstream can recover, because a body only translates and
    /// its cards keep their offsets. Expanding the drawing moves them together.</summary>
    [Theory]
    [InlineData(0f, 0f, true)] // identical
    [InlineData(10f, 0f, true)] // partial
    [InlineData(20f, 0f, true)] // flush: shares an edge exactly
    [InlineData(20.5f, 0f, false)] // a real gap
    [InlineData(0f, 10.5f, false)] // clear on the other axis
    public void OverlappingCardPairFindsCollisionsInsideOneBody(float dx, float dy, bool expected)
    {
        var at = new Dictionary<int, (float X, float Y)> { [7] = (0f, 0f), [3] = (dx, dy) };

        var pair = OrganicLayout.OverlappingCardPair([7, 3], card => at[card], _ => (20f, 10f));

        Assert.Equal(expected, pair is not null);
        if (expected)
            Assert.Equal((3, 7), pair);
    }

    /// <summary>A card with no area occupies nothing. Consumers that only care about ordering pass
    /// zero-sized nodes, and a tangency rule would call every one of them a collision.</summary>
    [Fact]
    public void OverlappingCardPairIgnoresCardsWithNoArea()
    {
        var at = new Dictionary<int, (float X, float Y)> { [7] = (0f, 0f), [3] = (0f, 0f) };

        var pair = OrganicLayout.OverlappingCardPair([7, 3], card => at[card], _ => (0f, 0f));

        Assert.Null(pair);
    }

    [Fact]
    public void RigidOrderCorrectionRefusesAnIncompatibleBodyCycle()
    {
        // The constraints collapse to body A < body B < body J < body B < body A. Satisfying them
        // would need c to move independently of q, or d independently of p, after the bodies have
        // frozen. No rigid translation does that, so the layout refuses rather than publish a
        // drawing that breaks either the embedding or the order it was asked to keep.
        var nodes = new List<LayoutNode> { Node("p"), Node("q"), Node("j"), Node("c"), Node("d") };
        var edges = new List<LayoutEdge> { new("p", "j"), new("q", "j"), new("q", "c"), new("p", "d") };
        var constraints = new List<LayoutOrderConstraint> { new("p", "q"), new("q", "j"), new("j", "c"), new("c", "d") };

        LayoutResult result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges, constraints));

        Assert.False(result.Applied);
        Assert.Contains(
            "The order constraints could not be satisfied by rigid organic bodies",
            result.Refusal!,
            StringComparison.Ordinal
        );
        Assert.Empty(result.Positions);
    }

    [Fact]
    public void RigidOrderCorrectionRefusalIsDeterministicForAsymmetricClearances()
    {
        var nodes = new List<LayoutNode>
        {
            new("p", new GraphSize(40f, 20f), Clearance: new GraphRect(-24f, -8f, 72f, 36f)),
            new("q", new GraphSize(64f, 32f), Clearance: new GraphRect(-12f, -18f, 96f, 60f)),
            new("j", new GraphSize(28f, 48f), Clearance: new GraphRect(-8f, -28f, 52f, 92f)),
            new("c", new GraphSize(56f, 24f), Clearance: new GraphRect(-18f, -6f, 82f, 42f)),
            new("d", new GraphSize(36f, 40f), Clearance: new GraphRect(-6f, -20f, 56f, 74f)),
        };
        var edges = new List<LayoutEdge> { new("p", "j"), new("q", "j"), new("q", "c"), new("p", "d") };
        var constraints = new List<LayoutOrderConstraint> { new("p", "q"), new("q", "j"), new("j", "c"), new("c", "d") };
        var graph = new LayoutGraph(nodes, edges, constraints);

        LayoutResult result = new OrganicLayout().Compute(graph);
        LayoutResult repeated = new OrganicLayout().Compute(graph);

        Assert.False(result.Applied);
        Assert.Equal(result.Refusal, repeated.Refusal);
    }

    [Fact]
    public void OrderedStructuralTwinsStayInOneRigidBodyMutation()
    {
        var sources = new[] { "a", "b", "c" };
        var targets = Enumerable.Range(0, 6).Select(value => $"t{value}").ToArray();
        var nodes = sources.Concat(targets).Select(Node).ToArray();
        var edges = sources
            .SelectMany(source => targets.Select(target => new LayoutEdge(source, target) { Id = $"{source}-{target}" }))
            .ToArray();
        var constraints = targets.Zip(targets.Skip(1), (before, after) => new LayoutOrderConstraint(before, after)).ToArray();
        var graph = new LayoutGraph(nodes, edges, constraints);
        var layout = new OrganicLayout
        {
            Options = new()
            {
                HintOf = _ => OrganicLayoutHint.Cascade,
                PackingHintOf = _ => new OrganicIslandPackingHint(),
                TargetAspect = 1.25f,
            },
        };

        var result = layout.Compute(graph);
        var repeated = layout.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.Equal(result.Positions.OrderBy(pair => pair.Key), repeated.Positions.OrderBy(pair => pair.Key));
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Contains(result.RigidGroups, group => targets.All(group.NodeIds.Contains));
        Assert.NotEmpty(result.EdgeRouting.Values.Where(metadata => metadata.IsResidual));
        Assert.All(
            result.EdgeRouting.Values.Where(metadata => !metadata.IsSelfLoop),
            metadata => Assert.True(metadata.IsPlanarAccepted ^ metadata.IsResidual)
        );
        Assert.All(
            result.EdgeRouting.Values.Where(metadata => metadata.IsResidual),
            metadata =>
            {
                Assert.Equal(-1, metadata.SourceRotationIndex);
                Assert.Equal(0, metadata.SourceRotationCount);
                Assert.Equal(-1, metadata.TargetRotationIndex);
                Assert.Equal(0, metadata.TargetRotationCount);
            }
        );
        Assert.All(result.EdgeRouting.Values, metadata => Assert.Empty(metadata.ParallelEdgeIds));
        foreach (string nodeId in sources.Concat(targets))
        {
            var incidences = edges
                .Where(edge => edge.SourceId == nodeId || edge.TargetId == nodeId)
                .Select(edge => result.EdgeRouting[edge.Id!])
                .Where(metadata => metadata.IsPlanarAccepted)
                .Select(metadata =>
                    edges.Single(edge => edge.Id == metadata.EdgeId).SourceId == nodeId
                        ? (Index: metadata.SourceRotationIndex, Count: metadata.SourceRotationCount)
                        : (Index: metadata.TargetRotationIndex, Count: metadata.TargetRotationCount)
                )
                .OrderBy(rotation => rotation.Index)
                .ToArray();
            if (incidences.Length == 0)
                continue;
            Assert.All(incidences, rotation => Assert.Equal(incidences.Length, rotation.Count));
            Assert.Equal(Enumerable.Range(0, incidences.Length), incidences.Select(rotation => rotation.Index));
        }
        Assert.Equal(0, result.Metrics.Crossings);
        Assert.Equal(0, result.Metrics.Occlusions);
    }

    [Fact]
    public void RecomputedPhysicalTopologyIgnoresNodeAndEdgeCollectionOrderMutation()
    {
        string[] sources = ["a", "b", "c"];
        string[] targets = Enumerable.Range(0, 6).Select(value => $"t{value}").ToArray();
        LayoutNode[] nodes = sources.Concat(targets).Select(Node).ToArray();
        LayoutEdge[] edges = sources
            .SelectMany(source => targets.Select(target => new LayoutEdge(source, target) { Id = $"{source}-{target}" }))
            .ToArray();
        LayoutOrderConstraint[] constraints = targets
            .Zip(targets.Skip(1), (before, after) => new LayoutOrderConstraint(before, after))
            .ToArray();
        var options = new OrganicLayoutOptions
        {
            HintOf = _ => OrganicLayoutHint.Cascade,
            PackingHintOf = _ => new OrganicIslandPackingHint(),
            TargetAspect = 1.25f,
        };

        LayoutResult forward = new OrganicLayout { Options = options }.Compute(new LayoutGraph(nodes, edges, constraints));
        LayoutResult reversed = new OrganicLayout { Options = options }.Compute(
            new LayoutGraph(nodes.Reverse().ToArray(), edges.Reverse().ToArray(), constraints.Reverse().ToArray())
        );

        Assert.Equal(forward.Applied, reversed.Applied);
        Assert.Equal(forward.Refusal, reversed.Refusal);
        Assert.Equal(
            forward.Positions.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            reversed.Positions.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        );
        Assert.Equal(Routes(forward), Routes(reversed));

        static object[] Routes(LayoutResult result) =>
            result
                .EdgeRouting.Values.OrderBy(metadata => metadata.EdgeId, StringComparer.Ordinal)
                .Select(metadata =>
                    (object)
                        new
                        {
                            metadata.EdgeId,
                            metadata.IsPlanarAccepted,
                            metadata.IsResidual,
                            ParallelEdgeIds = string.Join("\u001f", metadata.ParallelEdgeIds),
                            metadata.IsSelfLoop,
                            metadata.SemanticPriority,
                            metadata.SourceRotationIndex,
                            metadata.SourceRotationCount,
                            metadata.TargetRotationIndex,
                            metadata.TargetRotationCount,
                        }
                )
                .ToArray();
    }

    [Fact]
    public void ReferenceStarCanonicalOrderKeepsEveryPhysicalFootprintEpsilonClearMutation()
    {
        (float Width, float Height)[] sizes =
        [
            (124f, 32f),
            (156f, 32f),
            (133f, 32f),
            (196f, 52f),
            (197f, 33f),
            (107f, 33f),
            (107f, 33f),
        ];
        LayoutNode[] nodes = sizes
            .Select(
                (size, id) =>
                    new LayoutNode(
                        id.ToString(CultureInfo.InvariantCulture),
                        new GraphSize(size.Width, size.Height),
                        Clearance: new GraphRect(0f, 0f, size.Width, size.Height),
                        OrderTieBreak: id
                    )
            )
            .ToArray();
        LayoutEdge[] edges = Enumerable
            .Range(1, 6)
            .Select(id => new LayoutEdge("0", id.ToString(CultureInfo.InvariantCulture)) { Id = $"l{id}" })
            .ToArray();
        var constraints = new[]
        {
            new LayoutOrderConstraint("2", "1"),
            new LayoutOrderConstraint("4", "3"),
            new LayoutOrderConstraint("6", "5"),
        };
        var graph = new LayoutGraph(nodes, edges, constraints);
        var layout = new OrganicLayout
        {
            Options = new()
            {
                LayerSpacing = 16f,
                NodeSpacing = 8f,
                EdgeSpacing = 8f,
                EdgeStyle = LayoutEdgeStyle.Orthogonal,
                HintOf = id => id is "0" or "1" or "2" or "3" or "4" ? OrganicLayoutHint.Cascade : OrganicLayoutHint.Auto,
                PackingHintOf = id => new OrganicIslandPackingHint(PreferRightOrLower: id is "0" or "1" or "3" or "4"),
                TargetAspect = 1.25f,
            },
        };

        LayoutResult result = layout.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        for (int first = 0; first < nodes.Length; first++)
        for (int second = first + 1; second < nodes.Length; second++)
        {
            GraphRect a = At(nodes[first], result.Positions[nodes[first].Id]);
            GraphRect b = At(nodes[second], result.Positions[nodes[second].Id]);
            bool contact =
                a.X <= b.Right + GraphGeometry.Epsilon
                && b.X <= a.Right + GraphGeometry.Epsilon
                && a.Y <= b.Bottom + GraphGeometry.Epsilon
                && b.Y <= a.Bottom + GraphGeometry.Epsilon;
            Assert.False(
                contact,
                $"physical footprints {nodes[first].Id}/{nodes[second].Id}: {a} / {b}; groups="
                    + string.Join(';', result.RigidGroups.Select(group => $"{group.BodyId}:[{string.Join(',', group.NodeIds)}]"))
            );
        }

        static GraphRect At(LayoutNode node, GraphPoint point) =>
            new(point.X + node.OwnClearance.X, point.Y + node.OwnClearance.Y, node.OwnClearance.Width, node.OwnClearance.Height);
    }

    [Fact]
    public void InternalOrderCycleRepairKeepsEveryCardFootprintClearMutation()
    {
        string[] ids =
        [
            "n172",
            "n173",
            "n222",
            "n182",
            "n223",
            "n168",
            "n169",
            "n170",
            "n171",
            "n174",
            "n175",
            "n176",
            "n177",
            "n178",
            "n179",
            "n180",
            "n181",
            "n188",
        ];
        var graph = new LayoutGraph(
            ids.Select(Node).ToArray(),
            [
                new("n169", "n170"),
                new("n168", "n172"),
                new("n172", "n169"),
                new("n168", "n173"),
                new("n173", "n171"),
                new("n171", "n174"),
                new("n174", "n175"),
                new("n175", "n176"),
                new("n171", "n177"),
                new("n177", "n178"),
                new("n178", "n179"),
                new("n179", "n180"),
                new("n180", "n181"),
                new("n176", "n182"),
                new("n181", "n182"),
                new("n182", "n188"),
                new("n176", "n222"),
                new("n181", "n223"),
            ],
            [new("n172", "n173"), new("n222", "n182"), new("n182", "n223")]
        );
        var result = new OrganicLayout
        {
            Options = new()
            {
                HintOf = _ => OrganicLayoutHint.Cascade,
                PackingHintOf = _ => new OrganicIslandPackingHint(),
                TargetAspect = 1.25f,
            },
        }.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        for (int first = 0; first < ids.Length; first++)
        for (int second = first + 1; second < ids.Length; second++)
        {
            GraphRect a = Box(ids[first]);
            GraphRect b = Box(ids[second]);
            bool overlaps = a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
            Assert.False(overlaps, $"{ids[first]} {a} overlaps {ids[second]} {b}");
        }

        GraphRect Box(string id)
        {
            GraphRect footprint = graph.Footprint(id);
            GraphPoint at = result.Positions[id];
            return new GraphRect(at.X + footprint.X, at.Y + footprint.Y, footprint.Width, footprint.Height);
        }
    }

    [Fact]
    public void IdAlignedEqualCoordinateOrderTieDoesNotMoveNonOverlappingRigidCardsMutation()
    {
        string[] sources = ["s0", "s1", "s2"];
        string[] targets = ["a", "b"];
        LayoutNode[] nodes = sources.Concat(targets).Select(id => new LayoutNode(id, new GraphSize(0f, 0f))).ToArray();
        LayoutEdge[] edges = sources
            .SelectMany(source => targets.Select(target => new LayoutEdge(source, target) { Id = $"{source}-{target}" }))
            .ToArray();
        var graph = new LayoutGraph(nodes, edges, [new LayoutOrderConstraint("a", "b")]);
        var result = new OrganicLayout
        {
            Options = new()
            {
                HintOf = _ => OrganicLayoutHint.Cascade,
                PackingHintOf = _ => new OrganicIslandPackingHint(),
                LayerSpacing = 0f,
                NodeSpacing = 0f,
                MinimumGap = 0f,
            },
        }.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.Contains(result.RigidGroups, group => targets.All(group.NodeIds.Contains));
        Assert.Equal(result.Positions["a"], result.Positions["b"]);
    }

    [Fact]
    public void ExplicitOrderTieOverridesLexicalFallbackAtEqualCoordinatesMutation()
    {
        string[] sources = ["s0", "s1", "s2"];
        LayoutNode[] targets =
        [
            new LayoutNode("z", new GraphSize(0f, 0f)) { OrderTieBreak = 2 },
            new LayoutNode("a", new GraphSize(0f, 0f)) { OrderTieBreak = 10 },
        ];
        LayoutNode[] nodes = sources.Select(id => new LayoutNode(id, new GraphSize(0f, 0f))).Concat(targets).ToArray();
        LayoutEdge[] edges = sources
            .SelectMany(source => targets.Select(target => new LayoutEdge(source, target.Id) { Id = $"{source}-{target.Id}" }))
            .ToArray();
        var graph = new LayoutGraph(nodes, edges, [new LayoutOrderConstraint("z", "a")]);
        LayoutResult result = EqualCoordinateLayout().Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.Equal(result.Positions["z"], result.Positions["a"]);
    }

    [Fact]
    public void ReversedExplicitOrderTieRepairsEqualRigidCoordinatesMutation()
    {
        string[] sources = ["s0", "s1", "s2"];
        LayoutNode[] targets =
        [
            new LayoutNode("a", new GraphSize(0f, 0f)) { OrderTieBreak = 10 },
            new LayoutNode("b", new GraphSize(0f, 0f)) { OrderTieBreak = 2 },
        ];
        LayoutNode[] nodes = sources.Select(id => new LayoutNode(id, new GraphSize(0f, 0f))).Concat(targets).ToArray();
        LayoutEdge[] edges = sources
            .SelectMany(source => targets.Select(target => new LayoutEdge(source, target.Id) { Id = $"{source}-{target.Id}" }))
            .ToArray();
        var graph = new LayoutGraph(nodes, edges, [new LayoutOrderConstraint("a", "b")]);
        LayoutResult result = EqualCoordinateLayout().Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.True(result.Positions["b"].Y > result.Positions["a"].Y);
    }

    [Fact]
    public void PlacementRankNeverOverridesNumericOrderTieAtEqualCoordinatesMutation()
    {
        var point = new GraphPoint(40f, 80f);
        var first = new LayoutGraph(
            [
                new LayoutNode("10", new GraphSize(0f, 0f), OrderTieBreak: 10, PlacementRank: 0),
                new LayoutNode("2", new GraphSize(0f, 0f), OrderTieBreak: 2, PlacementRank: 1),
            ],
            []
        );
        var swappedPlacement = new LayoutGraph(
            [
                new LayoutNode("10", new GraphSize(0f, 0f), OrderTieBreak: 10, PlacementRank: 1),
                new LayoutNode("2", new GraphSize(0f, 0f), OrderTieBreak: 2, PlacementRank: 0),
            ],
            []
        );

        Assert.True(first.SortsBefore("2", point, "10", point));
        Assert.True(swappedPlacement.SortsBefore("2", point, "10", point));
        Assert.False(first.SortsBefore("10", point, "2", point));
        Assert.False(swappedPlacement.SortsBefore("10", point, "2", point));
    }

    [Fact]
    public void GenericEqualCoordinateFallbackUsesTheLayoutGraphInputRankMutation()
    {
        var point = new GraphPoint(40f, 80f);
        LayoutNode ten = new("10", new GraphSize(0f, 0f));
        LayoutNode two = new("2", new GraphSize(0f, 0f));
        var forward = new LayoutGraph([ten, two], []);
        var reversed = new LayoutGraph([two, ten], []);

        Assert.True(forward.SortsBefore("10", point, "2", point));
        Assert.False(forward.SortsBefore("2", point, "10", point));
        Assert.True(reversed.SortsBefore("2", point, "10", point));
        Assert.False(reversed.SortsBefore("10", point, "2", point));
    }

    // Organic canonicalizes collection history before it applies exact order. Without an explicit
    // PlacementRank, the stable semantic fallback must therefore be identical for two independently
    // constructed graphs even though LayoutGraph's direct comparator sees their caller ranks.
    [Fact]
    public void OrganicGenericOrderFallbackIsCanonicalAcrossCallerRankMutation()
    {
        LayoutNode[] nodes =
        [
            new LayoutNode("s0", new GraphSize(0f, 0f)),
            new LayoutNode("s1", new GraphSize(0f, 0f)),
            new LayoutNode("s2", new GraphSize(0f, 0f)),
            new LayoutNode("10", new GraphSize(0f, 0f)),
            new LayoutNode("2", new GraphSize(0f, 0f)),
        ];
        LayoutEdge[] edges = new[] { "s0", "s1", "s2" }
            .SelectMany(source =>
                new[] { "10", "2" }.Select(target => new LayoutEdge(source, target) { Id = $"{source}-{target}" })
            )
            .ToArray();
        var constraints = new[] { new LayoutOrderConstraint("10", "2") };

        LayoutResult forward = EqualCoordinateLayout().Compute(new LayoutGraph(nodes, edges, constraints));
        LayoutResult reversed = EqualCoordinateLayout()
            .Compute(new LayoutGraph(nodes.Reverse().ToArray(), edges.Reverse().ToArray(), constraints));

        Assert.True(forward.Applied, forward.Refusal);
        Assert.True(reversed.Applied, reversed.Refusal);
        Assert.Equal(forward.Positions.OrderBy(pair => pair.Key), reversed.Positions.OrderBy(pair => pair.Key));
        Assert.Equal(forward.Positions["10"], forward.Positions["2"]);
    }

    // A consumer that owns a non-lexical physical order carries it through canonicalization with
    // PlacementRank. It stays independent of collection order and remains separate from an absent
    // domain OrderTieBreak.
    [Fact]
    public void PlacementRankCarriesConsumerOrderThroughOrganicCanonicalizationMutation()
    {
        LayoutNode[] nodes =
        [
            new LayoutNode("s0", new GraphSize(0f, 0f), PlacementRank: 0),
            new LayoutNode("s1", new GraphSize(0f, 0f), PlacementRank: 1),
            new LayoutNode("s2", new GraphSize(0f, 0f), PlacementRank: 2),
            new LayoutNode("10", new GraphSize(0f, 0f), PlacementRank: 4),
            new LayoutNode("2", new GraphSize(0f, 0f), PlacementRank: 3),
        ];
        LayoutEdge[] edges = new[] { "s0", "s1", "s2" }
            .SelectMany(source =>
                new[] { "10", "2" }.Select(target => new LayoutEdge(source, target) { Id = $"{source}-{target}" })
            )
            .ToArray();
        var constraints = new[] { new LayoutOrderConstraint("2", "10") };

        LayoutResult forward = EqualCoordinateLayout().Compute(new LayoutGraph(nodes, edges, constraints));
        LayoutResult reversed = EqualCoordinateLayout()
            .Compute(new LayoutGraph(nodes.Reverse().ToArray(), edges.Reverse().ToArray(), constraints));

        Assert.True(forward.Applied, forward.Refusal);
        Assert.True(reversed.Applied, reversed.Refusal);
        Assert.Equal(forward.Positions.OrderBy(pair => pair.Key), reversed.Positions.OrderBy(pair => pair.Key));
        Assert.Equal(forward.Positions["2"], forward.Positions["10"]);
    }

    [Fact]
    public void ParallelMetadataUsesExactPhysicalEndpointsAndSidesMutation()
    {
        var graph = new LayoutGraph(
            [Node("a"), new LayoutNode("a-child", new GraphSize(12f, 12f), "a", new GraphPoint(8f, 8f)), Node("b")],
            [
                new LayoutEdge("a", "b", HandleSide.Right, HandleSide.Left) { Id = "same-forward" },
                new LayoutEdge("b", "a", HandleSide.Left, HandleSide.Right) { Id = "same-reverse" },
                new LayoutEdge("a", "b", HandleSide.Top, HandleSide.Bottom) { Id = "different-sides" },
                new LayoutEdge("a-child", "b", HandleSide.Right, HandleSide.Left) { Id = "different-node" },
            ]
        );

        LayoutResult result = new OrganicLayout().Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.Equal(["same-forward", "same-reverse"], result.EdgeRouting["same-forward"].ParallelEdgeIds);
        Assert.Equal(["same-forward", "same-reverse"], result.EdgeRouting["same-reverse"].ParallelEdgeIds);
        Assert.Empty(result.EdgeRouting["different-sides"].ParallelEdgeIds);
        Assert.Empty(result.EdgeRouting["different-node"].ParallelEdgeIds);
        Assert.Equal(
            [0, 1, 2],
            new[]
            {
                result.EdgeRouting["same-forward"].SourceRotationIndex,
                result.EdgeRouting["same-reverse"].TargetRotationIndex,
                result.EdgeRouting["different-sides"].SourceRotationIndex,
            }.Order()
        );
        Assert.Equal(3, result.EdgeRouting["same-forward"].SourceRotationCount);
        Assert.True(
            result.EdgeRouting["same-forward"].SourceRotationIndex < result.EdgeRouting["same-reverse"].TargetRotationIndex
        );
        Assert.True(
            result.EdgeRouting["same-forward"].TargetRotationIndex > result.EdgeRouting["same-reverse"].SourceRotationIndex
        );
        Assert.Equal(0, result.EdgeRouting["different-node"].SourceRotationIndex);
        Assert.Equal(1, result.EdgeRouting["different-node"].SourceRotationCount);
    }

    [Fact]
    public void MinimumGapDefaultsToOneRouterCorridor()
    {
        Assert.Equal(32f, new OrganicLayoutOptions().MinimumGap);
    }

    [Fact]
    public void AStarPutsItsLeavesOnACircleRoundTheHub()
    {
        var nodes = new List<LayoutNode> { Node("h") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 6; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        var hub = Centre(result, "h");
        var radii = Enumerable.Range(0, 6).Select(i => Distance(hub, Centre(result, $"l{i}"))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(radii.Min() >= 60f);
        // All round: leaves on both sides of the hub.
        Assert.Contains(Enumerable.Range(0, 6), i => Centre(result, $"l{i}").X < hub.X);
        Assert.Contains(Enumerable.Range(0, 6), i => Centre(result, $"l{i}").X > hub.X);
    }

    [Fact]
    public void AnEastHubKeepsItsLeavesToTheRight()
    {
        var nodes = new List<LayoutNode> { Node("h") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 4; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout { Options = new() { FanOf = id => id == "h" ? FanSpan.East : FanSpan.Full } }.Compute(
            new LayoutGraph(nodes, edges)
        );
        var hub = Centre(result, "h");
        for (int i = 0; i < 4; i++)
            Assert.True(Centre(result, $"l{i}").X > hub.X);
    }

    [Fact]
    public void ACycleOpensAsARing()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a")]
        );
        var result = new OrganicLayout().Compute(graph);
        var centre = new GraphPoint(
            new[] { "a", "b", "c", "d" }.Average(id => Centre(result, id).X),
            new[] { "a", "b", "c", "d" }.Average(id => Centre(result, id).Y)
        );
        var radii = new[] { "a", "b", "c", "d" }.Select(id => Distance(centre, Centre(result, id))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(radii.Min() > 40f);
    }

    [Fact]
    public void ExtractedBodiesAreReturnedAsRigidGroups()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("c", "a")]);

        var result = new OrganicLayout().Compute(graph);

        var group = Assert.Single(result.RigidGroups);
        Assert.Equal(0, group.BodyId);
        Assert.Equal(0, group.IslandId);
        Assert.Equal(new[] { "a", "b", "c" }, group.NodeIds);
    }

    [Fact]
    public void PlanarBodyPlacementKeepsRelativeFootprintsAndQuotientEdgesClear()
    {
        var nodes = new LayoutNode[]
        {
            new("p", new GraphSize(40f, 20f), Clearance: new GraphRect(-24f, -8f, 72f, 36f)),
            Node("q"),
            Node("a"),
            Node("b"),
            new("badge", new GraphSize(36f, 16f), "p", new GraphPoint(56f, 0f)),
        };
        var edges = new LayoutEdge[] { new("p", "a"), new("p", "b"), new("q", "a"), new("q", "b") };
        var graph = new LayoutGraph(nodes, edges);
        var layout = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } };

        var result = layout.Compute(graph);
        var repeated = layout.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.Equal(result.Positions.OrderBy(pair => pair.Key), repeated.Positions.OrderBy(pair => pair.Key));
        Assert.Equal(4, result.RigidGroups.Count);
        Assert.False(result.Positions.ContainsKey("badge"));

        var boxes = graph.Anchors.ToDictionary(
            node => node.Id,
            node =>
            {
                var footprint = graph.Footprint(node.Id);
                var at = result.Positions[node.Id];
                return new GraphRect(at.X + footprint.X, at.Y + footprint.Y, footprint.Width, footprint.Height);
            }
        );
        for (int first = 0; first < graph.Anchors.Count; first++)
        {
            for (int second = first + 1; second < graph.Anchors.Count; second++)
            {
                var a = boxes[graph.Anchors[first].Id];
                var b = boxes[graph.Anchors[second].Id];
                Assert.True(
                    a.Right + 16f <= b.X + GraphGeometry.Epsilon
                        || b.Right + 16f <= a.X + GraphGeometry.Epsilon
                        || a.Bottom + 16f <= b.Y + GraphGeometry.Epsilon
                        || b.Bottom + 16f <= a.Y + GraphGeometry.Epsilon,
                    $"{graph.Anchors[first].Id} at {a} is too close to {graph.Anchors[second].Id} at {b}"
                );
            }
        }

        for (int first = 0; first < edges.Length; first++)
        {
            for (int second = first + 1; second < edges.Length; second++)
            {
                var a = edges[first];
                var b = edges[second];
                bool incident =
                    a.SourceId == b.SourceId || a.SourceId == b.TargetId || a.TargetId == b.SourceId || a.TargetId == b.TargetId;
                SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                    result.Positions[a.SourceId],
                    result.Positions[a.TargetId],
                    result.Positions[b.SourceId],
                    result.Positions[b.TargetId]
                );
                Assert.True(
                    incident ? kind == SegmentIntersectionKind.SharedEndpoint : kind == SegmentIntersectionKind.None,
                    $"{a.SourceId}-{a.TargetId} and {b.SourceId}-{b.TargetId} have {kind}"
                );
            }
        }

        var centres = boxes.ToDictionary(
            pair => pair.Key,
            pair => new GraphPoint(pair.Value.X + (pair.Value.Width / 2f), pair.Value.Y + (pair.Value.Height / 2f))
        );
        foreach (var edge in edges)
        {
            foreach (var node in graph.Anchors)
            {
                if (node.Id == edge.SourceId || node.Id == edge.TargetId)
                    continue;
                var box = boxes[node.Id];
                var protectedBox = new GraphRect(box.X - 16f, box.Y - 16f, box.Width + 32f, box.Height + 32f);
                Assert.False(
                    GraphGeometry.SegmentIntersectsRect(centres[edge.SourceId], centres[edge.TargetId], protectedBox),
                    $"{edge.SourceId}-{edge.TargetId} hits nonincident body {node.Id}"
                );
            }
        }
    }

    [Fact]
    public void ConstrainedSpokesSortInRankOrder()
    {
        var nodes = new List<LayoutNode> { Node("h"), Node("s0"), Node("s1"), Node("s2") };
        var edges = new List<LayoutEdge> { new("h", "s0"), new("h", "s1"), new("h", "s2") };
        var constraints = new List<LayoutOrderConstraint> { new("s0", "s1"), new("s1", "s2") };
        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges, constraints));
        Assert.True(result.Applied);
        Assert.True(HierarchicalLayoutTests.Holds(new LayoutGraph(nodes, edges, constraints), result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void OrderRepairTranslatesAnAttachedRingAsOneRigidBody()
    {
        var nodes = new LayoutNode[]
        {
            Node("a"),
            Node("b"),
            Node("c"),
            Node("d"),
            Node("x"),
            new("tag", new GraphSize(24f, 12f), "a", new GraphPoint(48f, 0f)),
        };
        var edges = new LayoutEdge[] { new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a") };
        var referenceGraph = new LayoutGraph(nodes, edges);
        var constrainedGraph = new LayoutGraph(nodes, edges, [new LayoutOrderConstraint("x", "a")]);
        var layout = new OrganicLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } };

        var reference = layout.Compute(referenceGraph);
        var result = layout.Compute(constrainedGraph);

        Assert.True(reference.Applied, reference.Refusal);
        Assert.True(result.Applied, result.Refusal);
        foreach (string first in new[] { "a", "b", "c", "d" })
        {
            foreach (string second in new[] { "a", "b", "c", "d" })
            {
                Assert.Equal(
                    new GraphPoint(
                        reference.Positions[second].X - reference.Positions[first].X,
                        reference.Positions[second].Y - reference.Positions[first].Y
                    ),
                    new GraphPoint(
                        result.Positions[second].X - result.Positions[first].X,
                        result.Positions[second].Y - result.Positions[first].Y
                    )
                );
            }
        }
        Assert.True(
            result.Positions["a"].Y > result.Positions["x"].Y
                || (result.Positions["a"].Y == result.Positions["x"].Y && result.Positions["a"].X > result.Positions["x"].X)
        );
    }

    [Fact]
    public void ADeepChainFoldsInsteadOfRunningOff()
    {
        var nodes = new List<LayoutNode>();
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 40; i++)
        {
            nodes.Add(Node($"n{i}"));
            if (i > 0)
                edges.Add(new($"n{i - 1}", $"n{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        Assert.True(result.Metrics.Width < 16 * 80f, $"width {result.Metrics.Width}");
        Assert.True(result.Metrics.Height > 20f);
    }

    [Fact]
    public void AttachedNodesRideAlongAndCountAsFootprint()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), new LayoutNode("tag", new GraphSize(30f, 16f), "a", new GraphPoint(48f, 0f))],
            [new("a", "b")]
        );
        var result = new OrganicLayout().Compute(graph);
        Assert.False(result.Positions.ContainsKey("tag"));
        Assert.True(result.Positions["b"].X >= result.Positions["a"].X + 78f + 40f - 0.01f);
    }

    [Fact]
    public void FiniteAttachmentThatOverflowsDerivedBodyFootprintRefusesDeterministically()
    {
        var graph = new LayoutGraph(
            [
                Node("a"),
                Node("b"),
                Node("c"),
                Node("d"),
                new LayoutNode("a-overflow", new GraphSize(float.MaxValue, 16f), "a", new GraphPoint(float.MaxValue, 0f)),
            ],
            [new("a", "c"), new("a", "d"), new("b", "c"), new("b", "d")]
        );
        var layout = new OrganicLayout();

        var first = layout.Compute(graph);
        var repeated = layout.Compute(graph);

        const string reason =
            "The organic body embedding could not satisfy exact clearance: "
            + "body 0 has non-finite derived footprint geometry.";
        Assert.False(first.Applied);
        Assert.Empty(first.Positions);
        Assert.Equal(LayoutMetrics.Empty, first.Metrics);
        Assert.Empty(first.RigidGroups);
        Assert.Equal(reason, first.Refusal);
        Assert.Equal(first, repeated);
    }

    [Fact]
    public void HugeFiniteDisconnectedIslandsRefuseDerivedOverflowDeterministically()
    {
        var nodes = Enumerable.Range(0, 8).Select(index => new LayoutNode($"n{index}", new GraphSize(8e37f, 10f))).ToArray();
        var edges = Enumerable.Range(0, 4).Select(index => new LayoutEdge($"n{index * 2}", $"n{(index * 2) + 1}")).ToArray();
        var graph = new LayoutGraph(nodes, edges);
        var layout = new OrganicLayout();

        var first = layout.Compute(graph);
        var repeated = layout.Compute(graph);

        const string reason =
            "The organic body embedding could not satisfy exact clearance: " + "derived organic geometry is non-finite.";
        Assert.False(first.Applied);
        Assert.Empty(first.Positions);
        Assert.Equal(LayoutMetrics.Empty, first.Metrics);
        Assert.Empty(first.RigidGroups);
        Assert.Equal(reason, first.Refusal);
        Assert.Equal(first, repeated);
    }

    [Fact]
    public void HugeFiniteEdgelessOutputStackRefusesDerivedOverflowDeterministically()
    {
        var graph = new LayoutGraph(
            Enumerable.Range(0, 8).Select(index => new LayoutNode($"n{index}", new GraphSize(10f, 8e37f))).ToArray(),
            []
        );
        var layout = new OrganicLayout();

        var first = layout.Compute(graph);
        var repeated = layout.Compute(graph);

        const string reason =
            "The organic body embedding could not satisfy exact clearance: " + "derived organic geometry is non-finite.";
        Assert.False(first.Applied);
        Assert.Empty(first.Positions);
        Assert.Equal(LayoutMetrics.Empty, first.Metrics);
        Assert.Empty(first.RigidGroups);
        Assert.Equal(reason, first.Refusal);
        Assert.Equal(first, repeated);
    }

    [Fact]
    public void LargeEdgelessGraphCompletesWithStablePositionsAndRigidGroups()
    {
        var graph = new LayoutGraph(Enumerable.Range(0, 2048).Select(index => Node($"n{index:D4}")).ToArray(), []);

        var layout = new OrganicLayout();
        var first = layout.Compute(graph);
        var second = layout.Compute(graph);

        Assert.True(first.Applied);
        Assert.Equal(2048, first.Positions.Count);
        Assert.Equal(2048, first.RigidGroups.Count);
        Assert.Equal(first.Positions, second.Positions);
        Assert.Equal(first.RigidGroups.Select(group => group.BodyId), second.RigidGroups.Select(group => group.BodyId));
        Assert.Equal(first.RigidGroups.Select(group => group.NodeIds), second.RigidGroups.Select(group => group.NodeIds));
    }

    [Fact]
    public void StraightStyleLeavesNoCardOnALine()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new OrganicLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(graph);
        Assert.Equal(0, result.Metrics.Occlusions);
    }

    [Fact]
    public void MissingDefaultEdgeIdsProduceNoMetadataAndEqualOrganicGeometry()
    {
        // Production mutation caught: manufacturing positional ids for legacy edges makes metadata
        // depend on input enumeration and changes the source-compatible no-id contract.
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c")],
            [new LayoutEdge("a", "b"), new LayoutEdge("b", "c"), new LayoutEdge("a", "c")]
        );
        var layout = new OrganicLayout();

        var first = layout.Compute(graph);
        var repeated = layout.Compute(graph);

        Assert.True(first.Applied, first.Refusal);
        Assert.Empty(first.EdgeRouting);
        Assert.Empty(repeated.EdgeRouting);
        Assert.Equal(first.Positions, repeated.Positions);
        Assert.Equal(first.RigidGroups.Select(group => group.BodyId), repeated.RigidGroups.Select(group => group.BodyId));
        Assert.Equal(first.RigidGroups.Select(group => group.NodeIds), repeated.RigidGroups.Select(group => group.NodeIds));
    }

    [Fact]
    public void BodyClearanceClearsTheBoxNotTheCardAndOnlyInASharedColumn()
    {
        // Two bodies of the shape begin.svr stacks: a wide one carrying the earlier card and a
        // narrow one nested inside its column. Ordering alone would settle for a sixteenth of a
        // pixel and leave the boxes on top of each other, so the clearance has to measure the box.
        var wide = new GraphRect(-208f, -26f, 416f, 52f);
        var narrow = new GraphRect(-96f, -26f, 192f, 52f);
        var wideAt = new GraphPoint(582f, 12167f);

        float shared = OrganicLayout.RequiredBodyClearance(wide, wideAt, narrow, new GraphPoint(598f, 11933f), 8f);
        Assert.Equal(12167f + 26f + 8f - 11933f + 26f, shared, 3f);

        // A body beside it, clear of the column by the gap, constrains nothing.
        Assert.Equal(
            float.NegativeInfinity,
            OrganicLayout.RequiredBodyClearance(wide, wideAt, narrow, new GraphPoint(582f + 208f + 96f + 8f, 11933f), 8f)
        );
    }

    [Fact]
    public void ARepairMovesOnlyTheOffenderFarEnoughToClearIt()
    {
        // Two boxes overlapping more across than down: the shorter way out is down, and only the
        // second body moves.
        var wide = new GraphRect(-50f, -20f, 100f, 40f);
        var move = OrganicLayout.SeparationMove(wide, new GraphPoint(0f, 0f), wide, new GraphPoint(30f, 0f), 4f);
        Assert.Equal(0f, move.X);
        Assert.Equal(44f, move.Y, 3f);

        // A body sitting on an edge steps off it perpendicular, by its own half-depth plus the gap.
        var small = new GraphRect(-10f, -10f, 20f, 20f);
        var off = OrganicLayout.ClearanceMove(
            new GraphPoint(0f, 0f),
            new GraphPoint(600f, 0f),
            small,
            new GraphPoint(300f, 0f),
            4f
        );
        Assert.Equal(0f, off.X, 3f);
        Assert.Equal(14f, MathF.Abs(off.Y), 3f);

        // A slanted edge is the case that matters: the validator grows the box on every side, so
        // clearing only the body's reach along the normal plus the gap leaves it still touching.
        var slanted = OrganicLayout.ClearanceMove(
            new GraphPoint(0f, 0f),
            new GraphPoint(600f, 600f),
            small,
            new GraphPoint(300f, 300f),
            4f
        );
        Assert.Equal(19.8f, MathF.Sqrt((slanted.X * slanted.X) + (slanted.Y * slanted.Y)), 1f);

        // A body already clear of the edge is left alone.
        var clear = OrganicLayout.ClearanceMove(
            new GraphPoint(0f, 0f),
            new GraphPoint(600f, 0f),
            small,
            new GraphPoint(300f, 400f),
            4f
        );
        Assert.Equal(0f, clear.X, 3f);
        Assert.Equal(0f, clear.Y, 3f);
    }

    [Fact]
    public void FreeSpokesStayOffTheOrderedQuarter()
    {
        // Reference geometry (any hint source) skips the separate pass, so a free spoke laid
        // onto an ordered spoke's angle is a refusal or an overlapping drawing, not a repaired
        // one. Three ordered spokes fan across the first quadrant; the free arcs must treat
        // each of those angles as busy, not just the quadrant's midpoint.
        var nodes = new List<LayoutNode> { Node("r"), Node("s1"), Node("s2"), Node("s3") };
        var edges = new List<LayoutEdge> { new("r", "s1"), new("r", "s2"), new("r", "s3") };
        for (int i = 0; i < 12; i++)
        {
            nodes.Add(Node($"f{i}"));
            edges.Add(new("r", $"f{i}"));
        }
        var graph = new LayoutGraph(nodes, edges, [new LayoutOrderConstraint("s1", "s2"), new LayoutOrderConstraint("s2", "s3")]);
        var result = new OrganicLayout { Options = new() { HintOf = _ => OrganicLayoutHint.Auto } }.Compute(graph);
        Assert.True(result.Applied, result.Refusal ?? "");
        var ids = nodes.Skip(1).Select(n => n.Id).ToArray();
        foreach (var a in ids)
        {
            foreach (var b in ids)
            {
                if (string.CompareOrdinal(a, b) >= 0)
                    continue;
                bool apart =
                    result.Positions[a].X + 40f <= result.Positions[b].X + 0.01f
                    || result.Positions[b].X + 40f <= result.Positions[a].X + 0.01f
                    || result.Positions[a].Y + 20f <= result.Positions[b].Y + 0.01f
                    || result.Positions[b].Y + 20f <= result.Positions[a].Y + 0.01f;
                Assert.True(apart, $"{a} and {b} overlap");
            }
        }
    }

    [Fact]
    public void APendingTranslationReexaminesTheConstraintsItInverts()
    {
        // Three chains joined through one shared sink: three bodies, one island. c is ordered
        // before a, so a translates far down; a is ordered before b by whatever small margin the
        // seed gave it. Solving both needs b translated too — refusing is wrong.
        var graph = new LayoutGraph(
            [Node("a"), Node("a2"), Node("b"), Node("b2"), Node("c"), Node("c2"), Node("j")],
            [new("a", "a2"), new("b", "b2"), new("c", "c2"), new("a2", "j"), new("b2", "j"), new("c2", "j")],
            [new LayoutOrderConstraint("c", "a"), new LayoutOrderConstraint("a", "b")]
        );
        var result = new OrganicLayout().Compute(graph);
        Assert.True(result.Applied, result.Refusal ?? "");
        Assert.True(result.Positions["c"].Y < result.Positions["a"].Y || result.Positions["c"].X < result.Positions["a"].X);
        Assert.True(result.Positions["a"].Y < result.Positions["b"].Y || result.Positions["a"].X < result.Positions["b"].X);
    }
}
