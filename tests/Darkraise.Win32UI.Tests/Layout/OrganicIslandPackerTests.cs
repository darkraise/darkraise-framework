namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicIslandPackerTests(ITestOutputHelper output)
{
    private const float Gap = 32f;

    [Fact]
    public void LargestFirstPackingUsesFootprintBoundsAndLeavesTwoGapsBelowTheTopRibbon()
    {
        var islands = new OrganicIslandPackingItem[]
        {
            new(0, "declaration-b", 1, new GraphRect(-8f, -4f, 72f, 28f), new(PreferTop: true)),
            new(1, "world", 2, new GraphRect(-24f, -12f, 320f, 180f), new(PreferUpperLeft: true)),
            new(2, "dialog", 3, new GraphRect(0f, 0f, 150f, 110f), new(PreferRightOrLower: true)),
            new(3, "declaration-a", 0, new GraphRect(0f, 0f, 60f, 20f), new(PreferTop: true)),
        };

        var packed = OrganicIslandPacker.Pack(islands, [], Gap, Gap, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, packed[item.Id]));

        Assert.Equal(0f, boxes[3].X);
        Assert.Equal(0f, boxes[3].Y);
        Assert.True(boxes[0].X >= boxes[3].Right + Gap - GraphGeometry.Epsilon);
        float ribbonBottom = MathF.Max(boxes[0].Bottom, boxes[3].Bottom);
        Assert.True(boxes[1].Y >= ribbonBottom + (2f * Gap) - GraphGeometry.Epsilon);
        Assert.True(boxes[2].Y >= ribbonBottom + (2f * Gap) - GraphGeometry.Epsilon);
        Assert.Equal(0f, boxes[1].X);
        AssertNoOverlap(boxes.Values);
    }

    [Fact]
    public void SevenIslandPackingIsStableLandscapeAndHonoursPrecedence()
    {
        var islands = new OrganicIslandPackingItem[]
        {
            new(5, "small-c", 6, new GraphRect(-12f, -4f, 68f, 48f), new()),
            new(0, "world", 1, new GraphRect(-20f, -10f, 310f, 190f), new(PreferUpperLeft: true)),
            new(6, "dialog-b", 7, new GraphRect(0f, 0f, 120f, 96f), new(PreferRightOrLower: true)),
            new(2, "state-ring", 3, new GraphRect(-6f, -6f, 164f, 164f), new()),
            new(4, "small-b", 5, new GraphRect(0f, 0f, 82f, 60f), new()),
            new(1, "dialog-a", 2, new GraphRect(-4f, 0f, 180f, 126f), new(PreferRightOrLower: true)),
            new(3, "small-a", 4, new GraphRect(0f, -8f, 96f, 72f), new()),
        };
        OrganicIslandPackingPrecedence[] precedence = [new(1, 6)];

        var first = OrganicIslandPacker.Pack(islands, precedence, Gap, Gap, 1.25f);
        var second = OrganicIslandPacker.Pack(islands.Reverse().ToArray(), precedence, Gap, Gap, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, first[item.Id]));
        var extent = boxes.Values.Aggregate((left, right) => left.Union(right));

        Assert.Equal(first.OrderBy(pair => pair.Key), second.OrderBy(pair => pair.Key));
        Assert.InRange(extent.Width / extent.Height, 1.1f, 1.5f);
        Assert.True(ComesBefore(boxes[1], boxes[6]));
        AssertNoOverlap(boxes.Values);
    }

    [Fact]
    public void PrecedenceOverridesAreaOrderWithoutMergingTheIslands()
    {
        OrganicIslandPackingItem[] islands =
        [
            new(0, "small-before", 4, new GraphRect(0f, 0f, 60f, 40f), new()),
            new(1, "large-after", 0, new GraphRect(0f, 0f, 260f, 160f), new()),
            new(2, "free", 2, new GraphRect(0f, 0f, 100f, 70f), new()),
        ];

        var packed = OrganicIslandPacker.Pack(islands, [new OrganicIslandPackingPrecedence(0, 1)], Gap, Gap, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, packed[item.Id]));

        Assert.True(ComesBefore(boxes[0], boxes[1]));
        AssertNoOverlap(boxes.Values);
    }

    [Fact]
    public void HardPrecedenceUsesTheRepositoryOrderPredicateForPackerAndOrganic()
    {
        OrganicIslandPackingItem[] islands =
        [
            new(0, "free", 0, new GraphRect(0f, 0f, 100f, 100f), new()),
            new(1, "before", 1, new GraphRect(0f, 0f, 200f, 40f), new()),
            new(2, "after", 2, new GraphRect(0f, 0f, 10f, 10f), new()),
        ];
        var packed = OrganicIslandPacker.Pack(islands, [new OrganicIslandPackingPrecedence(1, 2)], Gap, Gap, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, packed[item.Id]));

        Assert.True(IsRepositoryOrdered(boxes[1], boxes[2]));
        AssertNoOverlap(boxes.Values);

        var graph = new LayoutGraph(
            [Node("free", 100f, 100f), Node("before", 200f, 40f), Node("after", 10f, 10f)],
            [],
            [new LayoutOrderConstraint("before", "after")]
        );
        var result = new OrganicLayout { Options = new() { PackingHintOf = _ => new OrganicIslandPackingHint() } }.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.True(IsRepositoryOrdered(At(graph, result, "before"), At(graph, result, "after")));
    }

    [Fact]
    public void TallLaterIslandsStillProduceAFeasibleLandscape()
    {
        OrganicIslandPackingItem[] islands =
        [
            Item(0, 100f, 50f),
            Item(1, 20f, 240f),
            Item(2, 24f, 210f),
            Item(3, 28f, 180f),
            Item(4, 32f, 150f),
            Item(5, 36f, 120f),
            Item(6, 40f, 90f),
        ];

        var packed = OrganicIslandPacker.Pack(islands, [], Gap, Gap, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, packed[item.Id]));
        var extent = boxes.Values.Aggregate((left, right) => left.Union(right));

        Assert.InRange(extent.Width / extent.Height, 1.1f, 1.5f);
        AssertNoOverlap(boxes.Values);
    }

    [Fact]
    public void FeasibleMixedSevenIslandCounterexampleIsLandscape()
    {
        OrganicIslandPackingItem[] islands =
        [
            Item(0, 96f, 59f),
            Item(1, 157f, 131f),
            Item(2, 157f, 86f),
            Item(3, 38f, 39f),
            Item(4, 69f, 52f),
            Item(5, 119f, 92f),
            Item(6, 33f, 116f),
        ];

        var first = OrganicIslandPacker.Pack(islands, [], 18f, 16f, 1.25f);
        var repeated = OrganicIslandPacker.Pack(islands.Reverse().ToArray(), [], 18f, 16f, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, first[item.Id]));
        var extent = boxes.Values.Aggregate((left, right) => left.Union(right));
        output.WriteLine("seven-island counterexample aspect={0}", extent.Width / extent.Height);

        Assert.Equal(first.OrderBy(pair => pair.Key), repeated.OrderBy(pair => pair.Key));
        Assert.InRange(extent.Width / extent.Height, 1.1f, 1.5f);
        AssertNoOverlap(boxes.Values, 18f, 16f);
    }

    [Fact]
    public void FeasibleMixedSevenIslandOrderCounterexampleIsLandscape()
    {
        OrganicIslandPackingItem[] islands =
        [
            Item(0, 148f, 50f),
            Item(1, 114f, 79f),
            Item(2, 84f, 64f),
            Item(3, 69f, 110f),
            Item(4, 132f, 81f),
            Item(5, 34f, 82f),
            Item(6, 85f, 130f),
        ];

        var first = OrganicIslandPacker.Pack(islands, [], 18f, 16f, 1.25f);
        var repeated = OrganicIslandPacker.Pack(islands.Reverse().ToArray(), [], 18f, 16f, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, first[item.Id]));
        var extent = boxes.Values.Aggregate((left, right) => left.Union(right));
        output.WriteLine("seven-island order counterexample aspect={0}", extent.Width / extent.Height);

        Assert.Equal(first.OrderBy(pair => pair.Key), repeated.OrderBy(pair => pair.Key));
        Assert.InRange(extent.Width / extent.Height, 1.1f, 1.5f);
        AssertNoOverlap(boxes.Values, 18f, 16f);
    }

    [Fact]
    public void FeasibleMixedSevenIslandPartitionCounterexampleIsLandscape()
    {
        OrganicIslandPackingItem[] islands =
        [
            Item(0, 144f, 135f),
            Item(1, 32f, 61f),
            Item(2, 110f, 126f),
            Item(3, 167f, 140f),
            Item(4, 116f, 75f),
            Item(5, 43f, 42f),
            Item(6, 116f, 133f),
        ];

        var first = OrganicIslandPacker.Pack(islands, [], 18f, 16f, 1.25f);
        var repeated = OrganicIslandPacker.Pack(islands.Reverse().ToArray(), [], 18f, 16f, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, first[item.Id]));
        var extent = boxes.Values.Aggregate((left, right) => left.Union(right));
        output.WriteLine("seven-island partition counterexample aspect={0}", extent.Width / extent.Height);

        Assert.Equal(first.OrderBy(pair => pair.Key), repeated.OrderBy(pair => pair.Key));
        Assert.InRange(extent.Width / extent.Height, 1.1f, 1.5f);
        AssertNoOverlap(boxes.Values, 18f, 16f);
    }

    [Fact]
    public void DeclarationRibbonWrapsAboveTheWorldAndKeepsTheGlobalAspect()
    {
        var islands = Enumerable
            .Range(0, 10)
            .Select(index => new OrganicIslandPackingItem(
                index,
                $"decl-{index:D2}",
                index,
                new GraphRect(0f, 0f, 100f, 20f),
                new OrganicIslandPackingHint(PreferTop: true)
            ))
            .Append(
                new OrganicIslandPackingItem(
                    10,
                    "world",
                    10,
                    new GraphRect(0f, 0f, 300f, 200f),
                    new OrganicIslandPackingHint(PreferUpperLeft: true)
                )
            )
            .ToArray();

        var packed = OrganicIslandPacker.Pack(islands, [], Gap, Gap, 1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, packed[item.Id]));
        var extent = boxes.Values.Aggregate((left, right) => left.Union(right));
        float ribbonBottom = Enumerable.Range(0, 10).Max(id => boxes[id].Bottom);

        Assert.InRange(extent.Width / extent.Height, 1.1f, 1.5f);
        Assert.True(boxes[10].Y >= ribbonBottom + (2f * Gap) - GraphGeometry.Epsilon);
        Assert.True(Enumerable.Range(0, 10).Select(id => boxes[id].Y).Distinct().Count() > 1);
        AssertNoOverlap(boxes.Values);
    }

    [Fact]
    public void SeededVariedRectanglesUsuallyMeetTheLandscapeContract()
    {
        const int seeds = 24;
        int landscapes = 0;
        for (int seed = 0; seed < seeds; seed++)
        {
            var random = new Random(0x51A7 + seed);
            var islands = Enumerable
                .Range(0, 36)
                .Select(index => new OrganicIslandPackingItem(
                    index,
                    $"s{seed:D2}-{index:D2}",
                    index,
                    new GraphRect(
                        index % 5 == 0 ? -8f : 0f,
                        index % 7 == 0 ? -6f : 0f,
                        random.Next(28, 181),
                        random.Next(24, 151)
                    ),
                    index == 0 ? new OrganicIslandPackingHint(PreferUpperLeft: true)
                        : index % 11 == 0 ? new OrganicIslandPackingHint(PreferRightOrLower: true)
                        : new()
                ))
                .ToArray();

            var first = OrganicIslandPacker.Pack(islands, [], 18f, 16f, 1.25f);
            var second = OrganicIslandPacker.Pack(islands.Reverse().ToArray(), [], 18f, 16f, 1.25f);
            var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, first[item.Id]));
            var extent = boxes.Values.Aggregate((left, right) => left.Union(right));

            Assert.Equal(first.OrderBy(pair => pair.Key), second.OrderBy(pair => pair.Key));
            AssertNoOverlap(boxes.Values, 18f, 16f);
            if (extent.Width / extent.Height is >= 1.1f and <= 1.5f)
                landscapes++;
        }

        output.WriteLine("seeded feasible landscapes={0}/{1}", landscapes, seeds);
        Assert.Equal(seeds, landscapes);
    }

    [Fact]
    public void LegacyNoHintPackingReproducesTheTaskEightCoordinates()
    {
        var disconnected = new LayoutGraph([Node("a", 40f, 20f), Node("b", 40f, 20f), Node("c", 40f, 20f)], []);
        var disconnectedResult = new OrganicLayout().Compute(disconnected);

        Assert.True(disconnectedResult.Applied, disconnectedResult.Refusal);
        Assert.Equal(new GraphPoint(0f, 0f), disconnectedResult.Positions["a"]);
        Assert.Equal(new GraphPoint(0f, 36f), disconnectedResult.Positions["b"]);
        Assert.Equal(new GraphPoint(0f, 72f), disconnectedResult.Positions["c"]);

        var multiIsland = new LayoutGraph(
            [Node("a", 40f, 20f), Node("b", 40f, 20f), Node("c", 40f, 20f), Node("d", 40f, 20f)],
            [new LayoutEdge("a", "b"), new LayoutEdge("c", "d")]
        );
        var multiIslandResult = new OrganicLayout().Compute(multiIsland);

        Assert.True(multiIslandResult.Applied, multiIslandResult.Refusal);
        Assert.Equal(new GraphPoint(0f, 0f), multiIslandResult.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), multiIslandResult.Positions["b"]);
        Assert.Equal(new GraphPoint(200f, 0f), multiIslandResult.Positions["c"]);
        Assert.Equal(new GraphPoint(280f, 0f), multiIslandResult.Positions["d"]);
    }

    [Fact]
    public void CyclicIslandPrecedenceRefusesStablyInsteadOfSelectingAnInvalidCandidate()
    {
        OrganicIslandPackingItem[] islands = [Item(0, 80f, 40f), Item(1, 80f, 40f)];
        OrganicIslandPackingPrecedence[] cycle = [new(0, 1), new(1, 0)];

        var first = Assert.Throws<OrganicIslandPackingPrecedenceException>(() =>
            OrganicIslandPacker.Pack(islands, cycle, Gap, Gap, 1.25f)
        );
        var second = Assert.Throws<OrganicIslandPackingPrecedenceException>(() =>
            OrganicIslandPacker.Pack(islands, cycle, Gap, Gap, 1.25f)
        );

        Assert.Equal(first.Message, second.Message);
        Assert.Contains("0", first.Message, StringComparison.Ordinal);
        Assert.Contains("1", first.Message, StringComparison.Ordinal);

        var self = Assert.Throws<OrganicIslandPackingPrecedenceException>(() =>
            OrganicIslandPacker.Pack([Item(7, 80f, 40f)], [new(7, 7)], Gap, Gap, 1.25f)
        );
        Assert.Contains("7", self.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AttachedQuotientNeighbourReservesThePlanetSectorOfAFullFan()
    {
        var nodes = new List<LayoutNode>
        {
            Node("g1", 50f, 24f),
            Node("g2", 50f, 24f),
            Node("planet", 84f, 42f),
            Node("world", 92f, 50f),
        };
        var edges = new List<LayoutEdge> { new("g1", "planet"), new("g2", "planet") };
        for (int index = 0; index < 9; index++)
        {
            nodes.Add(Node($"leaf-{index}", 60f, 30f));
            edges.Add(new($"leaf-{index}", "world"));
        }
        nodes.Add(new("leaf-0-port", new GraphSize(12f, 12f), "leaf-0", new GraphPoint(64f, 8f)));
        edges.Add(new("leaf-0-port", "planet"));
        var graph = new LayoutGraph(nodes, edges);
        var result = new OrganicLayout
        {
            Options = new()
            {
                HintOf = id => id == "world" ? OrganicLayoutHint.FanFull : OrganicLayoutHint.Auto,
                PackingHintOf = _ => new OrganicIslandPackingHint(),
            },
        }.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        int planetBody = Assert.Single(result.RigidGroups, group => group.NodeIds.Contains("planet")).BodyId;
        int worldBody = Assert.Single(result.RigidGroups, group => group.NodeIds.Contains("world")).BodyId;
        Assert.NotEqual(planetBody, worldBody);
        AssertNoEdgeCutsAFanSpoke(graph, result, "world");
    }

    private sealed record HintedPacks(
        OrganicIslandPackingOutcome Small,
        OrganicIslandPackingOutcome Medium,
        OrganicIslandPackingOutcome Large,
        OrganicIslandPackingOutcome Repeated,
        OrganicIslandPackingOutcome PartitionedSmall,
        OrganicIslandPackingOutcome PartitionedMedium,
        TimeSpan Elapsed
    );

    // Shared so the work-count test and its wall-clock budget pay for the six packs once.
    private static readonly Lazy<HintedPacks> SixHintedPacks = new(() =>
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var small = OrganicIslandPacker.PackDetailed(VariedItems(1_024), [], Gap, Gap, 1.25f);
        var medium = OrganicIslandPacker.PackDetailed(VariedItems(2_048), [], Gap, Gap, 1.25f);
        var large = OrganicIslandPacker.PackDetailed(VariedItems(4_096), [], Gap, Gap, 1.25f);
        var repeated = OrganicIslandPacker.PackDetailed(VariedItems(4_096).Reverse().ToArray(), [], Gap, Gap, 1.25f);
        var partitionedSmall = OrganicIslandPacker.PackDetailed(VariedItems(1_024), LayeredPrecedence(1_024), Gap, Gap, 1.25f);
        var partitionedMedium = OrganicIslandPacker.PackDetailed(VariedItems(2_048), LayeredPrecedence(2_048), Gap, Gap, 1.25f);
        watch.Stop();
        return new(small, medium, large, repeated, partitionedSmall, partitionedMedium, watch.Elapsed);
    });

    [Fact]
    public void LargeHintedPackingHasLogarithmicBalancedRowWork()
    {
        var (small, medium, large, repeated, partitionedSmall, partitionedMedium, _) = SixHintedPacks.Value;
        output.WriteLine(
            "balanced-row comparisons: 1024={0}, 2048={1}, 4096={2}",
            small.Diagnostics.RowComparisons,
            medium.Diagnostics.RowComparisons,
            large.Diagnostics.RowComparisons
        );
        output.WriteLine(
            "bounded partition probes: 1024={0}, 2048={1}; candidates={2}/{3}",
            partitionedSmall.Diagnostics.PartitionProbes,
            partitionedMedium.Diagnostics.PartitionProbes,
            partitionedSmall.Diagnostics.CandidateEvaluations,
            partitionedMedium.Diagnostics.CandidateEvaluations
        );

        Assert.Equal(1_024, small.Translations.Count);
        Assert.Equal(2_048, medium.Translations.Count);
        Assert.Equal(4_096, large.Translations.Count);
        Assert.Equal(30, small.Diagnostics.WidthCandidateCount);
        Assert.Equal(4, small.Diagnostics.OrderCandidateCount);
        Assert.Equal(120, small.Diagnostics.CandidateEvaluations);
        Assert.Equal(0, small.Diagnostics.PartitionProbes);
        Assert.Equal(150, partitionedSmall.Diagnostics.CandidateEvaluations);
        Assert.Equal(150, partitionedMedium.Diagnostics.CandidateEvaluations);
        Assert.Equal(280_380, partitionedSmall.Diagnostics.PartitionProbes);
        Assert.Equal(560_880, partitionedMedium.Diagnostics.PartitionProbes);
        Assert.InRange(
            partitionedMedium.Diagnostics.PartitionProbes / (double)partitionedSmall.Diagnostics.PartitionProbes,
            1.9d,
            2.1d
        );
        Assert.True(small.Diagnostics.RowComparisons > small.Diagnostics.ItemCount);
        AssertComparisonsAreNLogN(small.Diagnostics);
        AssertComparisonsAreNLogN(medium.Diagnostics);
        AssertComparisonsAreNLogN(large.Diagnostics);
        Assert.InRange(medium.Diagnostics.RowComparisons / (double)small.Diagnostics.RowComparisons, 1.5d, 2.7d);
        Assert.InRange(large.Diagnostics.RowComparisons / (double)medium.Diagnostics.RowComparisons, 1.5d, 2.7d);
        Assert.Equal(large.Translations.OrderBy(pair => pair.Key), repeated.Translations.OrderBy(pair => pair.Key));
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void LargeHintedPackingStaysWithinBudget()
    {
        var elapsed = SixHintedPacks.Value.Elapsed;
        output.WriteLine("six hinted packs={0}", elapsed);
        Assert.True(elapsed < TimeSpan.FromSeconds(8), $"hinted packing took {elapsed}");
    }

    [Fact]
    public void ReferenceBodiesRemainStructuralAcrossLinkStyleVariations()
    {
        var graph = ReferenceGraph();
        OrganicIslandPackingHint PackingHint(string id) =>
            id.StartsWith("decl-", StringComparison.Ordinal) ? new(PreferTop: true)
            : id == "world" ? new(PreferUpperLeft: true)
            : id.StartsWith("dialog-", StringComparison.Ordinal) ? new(PreferRightOrLower: true)
            : new();
        OrganicLayoutHint Hint(string id) =>
            id switch
            {
                "world" => OrganicLayoutHint.FanFull,
                _ when id.StartsWith("dialog-", StringComparison.Ordinal) => OrganicLayoutHint.Cascade,
                _ => OrganicLayoutHint.Auto,
            };

        var reference = new OrganicLayout
        {
            Options = new()
            {
                HintOf = Hint,
                PackingHintOf = PackingHint,
                EdgeStyle = LayoutEdgeStyle.Orthogonal,
            },
        }.Compute(graph);
        var varied = new OrganicLayout
        {
            Options = new()
            {
                HintOf = Hint,
                PackingHintOf = PackingHint,
                EdgeStyle = LayoutEdgeStyle.Curved,
            },
        }.Compute(graph);

        Assert.True(reference.Applied, reference.Refusal);
        Assert.True(varied.Applied, varied.Refusal);
        Assert.Equal(reference.Positions.OrderBy(pair => pair.Key), varied.Positions.OrderBy(pair => pair.Key));

        float declarationBottom = new[] { "decl-a", "decl-b", "decl-c" }.Max(id =>
            reference.Positions[id].Y + graph.Footprint(id).Bottom
        );
        Assert.All(
            graph.Anchors.Where(node => !node.Id.StartsWith("decl-", StringComparison.Ordinal)),
            node =>
                Assert.True(
                    reference.Positions[node.Id].Y + graph.Footprint(node.Id).Y > declarationBottom,
                    $"{node.Id} was not below the declaration ribbon"
                )
        );

        string[] ringIds = ["state-a", "state-b", "state-c", "state-d", "state-e", "state-f"];
        var ringCentre = new GraphPoint(
            ringIds.Average(id => Centre(graph, reference, id).X),
            ringIds.Average(id => Centre(graph, reference, id).Y)
        );
        var ringRadii = ringIds.Select(id => Distance(ringCentre, Centre(graph, reference, id))).ToArray();
        float ringCv = StandardDeviation(ringRadii) / ringRadii.Average();
        Assert.InRange(ringCv, 0f, 0.15f);

        LayoutEdge[] cascadeEdges =
        [
            new("dialog-root", "dialog-a"),
            new("dialog-root", "dialog-b"),
            new("dialog-a", "dialog-join"),
            new("dialog-b", "dialog-join"),
            new("dialog-join", "dialog-end"),
        ];
        float monotoneFraction =
            cascadeEdges.Count(edge => Centre(graph, reference, edge.TargetId).X > Centre(graph, reference, edge.SourceId).X)
            / (float)cascadeEdges.Length;
        Assert.InRange(monotoneFraction, 0.90f, 1f);
        Assert.InRange(reference.Metrics.Width / reference.Metrics.Height, 1.1f, 1.5f);

        AssertNoEdgeCutsAFanSpoke(graph, reference, "world");
    }

    private static LayoutGraph ReferenceGraph()
    {
        var nodes = new List<LayoutNode>
        {
            Node("decl-a", 72f, 24f, new GraphRect(-8f, -4f, 92f, 32f)),
            Node("decl-b", 64f, 24f),
            Node("decl-c", 80f, 24f),
            Node("planet", 84f, 42f),
            Node("world", 92f, 50f, new GraphRect(-14f, -8f, 120f, 70f)),
            Node("dialog-root", 76f, 36f),
            Node("dialog-a", 76f, 36f),
            Node("dialog-b", 76f, 36f),
            Node("dialog-join", 76f, 36f),
            Node("dialog-end", 76f, 36f),
            Node("small-a", 86f, 42f),
            Node("small-a-leaf", 60f, 30f),
            Node("small-b", 74f, 38f),
            Node("small-b-leaf", 58f, 28f),
            Node("small-c", 82f, 40f),
            Node("small-c-leaf", 62f, 30f),
            Node("small-d", 70f, 34f),
            Node("small-d-leaf", 54f, 26f),
        };
        var edges = new List<LayoutEdge>
        {
            new("planet", "world"),
            new("dialog-root", "dialog-a"),
            new("dialog-root", "dialog-b"),
            new("dialog-a", "dialog-join"),
            new("dialog-b", "dialog-join"),
            new("dialog-join", "dialog-end"),
            new("small-a", "small-a-leaf"),
            new("small-b", "small-b-leaf"),
            new("small-c", "small-c-leaf"),
            new("small-d", "small-d-leaf"),
        };
        for (int index = 0; index < 7; index++)
        {
            nodes.Add(Node($"world-leaf-{index}", 60f, 30f));
            edges.Add(new($"world-leaf-{index}", "world"));
        }
        for (int index = 0; index < 6; index++)
        {
            string id = $"state-{(char)('a' + index)}";
            nodes.Add(Node(id, 64f, 32f));
            if (index > 0)
                edges.Add(new($"state-{(char)('a' + index - 1)}", id));
        }
        edges.Add(new("state-f", "state-a"));
        return new LayoutGraph(nodes, edges);
    }

    private static LayoutNode Node(string id, float width, float height, GraphRect? clearance = null) =>
        new(id, new GraphSize(width, height), Clearance: clearance);

    private static OrganicIslandPackingItem Item(int id, float width, float height) =>
        new(id, $"item-{id:D3}", id, new GraphRect(0f, 0f, width, height), new());

    private static OrganicIslandPackingItem[] VariedItems(int count) =>
        Enumerable
            .Range(0, count)
            .Select(index => new OrganicIslandPackingItem(
                index,
                $"varied-{index:D5}",
                index % 17,
                new GraphRect(0f, 0f, 24f + ((index * 47) % 157), 20f + ((index * 31) % 139)),
                new OrganicIslandPackingHint(PreferUpperLeft: index == 0, PreferRightOrLower: index % 19 == 0)
            ))
            .ToArray();

    private static OrganicIslandPackingPrecedence[] LayeredPrecedence(int count) =>
        Enumerable.Range(7, count - 7).Select(index => new OrganicIslandPackingPrecedence(index - 7, index)).ToArray();

    private static void AssertComparisonsAreNLogN(OrganicIslandPackingDiagnostics diagnostics)
    {
        double limit =
            8d
            * diagnostics.WidthCandidateCount
            * diagnostics.OrderCandidateCount
            * diagnostics.ItemCount
            * Math.Ceiling(Math.Log2(diagnostics.ItemCount + 1d));
        Assert.True(
            diagnostics.RowComparisons <= limit,
            $"{diagnostics.RowComparisons} balanced-row comparisons exceeded {limit} for {diagnostics.ItemCount} items"
        );
    }

    private static GraphRect At(LayoutGraph graph, LayoutResult result, string id)
    {
        var footprint = graph.Footprint(id);
        var position = result.Positions[id];
        return new GraphRect(position.X + footprint.X, position.Y + footprint.Y, footprint.Width, footprint.Height);
    }

    /// <summary>
    /// No drawn link may cut a card on <paramref name="hub"/>'s fan. A hub's linked neighbour sits in
    /// another body, and the edge to it terminates at the hub in the middle of the ring, so it has to
    /// cross the ring to get there: the fan owes that corridor a free arc. Asserting an angle instead
    /// fixes an arbitrary number - the damage threshold is atan(cardHalfExtent / radius), so it moves
    /// with the radius and the card - and measures from the neighbour rather than from the line that
    /// would do the cutting, which forbids the neighbour sitting close behind the spoke it attaches
    /// to. That is the arrangement a dense drawing wants.
    /// </summary>
    private static void AssertNoEdgeCutsAFanSpoke(LayoutGraph graph, LayoutResult result, string hub)
    {
        var fan = Assert.Single(result.RigidGroups, group => group.NodeIds.Contains(hub));
        var spokes = fan
            .NodeIds.Where(id => !string.Equals(id, hub, StringComparison.Ordinal) && graph[id].ParentId is null)
            .ToArray();
        Assert.NotEmpty(spokes);

        foreach (string spoke in spokes)
        {
            var card = GrownCard(graph, result, spoke);
            foreach (var edge in graph.Edges)
            {
                if (
                    string.Equals(graph.AnchorOf(edge.SourceId), spoke, StringComparison.Ordinal)
                    || string.Equals(graph.AnchorOf(edge.TargetId), spoke, StringComparison.Ordinal)
                )
                    continue;

                Assert.False(
                    GraphGeometry.SegmentIntersectsRect(
                        DrawnCentre(graph, result, edge.SourceId),
                        DrawnCentre(graph, result, edge.TargetId),
                        card
                    ),
                    $"link {edge.SourceId} -> {edge.TargetId} cuts fan spoke {spoke} at {card}"
                );
            }
        }
    }

    /// <summary>The centre a link is drawn from. A port carries no position of its own: it rides on
    /// its parent at a fixed offset, so its centre has to be resolved through the parent.</summary>
    private static GraphPoint DrawnCentre(LayoutGraph graph, LayoutResult result, string id)
    {
        var node = graph[id];
        if (node.ParentId is null)
            return Centre(graph, result, id);

        var parent = result.Positions[node.ParentId];
        return new GraphPoint(
            parent.X + node.Offset.X + (node.Size.Width / 2f),
            parent.Y + node.Offset.Y + (node.Size.Height / 2f)
        );
    }

    /// <summary>A node's presentation rectangle with the layout's own gap around it, so a link that
    /// only grazes the card still counts.</summary>
    private static GraphRect GrownCard(LayoutGraph graph, LayoutResult result, string id)
    {
        var footprint = graph.Footprint(id);
        var position = result.Positions[id];
        return new GraphRect(
            position.X + footprint.X - Gap,
            position.Y + footprint.Y - Gap,
            footprint.Width + (2f * Gap),
            footprint.Height + (2f * Gap)
        );
    }

    private static GraphPoint Centre(LayoutGraph graph, LayoutResult result, string id)
    {
        var footprint = graph.Footprint(id);
        var position = result.Positions[id];
        return new GraphPoint(
            position.X + footprint.X + (footprint.Width / 2f),
            position.Y + footprint.Y + (footprint.Height / 2f)
        );
    }

    private static GraphRect Translate(GraphRect rect, GraphPoint translation) =>
        new(rect.X + translation.X, rect.Y + translation.Y, rect.Width, rect.Height);

    private static bool ComesBefore(GraphRect before, GraphRect after) =>
        before.Y < after.Y || (before.Y == after.Y && before.X < after.X);

    private static bool IsRepositoryOrdered(GraphRect before, GraphRect after) =>
        after.Y > before.Y || (after.Y == before.Y && after.X > before.X);

    private static void AssertNoOverlap(IEnumerable<GraphRect> boxes, float gapX = Gap, float? gapY = null)
    {
        float verticalGap = gapY ?? gapX;
        var list = boxes.ToArray();
        for (int first = 0; first < list.Length; first++)
        {
            for (int second = first + 1; second < list.Length; second++)
            {
                var a = list[first];
                var b = list[second];
                Assert.True(
                    a.Right + gapX <= b.X + GraphGeometry.Epsilon
                        || b.Right + gapX <= a.X + GraphGeometry.Epsilon
                        || a.Bottom + verticalGap <= b.Y + GraphGeometry.Epsilon
                        || b.Bottom + verticalGap <= a.Y + GraphGeometry.Epsilon,
                    $"{a} and {b} do not retain the component gap"
                );
            }
        }
    }

    private static float Distance(GraphPoint left, GraphPoint right) =>
        MathF.Sqrt(((left.X - right.X) * (left.X - right.X)) + ((left.Y - right.Y) * (left.Y - right.Y)));

    private static float StandardDeviation(float[] values)
    {
        float mean = values.Average();
        return MathF.Sqrt(values.Sum(value => (value - mean) * (value - mean)) / values.Length);
    }

    private static float Angle(GraphPoint origin, GraphPoint point) => MathF.Atan2(point.Y - origin.Y, point.X - origin.X);

    private static float AngularDistance(float left, float right)
    {
        float distance = MathF.Abs(left - right) % (2f * MathF.PI);
        return MathF.Min(distance, (2f * MathF.PI) - distance);
    }
}
