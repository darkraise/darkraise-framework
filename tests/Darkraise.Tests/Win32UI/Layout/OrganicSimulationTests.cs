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
    public void CompactShrinksASpreadOutRowWithoutOverlap()
    {
        var placed = new Dictionary<int, (float X, float Y)>();
        for (int i = 0; i < 4; i++)
            placed[i] = (i * 300f, 0f);
        OrganicSimulation.Compact(placed, Rank(4), Size, 40f, 16f);
        Assert.True(placed[3].X < 900f);
        for (int i = 1; i < 4; i++)
            Assert.True(placed[i].X >= placed[i - 1].X + 80f - 0.01f);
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
        Assert.Equal(80f, OrganicSimulation.RingRadius([0, 1, 2], Size, 40f, 80f));
        float wide = OrganicSimulation.RingRadius(Enumerable.Range(0, 12).ToList(), Size, 40f, 80f);
        Assert.True(wide > 80f);
        var (w, h) = OrganicSimulation.RingBox([0, 1, 2], Size, 40f, 16f, 80f);
        Assert.Equal(240f, w);
        Assert.Equal(196f, h);
    }

    [Fact]
    public void SimulateKeepsALinkedPairAboutASpringApartAndIsDeterministic()
    {
        var (o, _) = Adjacency(2, (0, 1));
        var depth = new Dictionary<int, int> { [0] = 0, [1] = 1 };
        float spring = 80f;
        var a = OrganicSimulation.Simulate([0, 1], o, Rank(2), spring, OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring, depth, 60f, 8);
        var b = OrganicSimulation.Simulate([0, 1], o, Rank(2), spring, OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring, depth, 60f, 8);
        Assert.Equal(a[0], b[0]);
        Assert.Equal(a[1], b[1]);
        float d = MathF.Sqrt(((a[1].X - a[0].X) * (a[1].X - a[0].X)) + ((a[1].Y - a[0].Y) * (a[1].Y - a[0].Y)));
        Assert.InRange(d, spring * 0.8f, spring * 1.8f);
        Assert.True(a[1].X > a[0].X, "flow bias: the target sits to the right");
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

    private static (float W, float H) Box(int id) => id == 0 ? (200f, 40f) : (40f, 40f);

    /// <summary>A spring between two bodies attached at their centres, the cards as big as the bodies.</summary>
    private static OrganicSimulation.BodySpring Spring(int a, int b) => new(a, b, 0f, 0f, Box(a).W, Box(a).H, 0f, 0f, Box(b).W, Box(b).H);

    [Fact]
    public void ASpringAttachedAtACardDrawsTheNeighbourToThatCardNotTheBodysCentre()
    {
        // Body 0 is 600 wide; its linked card sits at its left edge (offset -280 from the centre).
        // Body 1 must settle near that card, not a gap beyond body 0's far side.
        float restGap = 80f;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * restGap * restGap * restGap;
        var at = OrganicSimulation.SimulateBodies([0, 1], [new(0, 1, -280f, 0f, 40f, 40f, 0f, 0f, 40f, 40f)], Rank(2), id => id == 0 ? (600f, 40f) : (40f, 40f), restGap, repulsion);
        float cardX = at[0].X;
        Assert.True(MathF.Abs(at[1].X - cardX) < 300f, $"body 1 at {at[1]} is far from the card at x {cardX} of body 0 at {at[0]}");
    }

    [Fact]
    public void TwoLinkedBodiesRestAboutASpringApartEdgeToEdgeAndDeterministic()
    {
        float spring = 80f;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        var a = OrganicSimulation.SimulateBodies([0, 1], [Spring(0, 1)], Rank(2), Box, spring, repulsion);
        var b = OrganicSimulation.SimulateBodies([0, 1], [Spring(0, 1)], Rank(2), Box, spring, repulsion);
        Assert.Equal(a[0], b[0]);
        Assert.Equal(a[1], b[1]);
        Assert.True(a[1].X > a[0].X + 200f, $"flow bias: the target's box sits right of the source's; {a[0]} → {a[1]}");
        float gap = a[1].X - (a[0].X + 200f);
        Assert.InRange(gap, spring * 0.5f, spring * 2f);
    }

    [Fact]
    public void ABodyLinkedToTwoOthersStaysWithinASpringOfBoth()
    {
        float spring = 80f;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        var at = OrganicSimulation.SimulateBodies([0, 1, 2], [new(0, 2, 0f, 0f, 40f, 40f, 0f, 0f, 40f, 40f), new(1, 2, 0f, 0f, 40f, 40f, 0f, 0f, 40f, 40f)], Rank(3), _ => (40f, 40f), spring, repulsion);
        foreach (int parent in new[] { 0, 1 })
        {
            float d = MathF.Sqrt(((at[2].X - at[parent].X) * (at[2].X - at[parent].X)) + ((at[2].Y - at[parent].Y) * (at[2].Y - at[parent].Y)));
            Assert.True(d <= 40f + (2f * spring), $"2 at {at[2]} is {d} from {parent} at {at[parent]}");
        }
    }

    [Fact]
    public void SeparatedBodiesNeverOverlap()
    {
        float spring = 80f;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        var ids = Enumerable.Range(0, 6).ToList();
        var links = new List<OrganicSimulation.BodySpring> { Spring(0, 1), Spring(0, 2), Spring(1, 3), Spring(2, 3), Spring(3, 4), Spring(3, 5) };
        var at = OrganicSimulation.SimulateBodies(ids, links, Rank(6), Box, spring, repulsion);
        OrganicSimulation.Separate(at, Rank(6), Box, 40f, 16f);
        for (int a = 0; a < 6; a++)
            for (int b = a + 1; b < 6; b++)
            {
                var (aw, ah) = Box(a);
                var (bw, bh) = Box(b);
                bool overlap = at[a].X < at[b].X + bw && at[b].X < at[a].X + aw && at[a].Y < at[b].Y + bh && at[b].Y < at[a].Y + ah;
                Assert.False(overlap, $"{a} at {at[a]} overlaps {b} at {at[b]}");
            }
    }
}
