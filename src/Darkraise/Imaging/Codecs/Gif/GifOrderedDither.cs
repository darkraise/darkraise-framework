namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// Ordered dithering over the standard 8x8 Bayer matrix at canvas coordinates, with an amplitude that scales with the
/// palette: <c>L = max(2, floor(cbrt(n)))</c> levels spaced <c>s = 255 / (L - 1)</c>, each channel offset by
/// <c>((2 B(x mod 8, y mod 8) - 63) s) / 128</c>, clamped, then the nearest entry.
/// </summary>
internal static class GifOrderedDither
{
    // B(x, y) is Bayer[(y * 8) + x].
    // csharpier-ignore
    private static ReadOnlySpan<byte> Bayer =>
    [
        0, 32, 8, 40, 2, 34, 10, 42,
        48, 16, 56, 24, 50, 18, 58, 26,
        12, 44, 4, 36, 14, 46, 6, 38,
        60, 28, 52, 20, 62, 30, 54, 22,
        3, 35, 11, 43, 1, 33, 9, 41,
        51, 19, 59, 27, 49, 17, 57, 25,
        15, 47, 7, 39, 13, 45, 5, 37,
        63, 31, 55, 23, 61, 29, 53, 21,
    ];

    internal static int Spacing(int count)
    {
        int levels = 1;
        while ((levels + 1) * (levels + 1) * (levels + 1) <= count)
            levels++;
        return 255 / (Math.Max(2, levels) - 1);
    }

    internal static int Offset(int canvasX, int canvasY, int spacing) =>
        ((2 * Bayer[((canvasY & 7) * 8) + (canvasX & 7)]) - 63) * spacing / 128;

    // Maps every drawn opaque pixel to the palette entry nearest its dithered colour; transparent and skipped pixels
    // take the transparent index.
    internal static void Map(
        ReadOnlySpan<uint> pixels,
        int width,
        int height,
        ReadOnlySpan<bool> draw,
        byte[] palette,
        int count,
        byte transparentIndex,
        int originX,
        int originY,
        Span<byte> indices,
        CancellationToken cancellationToken
    )
    {
        int spacing = Spacing(count);
        var nearest = new Dictionary<int, int>();
        for (int y = 0; y < height; y++)
        {
            if (y % 256 == 0)
                GifCheckpoints.Check(GifCheckpoint.EncodeRows, y, cancellationToken);
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (GifQuantizer.Skipped(pixels, draw, i))
                {
                    indices[i] = transparentIndex;
                    continue;
                }
                uint pixel = pixels[i];
                int offset = Offset(originX + x, originY + y, spacing);
                int r = Math.Clamp((int)((pixel >> 16) & 0xFF) + offset, 0, 255),
                    g = Math.Clamp((int)((pixel >> 8) & 0xFF) + offset, 0, 255),
                    b = Math.Clamp((int)(pixel & 0xFF) + offset, 0, 255);
                int key = (r << 16) | (g << 8) | b;
                if (!nearest.TryGetValue(key, out int entry))
                {
                    entry = GifQuantizer.Nearest(palette, count, key);
                    nearest.Add(key, entry);
                }
                indices[i] = (byte)entry;
            }
        }
    }
}
