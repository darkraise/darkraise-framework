using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifCodecTests
{
    internal const int W = 9;
    internal const int H = 7;

    internal static readonly GifCodec Codec = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Encode_ThreeFrames_ReadsBackWithDelaysAndLoop(bool loopForever)
    {
        byte[][] pixels = [Frame(1), Frame(2), Frame(3)];
        TimeSpan[] delays = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(1000)];
        var buffers = pixels.Select(p => PixelBuffer.Wrap(p, W, H, PixelFormat.Bgra8, W * 4)).ToArray();

        using var output = new MemoryStream();
        Codec.Encode(
            buffers.Select((b, i) => new EncodeFrame(b, delays[i])),
            output,
            new GifEncoderOptions { LoopCount = loopForever ? 0 : 1 },
            CancellationToken.None
        );

        GifTestImage actual = GifTestReader.Read(output.ToArray());
        Assert.Equal([10, 4, 100], actual.Frames.Select(f => f.DelayCs));
        if (loopForever)
            Assert.Equal(0, actual.LoopCount);
        else
            Assert.Null(actual.LoopCount);
        Assert.Equal(3, actual.Frames.Count);
        for (int i = 0; i < 3; i++)
            AssertQuantised(pixels[i], new SizeI(W, H), actual.Frames[i].BgraStraight);
    }

    // The oracle is the quantiser itself: each pixel reads back as its palette entry, a transparent one by alpha 0.
    private static void AssertQuantised(byte[] source, SizeI size, byte[] decoded)
    {
        GifIndexedFrame indexed = GifPaletteBuilderTests.BuildWhole(source, size, PaletteDither.None);
        for (int p = 0; p < size.Width * size.Height; p++)
        {
            int index = indexed.Indices[p];
            if (index == indexed.TransparentIndex)
            {
                Assert.Equal(0, decoded[(p * 4) + 3]);
                continue;
            }
            byte[] expected = [indexed.Table[(index * 3) + 2], indexed.Table[(index * 3) + 1], indexed.Table[index * 3], 255];
            Assert.Equal(expected, decoded[(p * 4)..((p * 4) + 4)]);
        }
    }

    [Fact]
    public void Encode_PullsOneFrameAtATime()
    {
        using var output = new MemoryStream();

        Codec.Encode(DisposingFrames(), output, new GifEncoderOptions(), CancellationToken.None);

        Assert.Equal(3, GifTestReader.Read(output.ToArray()).Frames.Count);
    }

    [Fact]
    public void Encode_RefusesOtherFormats()
    {
        using PixelBuffer rgb = PixelBuffer.Allocate(W, H, PixelFormat.Rgb8);

        var ex = Assert.Throws<ArgumentException>(() =>
            Codec.Encode([new EncodeFrame(rgb)], new MemoryStream(), new GifEncoderOptions(), CancellationToken.None)
        );
        Assert.Contains("Bgra8 or Rgba8", ex.Message, StringComparison.Ordinal);
    }

    internal static byte[] Bgra(int w, int h, Func<int, int, (byte B, byte G, byte R, byte A)> pixel)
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

    internal static (byte B, byte G, byte R, byte A) Colour(int k, byte alpha = 255) =>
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

    internal static byte[] Write(SizeI size, bool loopForever, bool dither, params (byte[] Pixels, int DelayCs)[] frames)
    {
        using var output = new MemoryStream();
        Codec.Encode(
            frames.Select(f => new EncodeFrame(
                PixelBuffer.Wrap(f.Pixels, size.Width, size.Height, PixelFormat.Bgra8, size.Width * 4),
                TimeSpan.FromMilliseconds(f.DelayCs * 10)
            )),
            output,
            new GifEncoderOptions
            {
                LoopCount = loopForever ? 0 : 1,
                Dither = dither ? PaletteDither.FloydSteinberg : PaletteDither.None,
            },
            CancellationToken.None
        );
        return output.ToArray();
    }

    internal static EncodeFrame FrameOf(int width, int height, TimeSpan delay = default) =>
        new(PixelBuffer.Wrap(new byte[width * height * 4], width, height, PixelFormat.Bgra8, width * 4), delay);

    [Fact]
    public void TwoFrames_DecodeToTheSamePixels_Delays_AndRestoreToBackgroundDisposal()
    {
        var size = new SizeI(5, 4);
        byte[] first = Bgra(5, 4, (x, y) => x == 2 && y == 1 ? Colour(0, 0) : Colour(x % 3));
        byte[] second = Bgra(5, 4, (x, y) => (x + y) % 5 == 0 ? Colour(100 + y, 127) : Colour((10 * y) + x));

        byte[] file = Write(size, true, false, (first, 3), (second, 4));

        Assert.Equal("GIF89a", Encoding.ASCII.GetString(file, 0, 6));
        var image = GifTestReader.Read(file);
        Assert.Equal(size, image.Size);
        Assert.Equal(2, image.Frames.Count);
        Assert.Equal([3, 4], image.Frames.Select(f => f.DelayCs).ToArray());
        Assert.All(image.Frames, f => Assert.Equal(2, f.Disposal));
        Assert.Equal(Expected(first), image.Frames[0].BgraStraight);
        Assert.Equal(Expected(second), image.Frames[1].BgraStraight);
    }

    // Decision 8: LoopCount counts plays (0 forever); the NETSCAPE2.0 field counts repeats (0 forever).
    [Theory]
    [InlineData(1, null)]
    [InlineData(0, 0)]
    [InlineData(3, 2)]
    [InlineData(65_536, 65_535)]
    public void LoopCount_writes_the_netscape_count(int loopCount, int? netscapeCount)
    {
        byte[] pixels = Bgra(2, 2, (x, y) => Colour(x + y));
        using var output = new MemoryStream();
        Codec.Encode(
            [
                new EncodeFrame(PixelBuffer.Wrap(pixels, 2, 2, PixelFormat.Bgra8, 8), TimeSpan.FromMilliseconds(50)),
                new EncodeFrame(PixelBuffer.Wrap(pixels, 2, 2, PixelFormat.Bgra8, 8), TimeSpan.FromMilliseconds(50)),
            ],
            output,
            new GifEncoderOptions { LoopCount = loopCount },
            CancellationToken.None
        );
        byte[] file = output.ToArray();

        Assert.Equal(netscapeCount, GifTestReader.Read(file).LoopCount);
        Assert.Equal(netscapeCount is not null, Encoding.ASCII.GetString(file).Contains("NETSCAPE2.0", StringComparison.Ordinal));
        using var source = ByteSource.FromMemory(file);
        ImageInfo info = Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
        Assert.Equal(loopCount, info.Animation!.LoopCount);
    }

    [Fact]
    public void AStillGif_IsOneFrameWithDelayZero()
    {
        byte[] pixels = Bgra(3, 3, (x, y) => Colour((y * 3) + x));

        var image = GifTestReader.Read(Write(new SizeI(3, 3), false, false, (pixels, 0)));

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

        var image = GifTestReader.Read(Write(new SizeI(width, 3), false, false, (pixels, 2)));

        Assert.Equal(Expected(pixels), image.Frames[0].BgraStraight);
    }

    // 30,000 noisy pixels over 200 colours fill the 4,096-entry code table several times: the encoder's
    // clear-and-restart and its code-size growth are what this reads back.
    [Fact]
    public void ANoisyFrame_ExercisesCodeSizeGrowthAndTableResets()
    {
        var random = new Random(1234);
        byte[] pixels = Bgra(200, 150, (_, _) => Colour(random.Next(200)));

        var image = GifTestReader.Read(Write(new SizeI(200, 150), false, false, (pixels, 2)));

        Assert.Equal(Expected(pixels), image.Frames[0].BgraStraight);
    }

    [Fact]
    public void Dither_OnAnExactPaletteFrame_WritesTheSameBytes()
    {
        byte[] pixels = Bgra(8, 8, (x, y) => Colour((y * 8) + x));

        byte[] plain = Write(new SizeI(8, 8), true, false, (pixels, 4));
        byte[] dithered = Write(new SizeI(8, 8), true, true, (pixels, 4));

        Assert.Equal(plain, dithered);
    }

    [Fact]
    public void Encode_RefusesAFrameOfAnotherSize()
    {
        Assert.Throws<ArgumentException>(() =>
            Codec.Encode([FrameOf(2, 2), FrameOf(2, 3)], new MemoryStream(), new GifEncoderOptions(), CancellationToken.None)
        );
    }

    [Fact]
    public void Encode_RefusesANegativeOrOversizedDelay()
    {
        Assert.Throws<ArgumentException>(() =>
            Codec.Encode(
                [FrameOf(1, 1, TimeSpan.FromMilliseconds(-10))],
                new MemoryStream(),
                new GifEncoderOptions(),
                CancellationToken.None
            )
        );
        Assert.Throws<ArgumentException>(() =>
            Codec.Encode(
                [FrameOf(1, 1, TimeSpan.FromMilliseconds(655_360))],
                new MemoryStream(),
                new GifEncoderOptions(),
                CancellationToken.None
            )
        );
    }

    // Decision 9: the delay is truncated to whole centiseconds, so 59 ms writes 5 and 655,359 ms the largest, 65,535.
    [Theory]
    [InlineData(59, 5)]
    [InlineData(5, 0)]
    [InlineData(655_359, 65_535)]
    public void Encode_TruncatesTheDelayToWholeCentiseconds(int milliseconds, int centiseconds)
    {
        using var output = new MemoryStream();
        Codec.Encode(
            [FrameOf(1, 1, TimeSpan.FromMilliseconds(milliseconds)), FrameOf(1, 1, TimeSpan.FromMilliseconds(milliseconds))],
            output,
            new GifEncoderOptions(),
            CancellationToken.None
        );

        Assert.All(GifTestReader.Read(output.ToArray()).Frames, f => Assert.Equal(centiseconds, f.DelayCs));
    }

    [Fact]
    public void Encode_WithoutAFrame_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Codec.Encode([], new MemoryStream(), new GifEncoderOptions(), CancellationToken.None)
        );
    }

    [Fact]
    public void TheCanvas_MustBeAtMost65535PixelsPerSide()
    {
        Assert.Throws<ArgumentException>(() =>
            Codec.Encode([FrameOf(65_536, 1)], new MemoryStream(), new GifEncoderOptions(), CancellationToken.None)
        );
    }

    [Fact]
    public void Encode_LeavesTheStreamOpen()
    {
        using var output = new MemoryStream();

        Codec.Encode([FrameOf(1, 1)], output, new GifEncoderOptions(), CancellationToken.None);

        Assert.True(output.CanWrite);
    }

    private static IEnumerable<EncodeFrame> DisposingFrames()
    {
        PixelBuffer? previous = null;
        for (int i = 0; i < 3; i++)
        {
            previous?.Dispose();
            previous = PixelBuffer.Allocate(W, H, PixelFormat.Bgra8);
            Frame(i).CopyTo(previous.GetPlane(0));
            yield return new EncodeFrame(previous, TimeSpan.FromMilliseconds(50));
        }
        previous?.Dispose();
    }

    internal static byte[] Frame(int seed)
    {
        var bytes = new byte[W * H * 4];
        new Random(seed).NextBytes(bytes);
        for (int i = 3; i < bytes.Length; i += 4)
            bytes[i] = (byte)(i % 3 == 0 ? 0 : 255);
        return bytes;
    }

    [Fact]
    public void Cancelling_before_LZW_stops_the_frame()
    {
        using var cts = new CancellationTokenSource();
        using var output = new CancelOnGraphicControl(cts);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Codec.Encode([FrameOf(64, 64)], output, new GifEncoderOptions(), cts.Token)
        );

        byte[] written = output.ToArray();
        int descriptor = output.GraphicControlAt + 8;
        Assert.True(output.GraphicControlAt >= 0 && written.Length > descriptor + 9, $"{written.Length} bytes were written.");
        Assert.Equal(0x2C, written[descriptor]);
        int tableBytes = 3 << ((written[descriptor + 9] & 7) + 1);
        Assert.Equal(descriptor + 10 + tableBytes, written.Length);
    }

    // Cancels the token as soon as a graphic-control extension (21 F9) has been written to it.
    private sealed class CancelOnGraphicControl(CancellationTokenSource cts) : MemoryStream
    {
        public int GraphicControlAt { get; private set; } = -1;

        public override void Write(byte[] buffer, int offset, int count)
        {
            base.Write(buffer, offset, count);
            Check();
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            base.Write(buffer);
            Check();
        }

        public override void WriteByte(byte value)
        {
            base.WriteByte(value);
            Check();
        }

        private void Check()
        {
            if (GraphicControlAt >= 0)
                return;
            int at = GetBuffer().AsSpan(0, (int)Length).IndexOf((ReadOnlySpan<byte>)[0x21, 0xF9]);
            if (at < 0)
                return;
            GraphicControlAt = at;
            cts.Cancel();
        }
    }
}
