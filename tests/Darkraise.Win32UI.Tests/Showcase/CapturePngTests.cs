namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Testing;
using Darkraise.Samples;

/// <summary>
/// The capture harnesses' PNG writer (samples/Shared/CapturePng.cs, linked into the demo and the showcase). A capture
/// written as stored blocks is about 7 MB, and an image viewer that reduces a file that size to a palette shows a smooth
/// gradient as blocky cells; deflated, it is a fraction of that and decodes to the same pixels.
/// </summary>
public sealed class CapturePngTests
{
    private static byte[] Bgra(int width, int height, Func<int, int, (byte B, byte G, byte R)> pixel)
    {
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var (b, g, r) = pixel(x, y);
            int i = ((y * width) + x) * 4;
            bgra[i] = b;
            bgra[i + 1] = g;
            bgra[i + 2] = r;
            bgra[i + 3] = 255;
        }
        return bgra;
    }

    private static byte[] Decode(byte[] png, int width, int height)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(png, sink, TestContext.Current.CancellationToken);
        Assert.Equal((width, height), (sink.Size.Width, sink.Size.Height));
        return sink.Pixels;
    }

    [Fact]
    public void TheWrittenPng_DecodesToTheCapturedPixels()
    {
        var random = new Random(36);
        var bgra = Bgra(37, 23, (_, _) => ((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));

        var png = CapturePng.Encode(bgra, 37, 23);

        Assert.Equal(bgra, Decode(png, 37, 23));
    }

    [Fact]
    public void ACaptureSizedPicture_IsDeflated_AndDecodesUnchanged()
    {
        const int Width = 1800;
        const int Height = 1300;
        // Flat surfaces with one horizontal gradient band, as a page capture has.
        var bgra = Bgra(
            Width,
            Height,
            (x, y) =>
                y is >= 400 and < 600
                    ? ((byte)(x * 255 / Width), (byte)(x * 255 / Width), (byte)40)
                    : ((byte)24, (byte)26, (byte)30)
        );
        int scanlineBytes = Height * ((Width * 3) + 1);

        var png = CapturePng.Encode(bgra, Width, Height);

        Assert.True(png.Length < scanlineBytes / 10, $"{png.Length} bytes for {scanlineBytes} bytes of scanlines");
        Assert.True(bgra.AsSpan().SequenceEqual(Decode(png, Width, Height)));
    }
}
