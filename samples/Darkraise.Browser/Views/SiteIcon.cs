using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Browser.Views;

/// <summary>Reads the icon of a site: an image file of any size and kind that nobody vouches for.</summary>
internal static class SiteIcon
{
    private const int MaxSide = 1024;

    private static readonly DecodeLimits Limits = new()
    {
        MaxWidth = MaxSide,
        MaxHeight = MaxSide,
        MaxPixels = MaxSide * MaxSide,
        MaxFrames = 64,
        MaxDecompressedBytes = 16 << 20,
        MaxInputBytes = 1 << 20,
        MaxMetadataBytes = 1 << 20,
        MaxScans = 100,
        MaxItems = 64,
        MaxItemBytes = 1 << 20,
    };

    private static readonly Lazy<CodecRegistry> Codecs = new(CodecRegistry.CreateDefault);

    /// <summary>Decodes an icon, on a thread of the pool.</summary>
    /// <returns>What paints it; null for bytes that are no picture.</returns>
    public static CustomIconPainter? Read(ReadOnlyMemory<byte> file)
    {
        try
        {
            using PixelBuffer picture = Codecs.Value.DecodeToBuffer(
                ByteSource.FromMemory(file),
                limits: Limits,
                target: PixelFormat.Rgba8
            );
            return MenuImage.FromPixels(ToBgra(picture), picture.Width, picture.Height);
        }
        // Whatever a codec throws for a file that is made to break it: the tab then has the plain icon.
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[] ToBgra(PixelBuffer picture)
    {
        ReadOnlySpan<byte> rows = picture.GetPlane(0).Span;
        int stride = picture.GetStride(0);
        var pixels = new byte[picture.Width * picture.Height * 4];
        for (int y = 0, to = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> row = rows.Slice(y * stride, picture.Width * 4);
            for (int from = 0; from < row.Length; from += 4, to += 4)
            {
                int alpha = row[from + 3];
                pixels[to] = Multiply(row[from + 2], alpha);
                pixels[to + 1] = Multiply(row[from + 1], alpha);
                pixels[to + 2] = Multiply(row[from], alpha);
                pixels[to + 3] = (byte)alpha;
            }
        }
        return pixels;
    }

    private static byte Multiply(int value, int alpha) => (byte)((value * alpha + 127) / 255);
}
