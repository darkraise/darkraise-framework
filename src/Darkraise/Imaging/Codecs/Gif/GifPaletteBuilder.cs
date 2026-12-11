using System.Numerics;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>One frame region as palette indices.</summary>
/// <param name="Table">The colour table to write: red, green and blue per entry, padded with black to a power of two of
/// at least 2 entries.</param>
/// <param name="TableEntries">The entries in use, the transparent one included.</param>
/// <param name="TransparentIndex">The transparent entry, the last in use, or -1 for none.</param>
/// <param name="Indices">One index per region pixel, row by row.</param>
/// <param name="Exact">Whether every drawn pixel reads back as its own colour.</param>
internal sealed record GifIndexedFrame(byte[] Table, int TableEntries, int TransparentIndex, byte[] Indices, bool Exact)
{
    /// <summary>The LZW minimum code size: the table's bits, at least 2.</summary>
    public int MinimumCodeSize => Math.Max(2, BitOperations.Log2((uint)(Table.Length / 3)));
}

/// <summary>Builds a frame's colour table and indices (spec §5, palette per frame and dithers).</summary>
internal static class GifPaletteBuilder
{
    /// <summary>Indexes one frame region.</summary>
    /// <param name="pixels">The region's thresholded pixels: <c>0xFF_RR_GG_BB</c> when opaque, 0 when transparent.</param>
    /// <param name="width">The region width.</param>
    /// <param name="height">The region height.</param>
    /// <param name="draw">Per pixel, whether it is drawn; a pixel not drawn takes the transparent index.</param>
    /// <param name="needsTransparent">Whether the table needs a transparent entry even with no transparent or skipped
    /// pixel (a frame with disposal 2).</param>
    /// <param name="options">The quantizer, dither and colour count.</param>
    /// <param name="shared">A palette to map against instead of building one (the global table), or null.</param>
    /// <param name="originX">The region's canvas column, for the ordered dither.</param>
    /// <param name="originY">The region's canvas row, for the ordered dither.</param>
    /// <param name="cancellationToken">Checked every 256 rows of each pass over the pixels.</param>
    /// <returns>The table and indices.</returns>
    public static GifIndexedFrame Build(
        ReadOnlySpan<uint> pixels,
        int width,
        int height,
        ReadOnlySpan<bool> draw,
        bool needsTransparent,
        GifEncoderOptions options,
        GifReduction? shared,
        int originX,
        int originY,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        int pixelCount = checked(width * height);
        if (pixels.Length != pixelCount || draw.Length != pixelCount)
            throw new ArgumentException($"Expected {pixelCount} pixels and draw flags for {width} x {height}.", nameof(pixels));
        return shared is null
            ? BuildOwn(pixels, width, height, draw, needsTransparent, options, originX, originY, cancellationToken)
            : BuildShared(pixels, width, height, draw, needsTransparent, options, shared, originX, originY, cancellationToken);
    }

    private static GifIndexedFrame BuildOwn(
        ReadOnlySpan<uint> pixels,
        int width,
        int height,
        ReadOnlySpan<bool> draw,
        bool needsTransparent,
        GifEncoderOptions options,
        int originX,
        int originY,
        CancellationToken cancellationToken
    )
    {
        var slotOf = new Dictionary<uint, int>();
        var colours = new List<uint>();
        var counts = new List<long>();
        var slots = new int[pixels.Length];
        bool transparent = needsTransparent;
        for (int y = 0; y < height; y++)
        {
            if (y % 256 == 0)
                GifCheckpoints.Check(GifCheckpoint.EncodeRows, y, cancellationToken);
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (GifQuantizer.Skipped(pixels, draw, i))
                {
                    slots[i] = -1;
                    transparent = true;
                    continue;
                }
                if (!slotOf.TryGetValue(pixels[i], out int slot))
                {
                    slot = colours.Count;
                    slotOf.Add(pixels[i], slot);
                    colours.Add(pixels[i]);
                    counts.Add(0);
                }
                counts[slot]++;
                slots[i] = slot;
            }
        }

        int reserved = transparent ? 1 : 0;
        var indices = new byte[pixels.Length];
        if (colours.Count + reserved <= options.MaxColors)
        {
            var exact = new byte[colours.Count * 3];
            for (int c = 0; c < colours.Count; c++)
                WriteRgb(exact, c, colours[c]);
            byte exactTransparent = (byte)colours.Count;
            for (int i = 0; i < slots.Length; i++)
                indices[i] = slots[i] < 0 ? exactTransparent : (byte)slots[i];
            return Frame(exact, colours.Count, transparent, indices, exact: true);
        }

