using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// One image as palette indices. <see cref="PaletteRgb"/> holds red, green and blue per entry;
/// <see cref="TransparentIndex"/> is -1 when no pixel is transparent.
/// </summary>
/// <param name="Indices">One palette index per pixel, row by row.</param>
/// <param name="PaletteRgb">The palette, three bytes per entry.</param>
/// <param name="TransparentIndex">The transparent entry, or -1 for none.</param>
internal sealed record GifIndexed(byte[] Indices, byte[] PaletteRgb, int TransparentIndex);

/// <summary>
/// Reduces straight BGRA8 to a GIF palette of at most 255 opaque colours plus one transparent entry. Alpha 128 or
/// more is opaque; anything below is transparent and its colour is dropped.
/// </summary>
internal static class GifQuantizer
{
    private const int MaxOpaqueColours = 255;

    /// <summary>Quantises one image to palette indices.</summary>
    /// <param name="bgraStraight">The pixels, straight BGRA8, row by row with no padding.</param>
    /// <param name="size">The image size.</param>
    /// <param name="dither">Whether to diffuse the quantisation error.</param>
    /// <returns>The indices, the palette and its transparent entry.</returns>
    public static GifIndexed Quantize(ReadOnlySpan<byte> bgraStraight, SizeI size, bool dither)
    {
        int pixels = size.Width * size.Height;
        if (bgraStraight.Length != pixels * 4)
            throw new ArgumentException(
                $"Expected {pixels * 4} bytes for {size.Width} x {size.Height} BGRA.",
                nameof(bgraStraight)
            );

        var slotOf = new Dictionary<int, int>();
        var colours = new List<int>();
        var counts = new List<int>();
        var pixelSlot = new int[pixels];
        bool anyTransparent = false;
        for (int i = 0; i < pixels; i++)
        {
            int o = i * 4;
            if (bgraStraight[o + 3] < 128)
            {
                pixelSlot[i] = -1;
                anyTransparent = true;
                continue;
            }
            int key = (bgraStraight[o + 2] << 16) | (bgraStraight[o + 1] << 8) | bgraStraight[o];
            if (!slotOf.TryGetValue(key, out int slot))
            {
                slot = colours.Count;
                slotOf.Add(key, slot);
                colours.Add(key);
                counts.Add(0);
            }
            counts[slot]++;
            pixelSlot[i] = slot;
        }

        bool reduced = colours.Count > MaxOpaqueColours;
        int[] entryOfSlot;
        int[] palette;
        if (reduced)
        {
            (palette, entryOfSlot) = MedianCut(colours, counts);
        }
        else
        {
            palette = [.. colours];
            entryOfSlot = Enumerable.Range(0, colours.Count).ToArray();
        }

        int transparentIndex = anyTransparent ? palette.Length : -1;
        byte[] paletteRgb = new byte[(palette.Length + (anyTransparent ? 1 : 0)) * 3];
        for (int e = 0; e < palette.Length; e++)
        {
            paletteRgb[e * 3] = (byte)(palette[e] >> 16);
            paletteRgb[(e * 3) + 1] = (byte)(palette[e] >> 8);
            paletteRgb[(e * 3) + 2] = (byte)palette[e];
        }

        byte[] indices =
            reduced && dither
                ? Diffuse(bgraStraight, size, pixelSlot, palette, transparentIndex)
                : Map(pixelSlot, entryOfSlot, transparentIndex);
        return new GifIndexed(indices, paletteRgb, transparentIndex);
    }

    private static byte[] Map(int[] pixelSlot, int[] entryOfSlot, int transparentIndex)
    {
        var indices = new byte[pixelSlot.Length];
        for (int i = 0; i < pixelSlot.Length; i++)
            indices[i] = (byte)(pixelSlot[i] < 0 ? transparentIndex : entryOfSlot[pixelSlot[i]]);
        return indices;
    }

    private static int Channel(int rgb, int channel) => (rgb >> (16 - (8 * channel))) & 0xFF;

