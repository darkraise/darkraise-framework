using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Testing;

// The contract every portable engine test leans on: the fake lays text out the same way on every machine, its
// boxes grow with the text and the size, and its hit tests invert each other.
public sealed class FakeTextBackendTests
{
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static TextContent Content(string text, double sizePt = 24, PointD anchor = default) =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = new TextStyle
            {
                FontFamily = "Any",
                Weight = new FontWeight(400),
                SizePt = sizePt,
                Color = Black,
            },
            Anchor = anchor,
        };

    private static ITextLayout Layout(string text, double sizePt = 24) =>
        FakeTextBackend.Instance.CreateLayout(Content(text, sizePt), 72);

    private static int AlphaAt(RectI region, int x, int y) => (((y - region.Y) * region.Width) + (x - region.X)) * 4 + 3;

    [Fact]
    public void Metrics_GrowWithTheTextAndTheSize()
    {
        using var two = Layout("Hg");
        using var five = Layout("Hgxyz");
        using var big = Layout("Hg", 48);

        Assert.True(five.Metrics.Width > two.Metrics.Width);
        Assert.Equal(two.Metrics.Height, five.Metrics.Height);
        Assert.True(big.Metrics.Width > two.Metrics.Width);
        Assert.True(big.Metrics.Height > two.Metrics.Height);
    }

    [Fact]
    public void ClusterBoundaries_FollowGraphemeClusters()
    {
        // a + combining acute, b, one emoji as a surrogate pair.
        using var layout = Layout("áb\U0001F600");

        Assert.Equal(ImmutableArray.Create(0, 2, 3, 5), layout.ClusterBoundaries());
    }

    [Fact]
    public void HitTests_InvertEachOther()
    {
        const string text = "Hello world";
        using var layout = Layout(text);

        for (int caret = 0; caret <= text.Length; caret++)
        {
            var c = layout.HitTestTextPosition(caret);
            Assert.Equal(caret, layout.HitTestPoint(c.X + 0.5f, c.Y + (c.Height / 2)));
        }
    }

    [Fact]
    public void Rasterize_IsTheSameOnRepeatedCalls_AndInksEveryClusterButSpaces()
    {
        using var layout = FakeTextBackend.Instance.CreateLayout(Content("a b"), 72);
        var region = new RectI(0, 0, 64, 32);
        var first = new byte[region.Width * region.Height * 4];
        var second = new byte[first.Length];

        layout.RasterizeToBuffer(region, 1.0, first, TileFormat.Bgra8, CancellationToken.None);
        layout.RasterizeToBuffer(region, 1.0, second, TileFormat.Bgra8, CancellationToken.None);

        Assert.Equal(first, second);
        // One em is 24 px: 'a' covers x in [0, 14.4), the space advances to 21.6, 'b' covers [21.6, 36).
        Assert.Equal(255, first[AlphaAt(region, 7, 8)]);
        Assert.Equal(0, first[AlphaAt(region, 18, 8)]);
        Assert.Equal(255, first[AlphaAt(region, 28, 8)]);
        // Nothing below the ascent (19.2 px) is inked.
        Assert.Equal(0, first[AlphaAt(region, 7, 30)]);
    }

    [Fact]
    public void Rasterize_WritesTheSamePixelsAsRasterizeToBuffer()
    {
        var store = TileStore.CreateForTests(1L << 26);
        var surface = TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        using var layout = FakeTextBackend.Instance.CreateLayout(Content("Hg", 40, new PointD(20, 30)), 72);
        var region = new RectI(0, 0, 256, 256);

        layout.Rasterize(new ContentRasterRequest(region, 1.0, writer, CancellationToken.None));
        var expected = new byte[256 * 256 * 4];
        layout.RasterizeToBuffer(region, 1.0, expected, TileFormat.Bgra8, CancellationToken.None);

        Assert.True(writer.GetTileSpan(new TileIndex(0, 0)).SequenceEqual(expected));
        Assert.Contains(expected.Where((_, i) => i % 4 == 3), a => a == 255);
    }
}
