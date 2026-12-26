using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Windows;

[Trait("Category", "Windows")]
public sealed class GifWicParityTests
{
    private static (byte B, byte G, byte R, byte A) Pixel(int x, int y, int seed)
    {
        int k = ((x * 3) + (y * 5) + (seed * 11)) % 200;
        byte alpha =
            (x + y + seed) % 7 == 0 ? (byte)0
            : (x * y) % 11 == 0 ? (byte)127
            : (byte)255;
        return ((byte)k, (byte)(255 - k), (byte)(k * 7), alpha);
    }

    private static byte[] Frame(SizeI size, int seed)
    {
        var bytes = new byte[size.Width * size.Height * 4];
        for (int y = 0; y < size.Height; y++)
        {
            for (int x = 0; x < size.Width; x++)
            {
                var (b, g, r, a) = Pixel(x, y, seed);
                int o = ((y * size.Width) + x) * 4;
                bytes[o] = b;
                bytes[o + 1] = g;
                bytes[o + 2] = r;
                bytes[o + 3] = a;
            }
        }
        return bytes;
    }

    [Fact]
    public void WicDecodes_TheCodecsGif_ToTheSameFrameCount_Size_AndFirstFramePixels()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "WIC exists only on Windows");
        var size = new SizeI(37, 23);
        byte[][] frames = [Frame(size, 0), Frame(size, 1), Frame(size, 2)];
        using var ms = new MemoryStream();
        new GifCodec().Encode(
            frames.Select(f => new EncodeFrame(
                Pixels.PixelBuffer.Wrap(f, size.Width, size.Height, PixelFormat.Bgra8, size.Width * 4),
                TimeSpan.FromMilliseconds(40)
            )),
            ms,
            new GifEncoderOptions { LoopCount = 0 },
            CancellationToken.None
        );

        using var factory = new WicFactory();
        var sink = new MemoryPixelSink();
        int frameCount = new WicDecoder(factory).DecodeToSink(ms.ToArray(), sink, CancellationToken.None, out _);

        Assert.Equal(3, frameCount);
        Assert.Equal(size, sink.Size);

        // The portable decoder's frame 0 equals WIC's: the same colour where WIC is opaque, transparent where WIC is.
        // WIC does not define the colour under a transparent pixel, so there only alpha is compared.
        using IByteSource source = ByteSource.FromMemory(ms.ToArray());
        using Pixels.PixelBuffer portable = CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(source, target: PixelFormat.Bgra8, cancellationToken: CancellationToken.None);
        Assert.Equal(size, new SizeI(portable.Width, portable.Height));
        for (int y = 0; y < size.Height; y++)
        {
            for (int x = 0; x < size.Width; x++)
            {
                byte[] wic = sink.Pixel8At(x, y);
                byte[] ours = portable.GetRow(0, y).Slice(x * 4, 4).ToArray();
                if (wic[3] == 0)
                    Assert.Equal(0, ours[3]);
                else
                    Assert.Equal(wic, ours);
            }
        }
        for (int y = 0; y < size.Height; y++)
        {
            for (int x = 0; x < size.Width; x++)
            {
                var (b, g, r, a) = Pixel(x, y, 0);
                byte[] decoded = sink.Pixel8At(x, y);
                if (a >= 128)
                    Assert.Equal(new byte[] { b, g, r, 255 }, decoded);
                else
                    Assert.Equal(0, decoded[3]);
            }
        }
    }
}
