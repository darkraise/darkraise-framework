namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Diagnostics;
using Darkraise.Games.DontStarve.Formats;

[Collection(AtlasTimingCollectionDefinition.Name)]
public class AtlasFreeSpaceTests
{
    private static List<AtlasRect> Rects(int[] flat)
    {
        var list = new List<AtlasRect>();
        for (int i = 0; i < flat.Length; i += 4)
            list.Add(new AtlasRect(flat[i], flat[i + 1], flat[i + 2], flat[i + 3]));
        return list;
    }

    // The stored block of a top-down pixel: columns on multiples of 4, rows counted from the stored (bottom) row.
    private static HashSet<(int Col, int Row)> BlocksOf(int canvasWidth, int canvasHeight, int x, int y, int w, int h)
    {
        var set = new HashSet<(int Col, int Row)>();
        for (int yy = Math.Max(0, y); yy < Math.Min(canvasHeight, y + h); yy++)
        for (int xx = Math.Max(0, x); xx < Math.Min(canvasWidth, x + w); xx++)
            set.Add((xx / 4, (canvasHeight - 1 - yy) / 4));
        return set;
    }

    private static (int X, int Y)? Oracle(int cw, int ch, IReadOnlyList<AtlasRect> occupied, int w, int h)
    {
        var taken = new HashSet<(int Col, int Row)>();
        foreach (var r in occupied)
            taken.UnionWith(BlocksOf(cw, ch, r.X, r.Y, r.Width, r.Height));
        for (int y = 0; y + h <= ch; y++)
        {
            if (y != 0 && (ch - y) % 4 != 0)
                continue;
            for (int x = 0; x + w <= cw; x += 4)
                if (!BlocksOf(cw, ch, x, y, w, h).Overlaps(taken))
                    return (x, y);
        }
        return null;
    }

    private static long BestOfThreeMs(Action work)
    {
        work();
        long best = long.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            var sw = Stopwatch.StartNew();
            work();
            best = Math.Min(best, sw.ElapsedMilliseconds);
        }
        return best;
    }

    [Theory]
    [InlineData(16, 8, new int[] { }, 4, 4, 0, 0)]
    [InlineData(16, 8, new[] { 0, 0, 5, 4 }, 4, 4, 8, 0)]
    [InlineData(32, 8, new[] { 0, 0, 8, 8 }, 8, 8, 8, 0)]
    [InlineData(8, 8, new[] { 0, 0, 8, 3 }, 4, 2, 0, 4)]
    [InlineData(16, 5, new[] { 0, 0, 16, 1 }, 4, 1, 0, 1)]
    [InlineData(16, 5, new[] { 0, 0, 16, 2 }, 4, 1, -1, -1)]
    [InlineData(8, 6, new[] { 0, 0, 8, 2 }, 4, 2, 0, 2)]
    [InlineData(8, 6, new[] { 0, 0, 8, 3 }, 4, 2, -1, -1)]
    [InlineData(8, 7, new[] { 0, 0, 8, 3 }, 4, 2, 0, 3)]
    [InlineData(8, 7, new[] { 0, 0, 8, 4 }, 4, 2, -1, -1)]
    [InlineData(8, 8, new[] { 20, 20, 5, 5, -10, -10, 12, 12 }, 4, 4, 4, 0)]
    public void Find_ReturnsTheFirstPositionOnTheStoredBlockGrid(
        int canvasWidth,
        int canvasHeight,
        int[] occupied,
        int width,
        int height,
        int expectedX,
        int expectedY
    )
    {
        var found = AtlasFreeSpace.Find(canvasWidth, canvasHeight, Rects(occupied), width, height);

        if (expectedX < 0)
            Assert.Null(found);
        else
            Assert.Equal<(int, int)?>((expectedX, expectedY), found);
    }

    [Fact]
    public void Find_ReturnsNull_WhenTheImageIsLargerThanTheCanvas()
    {
        Assert.Null(AtlasFreeSpace.Find(8, 8, [], 16, 4));
        Assert.Null(AtlasFreeSpace.Find(8, 8, [], 4, 9));
    }

    [Fact]
    public void Find_RejectsNonPositiveSizes()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AtlasFreeSpace.Find(8, 8, [], 0, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => AtlasFreeSpace.Find(8, 8, [], 4, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => AtlasFreeSpace.Find(0, 8, [], 4, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => AtlasFreeSpace.Find(8, 0, [], 4, 4));
    }

    [Fact]
    public void Find_AgreesWithAPerBlockScan_AndSharesNoStoredBlock_OnRandomCanvases()
    {
        var rnd = new Random(31);
        int placed = 0;
        for (int i = 0; i < 150; i++)
        {
            int cw = rnd.Next(4, 41),
                ch = rnd.Next(4, 33);
            var occupied = Enumerable
                .Range(0, rnd.Next(0, 10))
                .Select(_ => new AtlasRect(rnd.Next(-6, cw), rnd.Next(-6, ch), rnd.Next(0, 24), rnd.Next(0, 24)))
                .ToList();
            int w = rnd.Next(1, cw + 1),
                h = rnd.Next(1, ch + 1);

            var found = AtlasFreeSpace.Find(cw, ch, occupied, w, h);

            Assert.Equal(Oracle(cw, ch, occupied, w, h), found);
            if (found is { } at)
            {
                placed++;
                Assert.True(at.X % 4 == 0 && at.X + w <= cw && at.Y >= 0 && at.Y + h <= ch);
                var mine = BlocksOf(cw, ch, at.X, at.Y, w, h);
                foreach (var r in occupied)
                    Assert.False(
                        mine.Overlaps(BlocksOf(cw, ch, r.X, r.Y, r.Width, r.Height)),
                        $"case {i} shares a block with {r}"
                    );
            }
        }
        Assert.True(placed > 30, $"only {placed} of 150 random cases found room");
    }

    [Fact]
    public void Find_PlacesIntoTheLastFreeCellOfA1024RegionAtlas_Quickly()
    {
        var occupied = new List<AtlasRect>();
        for (int i = 0; i < 1023; i++)
            occupied.Add(new AtlasRect(i % 32 * 64, i / 32 * 64, 64, 64));

        (int X, int Y)? found = null;
        long ms = BestOfThreeMs(() => found = AtlasFreeSpace.Find(2048, 2048, occupied, 64, 64));

        Assert.Equal<(int, int)?>((31 * 64, 31 * 64), found);
        Assert.True(ms < 100, $"best of three took {ms} ms");
    }

    [Fact]
    public void Find_ReturnsNull_OnAFull1024RegionAtlas_Quickly()
    {
        var occupied = new List<AtlasRect>();
        for (int i = 0; i < 1024; i++)
            occupied.Add(new AtlasRect(i % 32 * 64, i / 32 * 64, 64, 64));

        (int X, int Y)? found = (0, 0);
        long ms = BestOfThreeMs(() => found = AtlasFreeSpace.Find(2048, 2048, occupied, 4, 4));

        Assert.Null(found);
        Assert.True(ms < 100, $"best of three took {ms} ms");
    }
}
