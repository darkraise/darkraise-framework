using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Text;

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

    [Fact]
    public void AParagraph_WrapsAtItsBoxWidth()
    {
        var content = Content("abcd") with { Kind = TextKind.Paragraph, BoxSize = new SizeD(30, 100) };
        using var layout = FakeTextBackend.Instance.CreateLayout(content, 72);
        using var unwrapped = Layout("abcd");

        // a and b fit in 30 px (28.8); c would end at 43.2, so c and d start the second line.
        AssertRect(new RectD(0, 0, 28.8, 48), layout.Metrics);
        AssertRect(new RectD(0, 0, 57.6, 24), unwrapped.Metrics);
    }

    [Theory]
    [InlineData("ab\ncd")]
    [InlineData("ab\r\ncd")]
    public void ALineBreak_StartsTheNextLine(string text)
    {
        using var layout = Layout(text);
        int c = text.IndexOf('c');

        Assert.Equal(48, layout.Metrics.Height);
        var caret = layout.HitTestTextPosition(c);
        Assert.Equal(0, caret.X);
        Assert.Equal(24, caret.Y);
    }

    [Fact]
    public void HitTestTextRange_GivesOneRectPerLine()
    {
        using var layout = Layout("ab\ncd");

        var rects = layout.HitTestTextRange(1, 3);

        Assert.Equal(2, rects.Length);
        AssertRect(new RectD(14.4, 0, 14.4, 24), rects[0]);
        AssertRect(new RectD(0, 24, 14.4, 24), rects[1]);
    }

    private static void AssertRect(RectD expected, RectD actual)
    {
        Assert.Equal(expected.X, actual.X, precision: 9);
        Assert.Equal(expected.Y, actual.Y, precision: 9);
        Assert.Equal(expected.Width, actual.Width, precision: 9);
        Assert.Equal(expected.Height, actual.Height, precision: 9);
    }

    [Fact]
    public void RasterizeToBuffer_At16Bits_ExpandsEachSampleBy257()
    {
        var content = Content("a") with { Style = Content("a").Style with { Color = new ColorRgba(200, 100, 50, 255) } };
        using var layout = FakeTextBackend.Instance.CreateLayout(content, 72);
        var region = new RectI(0, 0, 16, 16);
        var pixels = new byte[region.Width * region.Height * 8];

        layout.RasterizeToBuffer(region, 1.0, pixels, TileFormat.Bgra16, CancellationToken.None);

        var pixel = MemoryMarshal.Cast<byte, ushort>(pixels.AsSpan(((8 * region.Width) + 7) * 8, 8));
        Assert.Equal(new ushort[] { 50 * 257, 100 * 257, 200 * 257, 255 * 257 }, pixel.ToArray());
    }

    [Fact]
    public void AContentTransform_MapsTheBoxes()
    {
        var region = new RectI(0, 0, 64, 64);
        var plain = new byte[region.Width * region.Height * 4];
        var scaled = new byte[plain.Length];
        using (var layout = FakeTextBackend.Instance.CreateLayout(Content("a"), 72))
            layout.RasterizeToBuffer(region, 1.0, plain, TileFormat.Bgra8, CancellationToken.None);
        using (var layout = FakeTextBackend.Instance.CreateLayout(Content("a") with { Transform = Matrix3x2D.Scale(2, 2) }, 72))
            layout.RasterizeToBuffer(region, 1.0, scaled, TileFormat.Bgra8, CancellationToken.None);

        // 'a' covers x [0, 14.4) and y [0, 19.2); doubled, it covers x [0, 28.8) and y [0, 38.4).
        Assert.Equal(0, plain[AlphaAt(region, 20, 30)]);
        Assert.Equal(255, scaled[AlphaAt(region, 20, 30)]);
        Assert.Equal(0, scaled[AlphaAt(region, 40, 30)]);
    }
}
