using System.Text;
using Darkraise.Imaging.Formats.Gif;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Gif;

public sealed class GifAnimationWriterTests
{
    private static byte[] Bgra(int w, int h, Func<int, int, (byte B, byte G, byte R, byte A)> pixel)
    {
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var (b, g, r, a) = pixel(x, y);
                int o = ((y * w) + x) * 4;
                bytes[o] = b;
                bytes[o + 1] = g;
                bytes[o + 2] = r;
                bytes[o + 3] = a;
            }
        }
        return bytes;
    }

    private static (byte B, byte G, byte R, byte A) Colour(int k, byte alpha = 255) =>
        ((byte)k, (byte)(255 - k), (byte)(k * 7), alpha);

    // What a GIF can hold: alpha >= 128 is opaque with its own colour, anything else is the transparent index.
    private static byte[] Expected(byte[] source)
    {
        var expected = new byte[source.Length];
        for (int i = 0; i < source.Length; i += 4)
        {
            if (source[i + 3] < 128)
                continue;
            expected[i] = source[i];
            expected[i + 1] = source[i + 1];
            expected[i + 2] = source[i + 2];
            expected[i + 3] = 255;
        }
        return expected;
    }

    private static byte[] Write(SizeI size, GifLoop loop, bool dither, params (byte[] Pixels, int Delay)[] frames)
    {
        using var ms = new MemoryStream();
        using (var writer = new GifAnimationWriter(ms, size, loop, dither))
        {
            foreach (var (pixels, delay) in frames)
                writer.AddFrame(pixels, delay);
            writer.Finish();
        }
        return ms.ToArray();
    }

    [Fact]
    public void TwoFrames_DecodeToTheSamePixels_Delays_AndRestoreToBackgroundDisposal()
    {
        var size = new SizeI(5, 4);
        byte[] first = Bgra(5, 4, (x, y) => x == 2 && y == 1 ? Colour(0, 0) : Colour(x % 3));
        byte[] second = Bgra(5, 4, (x, y) => (x + y) % 5 == 0 ? Colour(100 + y, 127) : Colour((10 * y) + x));

        byte[] file = Write(size, GifLoop.Forever, false, (first, 3), (second, 4));

        Assert.Equal("GIF89a", Encoding.ASCII.GetString(file, 0, 6));
        var image = GifTestReader.Read(file);
        Assert.Equal(size, image.Size);
        Assert.Equal(2, image.Frames.Count);
        Assert.Equal([3, 4], image.Frames.Select(f => f.DelayCs).ToArray());
        Assert.All(image.Frames, f => Assert.Equal(2, f.Disposal));
        Assert.Equal(Expected(first), image.Frames[0].BgraStraight);
        Assert.Equal(Expected(second), image.Frames[1].BgraStraight);
    }

    [Fact]
    public void Forever_WritesANetscapeBlockWithCountZero_AndOnceWritesNone()
    {
        byte[] pixels = Bgra(2, 2, (x, y) => Colour(x + y));

        byte[] forever = Write(new SizeI(2, 2), GifLoop.Forever, false, (pixels, 5));
        byte[] once = Write(new SizeI(2, 2), GifLoop.Once, false, (pixels, 5));

        Assert.Equal(0, GifTestReader.Read(forever).LoopCount);
        Assert.Contains("NETSCAPE2.0", Encoding.ASCII.GetString(forever));
        Assert.Null(GifTestReader.Read(once).LoopCount);
        Assert.DoesNotContain("NETSCAPE", Encoding.ASCII.GetString(once));
    }

    [Fact]
    public void AStillGif_IsOneFrameWithDelayZero()
    {
        byte[] pixels = Bgra(3, 3, (x, y) => Colour((y * 3) + x));

        var image = GifTestReader.Read(Write(new SizeI(3, 3), GifLoop.Once, false, (pixels, 0)));

        var frame = Assert.Single(image.Frames);
        Assert.Equal(0, frame.DelayCs);
        Assert.Equal(Expected(pixels), frame.BgraStraight);
    }

    // 1 colour needs a 2-entry table; 17 needs 5 bits; 255 plus a transparent entry fills all 256.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(5, true)]
    [InlineData(17, false)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    [InlineData(255, false)]
    [InlineData(255, true)]
    public void EveryPaletteSize_RoundTripsExactly(int colours, bool withTransparent)
    {
        int width = colours + (withTransparent ? 1 : 0);
        byte[] pixels = Bgra(width, 3, (x, y) => x < colours ? Colour((x + y) % colours) : Colour(0, 0));

        var image = GifTestReader.Read(Write(new SizeI(width, 3), GifLoop.Once, false, (pixels, 2)));

        Assert.Equal(Expected(pixels), image.Frames[0].BgraStraight);
    }

    // 30,000 noisy pixels over 200 colours fill the 4,096-entry code table several times: the encoder's
    // clear-and-restart and its code-size growth are what this reads back.
    [Fact]
    public void ANoisyFrame_ExercisesCodeSizeGrowthAndTableResets()
    {
        var random = new Random(1234);
        byte[] pixels = Bgra(200, 150, (_, _) => Colour(random.Next(200)));

        var image = GifTestReader.Read(Write(new SizeI(200, 150), GifLoop.Once, false, (pixels, 2)));

        Assert.Equal(Expected(pixels), image.Frames[0].BgraStraight);
    }

    [Fact]
    public void Dither_OnAnExactPaletteFrame_WritesTheSameBytes()
    {
        byte[] pixels = Bgra(8, 8, (x, y) => Colour((y * 8) + x));

        byte[] plain = Write(new SizeI(8, 8), GifLoop.Forever, false, (pixels, 4));
        byte[] dithered = Write(new SizeI(8, 8), GifLoop.Forever, true, (pixels, 4));

        Assert.Equal(plain, dithered);
    }

    [Fact]
    public void AddFrame_RejectsAPixelBufferOfTheWrongLength()
    {
        using var ms = new MemoryStream();
        using var writer = new GifAnimationWriter(ms, new SizeI(2, 2), GifLoop.Once, false);

        Assert.Throws<ArgumentException>(() => writer.AddFrame(new byte[15], 2));
    }

    [Fact]
    public void AddFrame_RejectsANegativeOrOversizedDelay()
    {
        using var ms = new MemoryStream();
        using var writer = new GifAnimationWriter(ms, new SizeI(1, 1), GifLoop.Once, false);

        Assert.Throws<ArgumentOutOfRangeException>(() => writer.AddFrame(new byte[4], -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.AddFrame(new byte[4], 65_536));
    }

    [Fact]
    public void Finish_WithoutAFrame_Throws()
    {
        using var ms = new MemoryStream();
        using var writer = new GifAnimationWriter(ms, new SizeI(1, 1), GifLoop.Once, false);

        Assert.Throws<InvalidOperationException>(() => writer.Finish());
    }

    [Fact]
    public void AddFrame_AfterFinish_Throws()
    {
        using var ms = new MemoryStream();
        using var writer = new GifAnimationWriter(ms, new SizeI(1, 1), GifLoop.Once, false);
        writer.AddFrame(new byte[4], 2);
        writer.Finish();

        Assert.Throws<InvalidOperationException>(() => writer.AddFrame(new byte[4], 2));
    }

    [Fact]
    public void TheCanvas_MustBeBetween1And65535PixelsPerSide()
    {
        using var ms = new MemoryStream();

        Assert.Throws<ArgumentOutOfRangeException>(() => new GifAnimationWriter(ms, new SizeI(0, 5), GifLoop.Once, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifAnimationWriter(ms, new SizeI(65_536, 1), GifLoop.Once, false));
    }

    [Fact]
    public void Dispose_LeavesTheStreamOpen()
    {
        using var ms = new MemoryStream();
        var writer = new GifAnimationWriter(ms, new SizeI(1, 1), GifLoop.Once, false);
        writer.AddFrame(new byte[4], 2);
        writer.Finish();

        writer.Dispose();

        Assert.True(ms.CanWrite);
    }
}
