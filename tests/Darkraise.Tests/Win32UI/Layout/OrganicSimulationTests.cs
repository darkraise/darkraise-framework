namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicSimulationTests
{
    private static (float W, float H) Size(int _) => (40f, 20f);

    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    private static IReadOnlyList<IReadOnlyList<int>> SpokesOf(IReadOnlyList<int> hubOf)
    {
        var spokes = Enumerable.Range(0, hubOf.Count).Select(_ => new List<int>()).ToArray();
        for (int node = 0; node < hubOf.Count; node++)
            if (hubOf[node] >= 0)
                spokes[hubOf[node]].Add(node);
        return spokes;
    }

    [Fact]
    public void SeparatePushesOverlappingCardsApartHigherRankMoving()
    {
        var placed = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (10f, 5f) };
        OrganicSimulation.Separate(placed, Rank(2), Size, 40f, 16f);
        Assert.Equal((0f, 0f), placed[0]);
        bool apart = placed[1].X >= 80f || placed[1].Y >= 36f;
        Assert.True(apart, $"{placed[1]}");
    }

    [Fact]
    public void LayRingPutsMembersOnACircleClockwiseFromTheTop()
    {
        var placed = new Dictionary<int, (float X, float Y)>();
        OrganicSimulation.LayRing(placed, [0, 1, 2, 3], 100f, 100f, 60f, Size);
        Assert.Equal((80f, 30f), placed[0]);
        Assert.Equal((140f, 90f), placed[1]);
        Assert.Equal((80f, 150f), placed[2]);
        Assert.Equal((20f, 90f), placed[3]);
    }

    [Fact]
    public void RingRadiusFitsTheMembersAndNeverBelowTheSpring()
    {
        Assert.Equal(80f, OrganicSimulation.RingRadius([0, 1, 2], Size, 40f, 16f, 80f));
        float wide = OrganicSimulation.RingRadius(Enumerable.Range(0, 12).ToList(), Size, 40f, 16f, 80f);
        Assert.True(wide > 80f);
        var (w, h) = OrganicSimulation.RingBox([0, 1, 2], Size, 40f, 16f, 80f);
        Assert.Equal(240f, w);
        Assert.Equal(196f, h);
    }

    /// <summary>
    /// Sixteen near-square cards on one ring, the shape and size begin.svr's state loop takes in
    /// Simple mode. The radius is sized by arc length, but the cards are axis-aligned boxes: at
    /// the diagonal positions of the circle an arc's worth of chord splits into components that
    /// are both smaller than the card, so neighbours overlap even though the arc "fits" them.
    /// The radius must hold the gap-grown card diagonal as a chord between neighbours.
    /// </summary>
    [Fact]
    public void RingMembersNeverOverlapAtAnyAngleOfTheCircle()
    {
        const float columnGap = 8f;
        const float rowGap = 4f;
        static (float W, float H) Card(int _) => (37f, 55f);
        var order = Enumerable.Range(0, 16).ToList();

        float radius = OrganicSimulation.RingRadius(order, Card, columnGap, rowGap, 45f);
        var placed = new Dictionary<int, (float X, float Y)>();
        OrganicSimulation.LayRing(placed, order, 1000f, 1000f, radius, Card);

        for (int first = 0; first < order.Count; first++)
        {
            for (int second = first + 1; second < order.Count; second++)
            {
                var a = placed[order[first]];
                var b = placed[order[second]];
                var (aw, ah) = Card(order[first]);
                var (bw, bh) = Card(order[second]);
                bool apart = a.X + aw <= b.X || b.X + bw <= a.X || a.Y + ah <= b.Y || b.Y + bh <= a.Y;
                Assert.True(apart, $"ring members {first} and {second} overlap: {a} {aw}x{ah} vs {b} {bw}x{bh} at radius {radius}");
            }
        }
    }

    [Fact]
    public void SpokesGoOnTheirHubsRingConstrainedOnesOnTheEastToSouthQuarter()
    {
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (0, 3), (0, 4));
        var hub = OrganicSubstructures.Spokes(5, o, i);
        var inCore = new bool[5];
        inCore[0] = true;
        var constrained = new bool[5];
        constrained[1] = constrained[2] = true;
        var fans = OrganicSubstructures.Fans(5, hub, inCore, o, i, constrained, Size, _ => FanSpan.Full, 40f, 16f, 80f);
        var placed = new Dictionary<int, (float X, float Y)> { [0] = (100f, 100f) };
        OrganicSimulation.PlaceSpokes(placed, hub, SpokesOf(hub), [0], fans, o, i, constrained, Rank(5), Size, _ => FanSpan.Full);
        float radius = fans[0]!.Value.Radius;
        (float X, float Y) centre = (120f, 110f);
        foreach (int s in new[] { 1, 2, 3, 4 })
        {
            var (cx, cy) = (placed[s].X + 20f, placed[s].Y + 10f);
            float d = MathF.Sqrt(((cx - centre.X) * (cx - centre.X)) + ((cy - centre.Y) * (cy - centre.Y)));
            Assert.Equal(radius, d, 1.5f);
        }

        // Ordered spokes sit right of and below the hub, 1 above 2 so (Y, X) sorts them in rank order.
        Assert.True(placed[1].X + 20f > centre.X && placed[1].Y + 10f > centre.Y);
        Assert.True(placed[2].X + 20f > centre.X && placed[2].Y + 10f > centre.Y);
        Assert.True(placed[1].Y < placed[2].Y);
    }

    [Fact]
    public void AnEastHubFansItsTargetsToTheRight()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var hub = OrganicSubstructures.Spokes(4, o, i);
        var inCore = new bool[4];
        inCore[0] = true;
        var fans = OrganicSubstructures.Fans(4, hub, inCore, o, i, new bool[4], Size, _ => FanSpan.East, 40f, 16f, 80f);
        var placed = new Dictionary<int, (float X, float Y)> { [0] = (100f, 100f) };
        OrganicSimulation.PlaceSpokes(placed, hub, SpokesOf(hub), [0], fans, o, i, new bool[4], Rank(4), Size, _ => FanSpan.East);
        foreach (int s in new[] { 1, 2, 3 })
            Assert.True(placed[s].X + 20f > 120f, $"spoke {s} at {placed[s]}");
    }

    [Fact]
    public void FullFanRadiusKeepsNineTallSpokeFootprintsClearMutation()
    {
        var links = Enumerable.Range(1, 9).Select(spoke => (spoke, 0))
            .Concat([(10, 0), (11, 0)])
            .ToArray();
        var (outgoing, incoming) = Adjacency(12, links);
        int[] hub = Enumerable.Repeat(-1, 12).ToArray();
        foreach (int spoke in Enumerable.Range(1, 9))
            hub[spoke] = 0;
        var inCore = new bool[12];
        inCore[0] = inCore[10] = inCore[11] = true;
        (float W, float H) Tall(int _) => (36f, 55f);
        var fans = OrganicSubstructures.Fans(
            12,
            hub,
            inCore,
            outgoing,
            incoming,
            new bool[12],
            Tall,
            _ => FanSpan.Full,
            40f,
            8f,
            52f);
        for (int firstBlock = 0; firstBlock < 16; firstBlock++)
        for (int secondBlock = firstBlock + 1; secondBlock < 16; secondBlock++)
        {
            var placed = new Dictionary<int, (float X, float Y)> { [0] = (100f, 100f) };
            OrganicSimulation.PlaceSpokes(
                placed,
                hub,
                SpokesOf(hub),
                [0],
                fans,
                outgoing,
                incoming,
                new bool[12],
                Rank(12),
                Tall,
                _ => FanSpan.Full,
                new Dictionary<int, IReadOnlyList<float>>
                {
                    [0] = [firstBlock * MathF.PI / 8f, secondBlock * MathF.PI / 8f],
                });

            for (int first = 1; first <= 9; first++)
            for (int second = first + 1; second <= 9; second++)
            {
                var a = new GraphRect(placed[first].X, placed[first].Y, 36f, 55f);
                var b = new GraphRect(placed[second].X, placed[second].Y, 36f, 55f);
                bool overlaps = a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
                Assert.False(overlaps,
                    $"blocked {firstBlock}/{secondBlock}, spokes {first}/{second}: {a} / {b}");
            }
        }
    }

    [Fact]
    public void FullFanKeepsNineWideSpokesClearOfEachOther()
    {
        // begin.svr's shape at Standard card size: a full-span hub with nine leaf spokes and two
        // core neighbours. Fans sizes the radius so a card diagonal fits between neighbouring
        // spokes; PlaceSpokes must deliver that separation whatever directions the neighbours
        // block. It is judged by the predicate the body freeze uses, which counts cards that
        // merely touch - a shared border is a collision no later stage can undo.
        var links = Enumerable.Range(1, 9).Select(spoke => (spoke, 0))
            .Concat([(10, 0), (11, 0)])
            .ToArray();
        var (outgoing, incoming) = Adjacency(12, links);
        int[] hub = Enumerable.Repeat(-1, 12).ToArray();
        foreach (int spoke in Enumerable.Range(1, 9))
            hub[spoke] = 0;
        var inCore = new bool[12];
        inCore[0] = inCore[10] = inCore[11] = true;
        (float W, float H) Wide(int _) => (138f, 38f);
        var fans = OrganicSubstructures.Fans(
            12, hub, inCore, outgoing, incoming, new bool[12], Wide, _ => FanSpan.Full, 16f, 8f, 154f);

        for (int firstBlock = 0; firstBlock < 16; firstBlock++)
        for (int secondBlock = firstBlock + 1; secondBlock < 16; secondBlock++)
        {
            var placed = new Dictionary<int, (float X, float Y)> { [0] = (100f, 100f) };
            OrganicSimulation.PlaceSpokes(
                placed, hub, SpokesOf(hub), [0], fans, outgoing, incoming, new bool[12],
                Rank(12), Wide, _ => FanSpan.Full,
                new Dictionary<int, IReadOnlyList<float>>
                {
                    [0] = [firstBlock * MathF.PI / 8f, secondBlock * MathF.PI / 8f],
                });

            for (int first = 1; first <= 9; first++)
            for (int second = first + 1; second <= 9; second++)
            {
                var a = new GraphRect(placed[first].X, placed[first].Y, 138f, 38f);
                var b = new GraphRect(placed[second].X, placed[second].Y, 138f, 38f);
                Assert.False(a.Overlaps(b),
                    $"blocked {firstBlock}/{secondBlock}, spokes {first}/{second}: {a} / {b}");
            }
        }
    }
}