        var histogram = new GifColorCount[colours.Count];
        for (int c = 0; c < colours.Count; c++)
            histogram[c] = new GifColorCount(colours[c], counts[c]);
        int entries = options.MaxColors - reserved;
        GifReduction reduction =
            options.Quantizer == PaletteQuantizer.Wu
                ? GifWuQuantizer.Reduce(histogram, entries, cancellationToken)
                : GifQuantizer.Reduce(histogram, entries, cancellationToken);
        byte transparentIndex = (byte)reduction.Count;
        switch (options.Dither)
        {
            case PaletteDither.FloydSteinberg:
                GifQuantizer.Diffuse(
                    pixels,
                    width,
                    height,
                    draw,
                    reduction.Palette,
                    reduction.Count,
                    transparentIndex,
                    indices,
                    cancellationToken
                );
                break;
            case PaletteDither.Ordered:
                GifOrderedDither.Map(
                    pixels,
                    width,
                    height,
                    draw,
                    reduction.Palette,
                    reduction.Count,
                    transparentIndex,
                    originX,
                    originY,
                    indices,
                    cancellationToken
                );
                break;
            default:
                var entryOfSlot = new byte[colours.Count];
                for (int c = 0; c < colours.Count; c++)
                    entryOfSlot[c] = reduction.Assignment[colours[c]];
                for (int i = 0; i < slots.Length; i++)
                    indices[i] = slots[i] < 0 ? transparentIndex : entryOfSlot[slots[i]];
                break;
        }
        return Frame(reduction.Palette, reduction.Count, transparent, indices, exact: false);
    }

    private static GifIndexedFrame BuildShared(
        ReadOnlySpan<uint> pixels,
        int width,
        int height,
        ReadOnlySpan<bool> draw,
        bool needsTransparent,
        GifEncoderOptions options,
        GifReduction shared,
        int originX,
        int originY,
        CancellationToken cancellationToken
    )
    {
        var entryOf = new Dictionary<uint, byte>(shared.Count);
        for (int e = shared.Count - 1; e >= 0; e--)
        {
            uint rgb =
                0xFF00_0000u
                | ((uint)shared.Palette[e * 3] << 16)
                | ((uint)shared.Palette[(e * 3) + 1] << 8)
                | shared.Palette[(e * 3) + 2];
            entryOf[rgb] = (byte)e;
        }

        bool transparent = needsTransparent;
        bool exact = true;
        for (int y = 0; y < height; y++)
        {
            if (y % 256 == 0)
                GifCheckpoints.Check(GifCheckpoint.EncodeRows, y, cancellationToken);
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (GifQuantizer.Skipped(pixels, draw, i))
                    transparent = true;
                else if (!entryOf.ContainsKey(pixels[i]))
                    exact = false;
            }
        }

        if (shared.Count + (transparent ? 1 : 0) > 256)
            throw new ArgumentException("A shared palette with a transparent entry holds at most 255 colours.", nameof(shared));
        byte transparentIndex = (byte)shared.Count;
        var indices = new byte[pixels.Length];
        if (exact)
        {
            for (int i = 0; i < pixels.Length; i++)
                indices[i] = GifQuantizer.Skipped(pixels, draw, i) ? transparentIndex : entryOf[pixels[i]];
        }
        else if (options.Dither == PaletteDither.FloydSteinberg)
        {
            GifQuantizer.Diffuse(
                pixels,
                width,
                height,
                draw,
                shared.Palette,
                shared.Count,
                transparentIndex,
                indices,
                cancellationToken
            );
        }
        else if (options.Dither == PaletteDither.Ordered)
        {
            GifOrderedDither.Map(
                pixels,
                width,
                height,
                draw,
                shared.Palette,
                shared.Count,
                transparentIndex,
                originX,
                originY,
                indices,
                cancellationToken
            );
        }
        else
        {
            var nearest = new Dictionary<uint, byte>();
            for (int i = 0; i < pixels.Length; i++)
            {
                uint pixel = pixels[i];
                if (GifQuantizer.Skipped(pixels, draw, i))
                {
                    indices[i] = transparentIndex;
                }
                else if (shared.Assignment.TryGetValue(pixel, out byte entry) || nearest.TryGetValue(pixel, out entry))
                {
                    indices[i] = entry;
                }
                else
                {
                    entry = (byte)GifQuantizer.Nearest(shared.Palette, shared.Count, (int)(pixel & 0xFF_FF_FF));
                    nearest.Add(pixel, entry);
                    indices[i] = entry;
                }
            }
        }
        return Frame(shared.Palette, shared.Count, transparent, indices, exact);
    }

    private static void WriteRgb(byte[] palette, int entry, uint rgb)
    {
        palette[entry * 3] = (byte)(rgb >> 16);
        palette[(entry * 3) + 1] = (byte)(rgb >> 8);
        palette[(entry * 3) + 2] = (byte)rgb;
    }

    private static GifIndexedFrame Frame(byte[] palette, int count, bool transparent, byte[] indices, bool exact)
    {
        int entries = count + (transparent ? 1 : 0);
        int bits = 1;
        while ((1 << bits) < entries)
            bits++;
        var table = new byte[(1 << bits) * 3];
        palette.AsSpan(0, count * 3).CopyTo(table);
        return new GifIndexedFrame(table, entries, transparent ? count : -1, indices, exact);
    }
}
