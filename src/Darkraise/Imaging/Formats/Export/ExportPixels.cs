using Darkraise.Imaging.Pixels;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Formats.Export;

// The composite as an encoder takes it. The composite is Bgra8 or Bgra16; not every encoder takes that order, and one
// that takes a format without alpha writes a file without it.
internal static class ExportPixels
{
    public static bool IsOpaque(ReadOnlySpan<byte> bgra, bool wide)
    {
        int step = wide ? 8 : 4;
        for (int alpha = step - 1; alpha < bgra.Length; alpha += step)
        {
            if (bgra[alpha] != 0xFF || (wide && bgra[alpha - 1] != 0xFF))
                return false;
        }
        return true;
    }

    /// <summary>The first of the formats an export can produce that the encoder takes; Bgra when it takes none of them, so
    /// that its own refusal names what it wants.</summary>
    public static PixelFormat Choose(IReadOnlyList<PixelFormat> taken, bool wide, bool alpha)
    {
        PixelFormat bgra = wide ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        PixelFormat rgba = wide ? PixelFormat.Rgba16 : PixelFormat.Rgba8;
        PixelFormat rgb = wide ? PixelFormat.Rgb16 : PixelFormat.Rgb8;
        PixelFormat[] wanted = alpha ? [bgra, rgba] : [rgb, bgra, rgba];
        foreach (PixelFormat format in wanted)
        {
            if (taken.Contains(format))
                return format;
        }
        return bgra;
    }

    /// <summary>The pixels in <paramref name="format"/>, one of those <see cref="Choose"/> returns: the same array for Bgra.</summary>
    public static byte[] Convert(byte[] bgra, bool wide, PixelFormat format)
    {
        if (format == PixelFormat.Bgra8 || format == PixelFormat.Bgra16)
            return bgra;
        int from = wide ? 8 : 4;
        int to = format.BytesPerPixel(0);
        int pixels = bgra.Length / from;
        var converted = new byte[pixels * to];
        for (int i = 0; i < pixels; i++)
        {
            ReadOnlySpan<byte> source = bgra.AsSpan(i * from, from);
            Span<byte> target = converted.AsSpan(i * to, to);
            if (wide)
            {
                source.Slice(4, 2).CopyTo(target);
                source.Slice(2, 2).CopyTo(target[2..]);
                source[..2].CopyTo(target[4..]);
                if (to == 8)
                    source.Slice(6, 2).CopyTo(target[6..]);
            }
            else
            {
                target[2] = source[0];
                target[1] = source[1];
                target[0] = source[2];
                if (to == 4)
                    target[3] = source[3];
            }
        }
        return converted;
    }

    /// <summary>A Bgra8 picture in the middle of a transparent square of its longer side: an icon's images are square.</summary>
    public static byte[] Square(byte[] bgra, int width, int height)
    {
        if (width == height)
            return bgra;
        int side = Math.Max(width, height);
        var square = new byte[side * side * 4];
        int left = (side - width) / 2;
        int top = (side - height) / 2;
        for (int y = 0; y < height; y++)
            bgra.AsSpan(y * width * 4, width * 4).CopyTo(square.AsSpan((((top + y) * side) + left) * 4));
        return square;
    }
}
