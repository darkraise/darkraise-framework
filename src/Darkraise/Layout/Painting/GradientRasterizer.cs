namespace Darkraise.Layout.Painting;

/// <summary>Pixels of a gradient: <see cref="Width"/> by <see cref="Height"/>, rows top down, BGRA, premultiplied.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">Four bytes per pixel: blue, green, red and alpha, the colours multiplied by alpha.</param>
public sealed record GradientRaster(int Width, int Height, byte[] Pixels);

/// <summary>
/// Rasterizes gradients in core, so every host draws the same pixels: a linear gradient as a one-pixel strip along its
/// line, which the host stretches across the image; a radial or conic one, or a linear one whose image a host needs whole,
/// at the size it is drawn at, but at most <see cref="MaxPixels"/> pixels, beyond which it is rasterized smaller and the
/// host scales it up.
/// </summary>
public static class GradientRasterizer
{
    /// <summary>The most pixels one raster holds: 4 megapixels (16 MiB).</summary>
    public const int MaxPixels = 4 * 1024 * 1024;

    // The longest strip: far beyond any line a page draws, so a strip's length never needs capping in practice.
    private const int MaxStrip = 65536;

    /// <summary>
    /// Rasterizes a linear gradient as a strip of <paramref name="length"/> by one pixels from its start point to its end
    /// point; every point of the image has the colour of the strip at its projection on the line.
    /// </summary>
    /// <param name="gradient">A linear gradient.</param>
    /// <param name="length">The strip's length in pixels: the line's length at the drawn size; capped at 65,536.</param>
    /// <returns>The strip.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gradient"/> is null.</exception>
    /// <exception cref="ArgumentException">The gradient is not linear.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is not positive.</exception>
    public static GradientRaster RasterizeStrip(DisplayGradient gradient, int length)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        if (gradient.Kind != GradientKind.Linear)
            throw new ArgumentException("Only a linear gradient has a strip.", nameof(gradient));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        length = Math.Min(length, MaxStrip);
        byte[] pixels = new byte[length * 4];
        for (int i = 0; i < length; i++)
            Write(pixels, i * 4, gradient.ColorAt((i + 0.5f) / length));
        return new GradientRaster(length, 1, pixels);
    }

    /// <summary>
    /// Rasterizes a gradient's whole image at a pixel size, sampling each pixel's centre; above <see cref="MaxPixels"/>
    /// the raster keeps the aspect ratio at that many pixels or fewer.
    /// </summary>
    /// <param name="gradient">The gradient.</param>
    /// <param name="width">The drawn width in pixels.</param>
    /// <param name="height">The drawn height in pixels.</param>
    /// <returns>The pixels, at the drawn size or smaller.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gradient"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive.</exception>
    public static GradientRaster Rasterize(DisplayGradient gradient, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if ((long)width * height > MaxPixels)
        {
            double scale = Math.Sqrt((double)MaxPixels / ((long)width * height));
            width = Math.Max(1, (int)(width * scale));
            height = Math.Max(1, (int)(height * scale));
            while ((long)width * height > MaxPixels)
                if (width > height)
                    width--;
                else
                    height--;
        }
        float scaleX = gradient.Width / width;
        float scaleY = gradient.Height / height;
        byte[] pixels = new byte[width * height * 4];
        int at = 0;
        for (int y = 0; y < height; y++)
        {
            float gy = (y + 0.5f) * scaleY;
            for (int x = 0; x < width; x++)
            {
                Write(pixels, at, gradient.ColorAt(gradient.OffsetAt((x + 0.5f) * scaleX, gy)));
                at += 4;
            }
        }
        return new GradientRaster(width, height, pixels);
    }

    private static void Write(byte[] pixels, int at, DisplayColor color)
    {
        float a = color.A;
        pixels[at] = ToByte(color.B * a);
        pixels[at + 1] = ToByte(color.G * a);
        pixels[at + 2] = ToByte(color.R * a);
        pixels[at + 3] = ToByte(a);
    }

    private static byte ToByte(float value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255, MidpointRounding.AwayFromZero);
}
