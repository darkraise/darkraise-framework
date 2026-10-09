namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressSeedTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static (float[] X, float[] Y, StressStructure S) Seed(LayoutGraph graph, Func<string, Wedge>? wedgeOf = null)
    {
        var s = StressStructure.Build(graph);
        var x = new float[s.Count];
        var y = new float[s.Count];
        StressSeed.Place(s, 100f, wedgeOf, x, y);
        return (x, y, s);
    }

    [Fact]
    public void AnEastCascadeReadsEastWithChildrenStackedInRankOrder()
    {
        var graph = new LayoutGraph([Node("r"), Node("a"), Node("b"), Node("c")], [new("r", "a"), new("r", "b"), new("a", "c")]);
        var (x, y, s) = Seed(graph, _ => Wedge.East);

        int r = s.Index["r"],
            a = s.Index["a"],
            b = s.Index["b"],
            c = s.Index["c"];
        Assert.Equal(0f, x[r]);
        Assert.Equal(100f, x[a]);
        Assert.Equal(100f, x[b]);
        Assert.Equal(200f, x[c]);
        Assert.True(y[a] < y[b]);
        Assert.Equal(y[a], y[c]);
        Assert.Equal((y[a] + y[b]) / 2f, y[r], 3);
    }

    [Fact]
    public void AFullHubSpreadsItsChildrenOnACircle()
    {
        var graph = new LayoutGraph(
            [Node("h"), Node("a"), Node("b"), Node("c"), Node("d")],
            [new("h", "a"), new("h", "b"), new("h", "c"), new("h", "d")]
        );
        var (x, y, s) = Seed(graph, id => id == "h" ? Wedge.Full : Wedge.East);

        int h = s.Index["h"];
        var radii = new[] { "a", "b", "c", "d" }
            .Select(id =>
            {
                int i = s.Index[id];
                return MathF.Sqrt(((x[i] - x[h]) * (x[i] - x[h])) + ((y[i] - y[h]) * (y[i] - y[h])));
            })
            .ToArray();
        Assert.All(radii, r => Assert.Equal(100f, r, 2));
        Assert.Equal(
            4,
            new[] { "a", "b", "c", "d" }
                .Select(id => (MathF.Round(x[s.Index[id]]), MathF.Round(y[s.Index[id]])))
                .Distinct()
                .Count()
        );
    }

    [Fact]
    public void AutoIsEastUnderAParentAndFullAtARoot()
    {
        var graph = new LayoutGraph([Node("h"), Node("a"), Node("b"), Node("c")], [new("h", "a"), new("h", "b"), new("h", "c")]);
        var (x, y, s) = Seed(graph);

        int h = s.Index["h"];
        var xs = new[] { "a", "b", "c" }.Select(id => x[s.Index[id]]).ToArray();
        Assert.Contains(xs, v => v < x[h]);
    }

    [Fact]
    public void ARingIsARegularPolygonInCycleOrder()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a")]
        );
        var (x, y, s) = Seed(graph, _ => Wedge.East);

        int[] ring = s.Rings[0];
        float cx = ring.Average(i => x[i]);
        float cy = ring.Average(i => y[i]);
        var radii = ring.Select(i => MathF.Sqrt(((x[i] - cx) * (x[i] - cx)) + ((y[i] - cy) * (y[i] - cy)))).ToArray();
        Assert.All(radii, r => Assert.Equal(radii[0], r, 2));
        for (int k = 0; k < ring.Length; k++)
        {
            int i = ring[k],
                j = ring[(k + 1) % ring.Length];
            float chord = MathF.Sqrt(((x[i] - x[j]) * (x[i] - x[j])) + ((y[i] - y[j]) * (y[i] - y[j])));
            Assert.True(chord >= 100f - 1e-2f, $"chord {chord} shorter than L");
        }
    }

    [Fact]
    public void TheSameGraphSeedsTheSameWayTwice()
    {
        var graph = LayoutTestGraphs.Random(3, 30, 40, 5, 4);
        var (x1, y1, _) = Seed(graph);
        var (x2, y2, _) = Seed(graph);
        Assert.Equal(x1, x2);
        Assert.Equal(y1, y2);
    }
}
