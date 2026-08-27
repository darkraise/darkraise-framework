namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicIslandPackerTests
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

        var packed = OrganicIslandPacker.Pack(
            islands,
            [new OrganicIslandPackingPrecedence(0, 1)],
            Gap,
            Gap,
            1.25f);
        var boxes = islands.ToDictionary(item => item.Id, item => Translate(item.Bounds, packed[item.Id]));

        Assert.True(ComesBefore(boxes[0], boxes[1]));
        AssertNoOverlap(boxes.Values);
    }

    [Fact]
    public void ReferenceBodiesRemainStructuralAcrossViewportAndLinkStyleVariations()
    {
        var graph = ReferenceGraph();
        OrganicIslandPackingHint PackingHint(string id) => id.StartsWith("decl-", StringComparison.Ordinal)
            ? new(PreferTop: true)
            : id == "world" ? new(PreferUpperLeft: true)
            : id.StartsWith("dialog-", StringComparison.Ordinal) ? new(PreferRightOrLower: true)
            : new();
        OrganicLayoutHint Hint(string id) => id switch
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
                AspectRatio = 0.55f,
                EdgeStyle = LayoutEdgeStyle.Orthogonal,
            },
        }.Compute(graph);
        var varied = new OrganicLayout
        {
            Options = new()
            {
                HintOf = Hint,
                PackingHintOf = PackingHint,
                AspectRatio = 3.4f,
                EdgeStyle = LayoutEdgeStyle.Curved,
            },
        }.Compute(graph);

        Assert.True(reference.Applied, reference.Refusal);
        Assert.True(varied.Applied, varied.Refusal);
        Assert.Equal(
            reference.Positions.OrderBy(pair => pair.Key),
            varied.Positions.OrderBy(pair => pair.Key));

        float declarationBottom = new[] { "decl-a", "decl-b", "decl-c" }
            .Max(id => reference.Positions[id].Y + graph.Footprint(id).Bottom);
        Assert.All(
            graph.Anchors.Where(node => !node.Id.StartsWith("decl-", StringComparison.Ordinal)),
            node => Assert.True(
                reference.Positions[node.Id].Y + graph.Footprint(node.Id).Y > declarationBottom,
                $"{node.Id} was not below the declaration ribbon"));

        string[] ringIds = ["state-a", "state-b", "state-c", "state-d", "state-e", "state-f"];
        var ringCentre = new GraphPoint(
            ringIds.Average(id => Centre(graph, reference, id).X),
            ringIds.Average(id => Centre(graph, reference, id).Y));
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
        float monotoneFraction = cascadeEdges.Count(edge =>
            Centre(graph, reference, edge.TargetId).X > Centre(graph, reference, edge.SourceId).X)
            / (float)cascadeEdges.Length;
        Assert.InRange(monotoneFraction, 0.90f, 1f);
        Assert.InRange(reference.Metrics.Width / reference.Metrics.Height, 1.1f, 1.5f);

        var world = Centre(graph, reference, "world");
        float planetAngle = Angle(world, Centre(graph, reference, "planet"));
        float closestSpoke = Enumerable.Range(0, 7)
            .Select(index => AngularDistance(planetAngle, Angle(world, Centre(graph, reference, $"world-leaf-{index}"))))
            .Min();
        Assert.True(closestSpoke >= MathF.PI / 9f, $"closest world spoke was only {closestSpoke} radians from the linked planet sector");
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
            Node("small-a", 86f, 42f), Node("small-a-leaf", 60f, 30f),
            Node("small-b", 74f, 38f), Node("small-b-leaf", 58f, 28f),
            Node("small-c", 82f, 40f), Node("small-c-leaf", 62f, 30f),
            Node("small-d", 70f, 34f), Node("small-d-leaf", 54f, 26f),
        };
        var edges = new List<LayoutEdge>
        {
            new("planet", "world"),
            new("dialog-root", "dialog-a"), new("dialog-root", "dialog-b"),
            new("dialog-a", "dialog-join"), new("dialog-b", "dialog-join"),
            new("dialog-join", "dialog-end"),
            new("small-a", "small-a-leaf"), new("small-b", "small-b-leaf"),
            new("small-c", "small-c-leaf"), new("small-d", "small-d-leaf"),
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

    private static GraphPoint Centre(LayoutGraph graph, LayoutResult result, string id)
    {
        var footprint = graph.Footprint(id);
        var position = result.Positions[id];
        return new GraphPoint(
            position.X + footprint.X + (footprint.Width / 2f),
            position.Y + footprint.Y + (footprint.Height / 2f));
    }

    private static GraphRect Translate(GraphRect rect, GraphPoint translation) =>
        new(rect.X + translation.X, rect.Y + translation.Y, rect.Width, rect.Height);

    private static bool ComesBefore(GraphRect before, GraphRect after) =>
        before.Y < after.Y || (before.Y == after.Y && before.X < after.X);

    private static void AssertNoOverlap(IEnumerable<GraphRect> boxes)
    {
        var list = boxes.ToArray();
        for (int first = 0; first < list.Length; first++)
        {
            for (int second = first + 1; second < list.Length; second++)
            {
                var a = list[first];
                var b = list[second];
                Assert.True(
                    a.Right + Gap <= b.X + GraphGeometry.Epsilon
                    || b.Right + Gap <= a.X + GraphGeometry.Epsilon
                    || a.Bottom + Gap <= b.Y + GraphGeometry.Epsilon
                    || b.Bottom + Gap <= a.Y + GraphGeometry.Epsilon,
                    $"{a} and {b} do not retain the component gap");
            }
        }
    }

    private static float Distance(GraphPoint left, GraphPoint right) =>
        MathF.Sqrt(((left.X - right.X) * (left.X - right.X)) + ((left.Y - right.Y) * (left.Y - right.Y)));

    private static float StandardDeviation(IReadOnlyList<float> values)
    {
        float mean = values.Average();
        return MathF.Sqrt(values.Sum(value => (value - mean) * (value - mean)) / values.Count);
    }

    private static float Angle(GraphPoint origin, GraphPoint point) =>
        MathF.Atan2(point.Y - origin.Y, point.X - origin.X);

    private static float AngularDistance(float left, float right)
    {
        float distance = MathF.Abs(left - right) % (2f * MathF.PI);
        return MathF.Min(distance, (2f * MathF.PI) - distance);
    }
}
