using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class SliceGeometryTests
{
    private static HashSet<(int X, int Y)> PixelsOf(IEnumerable<RectI> rects)
    {
        var set = new HashSet<(int X, int Y)>();
        foreach (var r in rects)
        {
            Assert.False(r.IsEmpty, "an empty rectangle was returned");
            for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
                Assert.True(set.Add((x, y)), $"pixel ({x},{y}) is covered by two returned rectangles");
        }
        return set;
    }

    private static HashSet<(int X, int Y)> Expected(RectI rect, IReadOnlyList<RectI> holes)
    {
        var set = new HashSet<(int X, int Y)>();
        for (int y = rect.Y; y < rect.Bottom; y++)
        for (int x = rect.X; x < rect.Right; x++)
            if (!holes.Any(h => !h.IsEmpty && h.Contains(new PointI(x, y))))
                set.Add((x, y));
        return set;
    }

    [Fact]
    public void NoHoles_ReturnsTheRectangleItself()
    {
        var rect = new RectI(3, 4, 10, 6);

        var result = SliceGeometry.Subtract(rect, []);

        Assert.Equal(new[] { rect }, result.ToArray());
    }

    [Fact]
    public void AHoleCoveringTheRectangle_LeavesNothing()
    {
        Assert.Empty(SliceGeometry.Subtract(new RectI(2, 2, 5, 5), [new RectI(0, 0, 20, 20)]));
    }

    [Fact]
    public void AnEmptyRectangle_LeavesNothing()
    {
        Assert.Empty(SliceGeometry.Subtract(new RectI(2, 2, 0, 5), [new RectI(50, 50, 4, 4)]));
    }

    [Fact]
    public void AHoleInTheMiddle_LeavesTheFrameAround()
    {
        var rect = new RectI(0, 0, 10, 10);

        var pixels = PixelsOf(SliceGeometry.Subtract(rect, [new RectI(3, 3, 4, 4)]));

        Assert.Equal(84, pixels.Count);
        Assert.DoesNotContain((3, 3), pixels);
        Assert.DoesNotContain((6, 6), pixels);
        Assert.Contains((2, 3), pixels);
        Assert.Contains((7, 6), pixels);
    }

    [Fact]
    public void OverlappingHoles_AreSubtractedOnce()
    {
        var rect = new RectI(0, 0, 10, 10);
        RectI[] holes = [new RectI(0, 0, 6, 6), new RectI(4, 4, 6, 6)];

        var pixels = PixelsOf(SliceGeometry.Subtract(rect, holes));

        Assert.Equal(32, pixels.Count);
        Assert.Equal(Expected(rect, holes), pixels);
    }

    [Fact]
    public void HolesOutsideTheRectangle_AndEmptyHoles_AreIgnored()
    {
        var rect = new RectI(0, 0, 10, 10);

        var pixels = PixelsOf(
            SliceGeometry.Subtract(rect, [new RectI(50, 50, 5, 5), new RectI(2, 2, 0, 3), new RectI(-9, -9, 5, 5)])
        );

        Assert.Equal(100, pixels.Count);
    }

    [Fact]
    public void RandomCases_MatchAPerPixelDifference()
    {
        var rnd = new Random(2024);
        for (int i = 0; i < 300; i++)
        {
            var rect = new RectI(rnd.Next(-4, 8), rnd.Next(-4, 8), rnd.Next(0, 14), rnd.Next(0, 14));
            var holes = Enumerable
                .Range(0, rnd.Next(0, 6))
                .Select(_ => new RectI(rnd.Next(-6, 16), rnd.Next(-6, 16), rnd.Next(0, 10), rnd.Next(0, 10)))
                .ToList();

            var result = SliceGeometry.Subtract(rect, holes);

            Assert.Equal(Expected(rect, holes), PixelsOf(result));
        }
    }
}
