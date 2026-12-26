using System.Text;
using Darkraise.Graphics.Svg;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;

namespace Darkraise.Tests.Graphics.Svg;

/// <summary>Draws documents and compares the pictures.</summary>
internal static class SvgPictures
{
    /// <summary>A pixel may differ by this much before it counts as another one.</summary>
    internal const int Threshold = 24;

    internal static readonly PixelFormat Straight = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb);

    internal static PixelBuffer Draw(string document, int width = 20, int height = 20, SvgRasterizer? rasterizer = null) =>
        Draw(Encoding.UTF8.GetBytes(document), width, height, rasterizer ?? new SvgRasterizer());

    internal static PixelBuffer Draw(
        ReadOnlyMemory<byte> document,
        int width,
        int height,
        SvgRasterizer rasterizer,
        CancellationToken cancellationToken = default
    )
    {
        SvgDocumentInfo info = SvgDocument.Read(document, cancellationToken);
        var whole = new RectD(0, 0, info.Width, info.Height);
        return rasterizer.Rasterize(document, info, new SvgRasterRequest(whole, width, height), cancellationToken);
    }

    /// <summary>A pixel as RRGGBBAA, premultiplied.</summary>
    internal static string At(this PixelBuffer drawn, int x, int y)
    {
        ReadOnlySpan<byte> pixel = drawn.GetRow(0, y).Slice(x * 4, 4);
        return $"{pixel[2]:x2}{pixel[1]:x2}{pixel[0]:x2}{pixel[3]:x2}";
    }

    /// <summary>The share of pixels, in percent, that differ by more than <see cref="Threshold"/> from a straight picture.</summary>
    internal static double Compare(PixelBuffer drawn, PixelBuffer picture)
    {
        long count = 0;
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> want = picture.GetRow(0, y),
                got = drawn.GetRow(0, y);
            for (int x = 0; x < picture.Width * 4; x += 4)
            {
                int alpha = want[x + 3],
                    difference = Math.Abs(alpha - got[x + 3]);
                for (int c = 0; c < 3; c++)
                    difference = Math.Max(difference, Math.Abs((((want[x + c] * alpha) + 127) / 255) - got[x + 2 - c]));
                if (difference > Threshold)
                    count++;
            }
        }

        return 100.0 * count / ((long)picture.Width * picture.Height);
    }

    internal static void Save(PixelBuffer drawn, string path)
    {
        byte[] pixels = new byte[drawn.Width * drawn.Height * 4];
        for (int y = 0; y < drawn.Height; y++)
        {
            ReadOnlySpan<byte> row = drawn.GetRow(0, y)[..(drawn.Width * 4)];
            Span<byte> straight = pixels.AsSpan(y * drawn.Width * 4);
            for (int x = 0; x < row.Length; x += 4)
            {
                int alpha = straight[x + 3] = row[x + 3];
                for (int c = 0; c < 3 && alpha > 0; c++)
                    straight[x + c] = (byte)Math.Min(255, ((row[x + 2 - c] * 255) + (alpha / 2)) / alpha);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using FileStream file = File.Create(path);
        using PixelBuffer picture = PixelBuffer.Wrap(pixels, drawn.Width, drawn.Height, Straight, drawn.Width * 4);
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], file, new PngEncoderOptions());
    }
}