    private static (int[] Palette, int[] EntryOfSlot) MedianCut(List<int> colours, List<int> counts)
    {
        int[] order = Enumerable.Range(0, colours.Count).ToArray();
        var boxes = new List<Box> { MakeBox(colours, order, 0, order.Length) };
        while (boxes.Count < MaxOpaqueColours)
        {
            int widest = -1,
                widestRange = -1;
            for (int b = 0; b < boxes.Count; b++)
            {
                if (boxes[b].Length >= 2 && boxes[b].Range > widestRange)
                {
                    widest = b;
                    widestRange = boxes[b].Range;
                }
            }
            if (widest < 0)
                break;

            var (start, length, _, widestChannel) = boxes[widest];
            // The full colour breaks ties so the order, and with it the cut, does not depend on the sort's stability.
            Array.Sort(
                order,
                start,
                length,
                Comparer<int>.Create(
                    (a, b) =>
                    {
                        int byChannel = Channel(colours[a], widestChannel).CompareTo(Channel(colours[b], widestChannel));
                        return byChannel != 0 ? byChannel : colours[a].CompareTo(colours[b]);
                    }
                )
            );
            long total = 0;
            for (int j = start; j < start + length; j++)
                total += counts[order[j]];
            long running = 0;
            int cut = length - 1;
            for (int j = 0; j < length; j++)
            {
                running += counts[order[start + j]];
                if (running * 2 >= total)
                {
                    cut = j + 1;
                    break;
                }
            }
            cut = Math.Clamp(cut, 1, length - 1);
            boxes[widest] = MakeBox(colours, order, start, cut);
            boxes.Add(MakeBox(colours, order, start + cut, length - cut));
        }

        var palette = new int[boxes.Count];
        var entryOfSlot = new int[colours.Count];
        for (int b = 0; b < boxes.Count; b++)
        {
            long r = 0,
                g = 0,
                bl = 0,
                n = 0;
            foreach (int slot in order.AsSpan(boxes[b].Start, boxes[b].Length))
            {
                int c = colours[slot],
                    k = counts[slot];
                r += (long)Channel(c, 0) * k;
                g += (long)Channel(c, 1) * k;
                bl += (long)Channel(c, 2) * k;
                n += k;
                entryOfSlot[slot] = b;
            }
            palette[b] = (Mean(r, n) << 16) | (Mean(g, n) << 8) | Mean(bl, n);
        }
        return (palette, entryOfSlot);
    }

    private static int Mean(long sum, long n) => (int)(((2 * sum) + n) / (2 * n));

    // A run of order[] whose colours share one palette entry; Range is its widest channel's spread.
    private readonly record struct Box(int Start, int Length, int Range, int Channel);

    private static Box MakeBox(List<int> colours, int[] order, int start, int length)
    {
        int best = -1,
            bestChannel = 0;
        for (int channel = 0; channel < 3; channel++)
        {
            int min = 255,
                max = 0;
            foreach (int slot in order.AsSpan(start, length))
            {
                int v = Channel(colours[slot], channel);
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
            if (max - min > best)
            {
                best = max - min;
                bestChannel = channel;
            }
        }
        return new Box(start, length, best, bestChannel);
    }

    // Floyd-Steinberg in raster order. Errors never flow into transparent pixels, which keep the transparent index.
    private static byte[] Diffuse(ReadOnlySpan<byte> bgra, SizeI size, int[] pixelSlot, int[] palette, int transparentIndex)
    {
        int width = size.Width,
            height = size.Height;
        var indices = new byte[pixelSlot.Length];
        // One row of carried error per channel, padded by one pixel on each side.
        var thisRow = new float[(width + 2) * 3];
        var nextRow = new float[(width + 2) * 3];
        var nearest = new Dictionary<int, int>();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (pixelSlot[i] < 0)
                {
                    indices[i] = (byte)transparentIndex;
                    continue;
                }
                int o = i * 4;
                int e = (x + 1) * 3;
                float r = Math.Clamp(bgra[o + 2] + thisRow[e], 0f, 255f),
                    g = Math.Clamp(bgra[o + 1] + thisRow[e + 1], 0f, 255f),
                    b = Math.Clamp(bgra[o] + thisRow[e + 2], 0f, 255f);
                int key = ((int)MathF.Round(r) << 16) | ((int)MathF.Round(g) << 8) | (int)MathF.Round(b);
                if (!nearest.TryGetValue(key, out int entry))
                {
                    entry = Nearest(palette, key);
                    nearest.Add(key, entry);
                }
                indices[i] = (byte)entry;

                float er = r - Channel(palette[entry], 0),
                    eg = g - Channel(palette[entry], 1),
                    eb = b - Channel(palette[entry], 2);
                bool right = x + 1 < width && pixelSlot[i + 1] >= 0;
                bool below = y + 1 < height;
                if (right)
                    Spread(thisRow, x + 2, er, eg, eb, 7f / 16);
                if (below && x > 0 && pixelSlot[i + width - 1] >= 0)
                    Spread(nextRow, x, er, eg, eb, 3f / 16);
                if (below && pixelSlot[i + width] >= 0)
                    Spread(nextRow, x + 1, er, eg, eb, 5f / 16);
                if (below && x + 1 < width && pixelSlot[i + width + 1] >= 0)
                    Spread(nextRow, x + 2, er, eg, eb, 1f / 16);
            }
            (thisRow, nextRow) = (nextRow, thisRow);
            Array.Clear(nextRow);
        }
        return indices;
    }

    private static void Spread(float[] row, int paddedX, float er, float eg, float eb, float weight)
    {
        int e = paddedX * 3;
        row[e] += er * weight;
        row[e + 1] += eg * weight;
        row[e + 2] += eb * weight;
    }

    private static int Nearest(int[] palette, int rgb)
    {
        int r = Channel(rgb, 0),
            g = Channel(rgb, 1),
            b = Channel(rgb, 2);
        int best = 0,
            bestDistance = int.MaxValue;
        for (int e = 0; e < palette.Length; e++)
        {
            int dr = r - Channel(palette[e], 0),
                dg = g - Channel(palette[e], 1),
                db = b - Channel(palette[e], 2);
            int distance = (dr * dr) + (dg * dg) + (db * db);
            if (distance < bestDistance)
            {
                best = e;
                bestDistance = distance;
            }
        }
        return best;
    }
}
