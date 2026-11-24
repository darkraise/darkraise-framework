using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Formats.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifCodecTests
{
    private const int W = 9;
    private const int H = 7;

    private static readonly GifCodec Codec = new();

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
            new GifEncoderOptions { LoopForever = loopForever },
            CancellationToken.None
        );
        using var expected = new MemoryStream();
        using (var writer = new GifAnimationWriter(expected, new SizeI(W, H), loopForever ? GifLoop.Forever : GifLoop.Once, dither: false))
        {
            int[] cs = [10, 4, 100];
            for (int i = 0; i < 3; i++)
                writer.AddFrame(pixels[i], cs[i]);
            writer.Finish();
        }

        GifTestImage actual = GifTestReader.Read(output.ToArray());
        GifTestImage reference = GifTestReader.Read(expected.ToArray());
        Assert.Equal([10, 4, 100], actual.Frames.Select(f => f.DelayCs));
        Assert.Equal(reference.LoopCount, actual.LoopCount);
        if (loopForever)
            Assert.Equal(0, actual.LoopCount);
        Assert.Equal(3, actual.Frames.Count);
        for (int i = 0; i < 3; i++)
            Assert.Equal(reference.Frames[i].BgraStraight, actual.Frames[i].BgraStraight);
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
        using PixelBuffer rgba = PixelBuffer.Allocate(W, H, PixelFormat.Rgba8);

        var ex = Assert.Throws<ArgumentException>(() =>
            Codec.Encode([new EncodeFrame(rgba)], new MemoryStream(), new GifEncoderOptions(), CancellationToken.None)
        );
        Assert.Contains("Bgra8", ex.Message, StringComparison.Ordinal);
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

    private static byte[] Frame(int seed)
    {
        var bytes = new byte[W * H * 4];
        new Random(seed).NextBytes(bytes);
        for (int i = 3; i < bytes.Length; i += 4)
            bytes[i] = (byte)(i % 3 == 0 ? 0 : 255);
        return bytes;
    }
}
