using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>One opaque colour of a histogram and the number of pixels holding it.</summary>
/// <param name="Rgb">The colour, <c>0xFF_RR_GG_BB</c>; the top byte is ignored.</param>
/// <param name="Count">The number of pixels.</param>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct GifColorCount(uint Rgb, long Count);

/// <summary>A histogram reduced to a palette.</summary>
/// <param name="Palette">Red, green and blue per entry, in the quantizer's box order.</param>
/// <param name="Count">The number of entries.</param>
/// <param name="Entries">The entry each input colour maps to, in the order of the input.</param>
internal sealed record GifReduction(byte[] Palette, int Count, byte[] Entries);

/// <summary>One palette for every frame, with the colours it was made from.</summary>
/// <param name="Reduction">The palette, and the entry of each of <paramref name="Colours"/>.</param>
/// <param name="Colours">The colours of every frame.</param>
internal sealed record GifSharedTable(GifReduction Reduction, GifColourTable Colours)
{
    public byte[] Palette => Reduction.Palette;

    public int Count => Reduction.Count;

    public byte[] Entries => Reduction.Entries;

    /// <summary>Every colour its own entry, in order of first appearance.</summary>
    public static GifSharedTable Exact(GifColourTable colours) => new(GifQuantizer.Keep(colours.Colours), colours);
}

/// <summary>Median cut over a colour histogram, and Floyd-Steinberg diffusion against any palette.</summary>
internal static class GifQuantizer
{
    /// <summary>Reduces a histogram of distinct colours to at most <paramref name="entries"/> by median cut.</summary>
    /// <param name="colours">The distinct colours and their pixel counts.</param>
    /// <param name="entries">The most palette entries, 1 to 256.</param>
    /// <param name="cancellationToken">Checked before each split.</param>
    /// <returns>The palette and each colour's entry; the colours themselves, in input order, when they fit.</returns>
    public static GifReduction Reduce(
        ReadOnlySpan<GifColorCount> colours,
        int entries,
        CancellationToken cancellationToken = default
    )
    {
        CheckEntries(entries);
        if (colours.Length <= entries)
            return Keep(colours);

        var rgb = new int[colours.Length];
        for (int i = 0; i < colours.Length; i++)
            rgb[i] = (int)(colours[i].Rgb & 0xFF_FF_FF);

        var (palette, entryOfSlot) = MedianCut(rgb, colours, entries, cancellationToken);
        var bytes = new byte[palette.Length * 3];
        for (int e = 0; e < palette.Length; e++)
        {
            bytes[e * 3] = (byte)(palette[e] >> 16);
            bytes[(e * 3) + 1] = (byte)(palette[e] >> 8);
            bytes[(e * 3) + 2] = (byte)palette[e];
        }

        return new GifReduction(bytes, palette.Length, entryOfSlot);
    }

    internal static void CheckEntries(int entries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(entries, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(entries, 256);
    }

    internal static GifReduction Keep(ReadOnlySpan<GifColorCount> colours)
    {
        var bytes = new byte[colours.Length * 3];
        var entries = new byte[colours.Length];
        for (int i = 0; i < colours.Length; i++)
        {
            uint rgb = colours[i].Rgb;
            bytes[i * 3] = (byte)(rgb >> 16);
            bytes[(i * 3) + 1] = (byte)(rgb >> 8);
            bytes[(i * 3) + 2] = (byte)rgb;
            entries[i] = (byte)i;
        }
        return new GifReduction(bytes, colours.Length, entries);
    }

    private static int Channel(int rgb, int channel) => (rgb >> (16 - (8 * channel))) & 0xFF;

    private static (int[] Palette, byte[] EntryOfSlot) MedianCut(
        int[] colours,
        ReadOnlySpan<GifColorCount> counts,
        int entries,
        CancellationToken cancellationToken
    )
    {
        int[] order = Enumerable.Range(0, colours.Length).ToArray();
        var boxes = new List<Box> { MakeBox(colours, order, 0, order.Length) };
        while (boxes.Count < entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
                total += counts[order[j]].Count;
            long running = 0;
            int cut = length - 1;
            for (int j = 0; j < length; j++)
            {
                running += counts[order[start + j]].Count;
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
        var entryOfSlot = new byte[colours.Length];
        for (int b = 0; b < boxes.Count; b++)
        {
            long r = 0,
                g = 0,
                bl = 0,
                n = 0;
            foreach (int slot in order.AsSpan(boxes[b].Start, boxes[b].Length))
            {
                int c = colours[slot];
                long k = counts[slot].Count;
                r += (long)Channel(c, 0) * k;
                g += (long)Channel(c, 1) * k;
                bl += (long)Channel(c, 2) * k;
                n += k;
                entryOfSlot[slot] = (byte)b;
            }
            palette[b] = (Mean(r, n) << 16) | (Mean(g, n) << 8) | Mean(bl, n);
        }
        return (palette, entryOfSlot);
    }

    private static int Mean(long sum, long n) => (int)(((2 * sum) + n) / (2 * n));

    // A run of order[] whose colours share one palette entry; Range is its widest channel's spread.
    private readonly record struct Box(int Start, int Length, int Range, int Channel);

    private static Box MakeBox(int[] colours, int[] order, int start, int length)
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

    // Floyd-Steinberg in raster order. Error never flows into a transparent or skipped pixel, which keeps the
    // transparent index.
    internal static void Diffuse(
        ReadOnlySpan<uint> pixels,
        int width,
        int height,
        ReadOnlySpan<bool> draw,
        byte[] palette,
        int count,
        byte transparentIndex,
        Span<byte> indices,
        CancellationToken cancellationToken
    )
    {
        // One row of carried error per channel, padded by one pixel on each side.
        var thisRow = new float[(width + 2) * 3];
        var nextRow = new float[(width + 2) * 3];
        var nearest = new GifNearestCache(palette, count, pixels.Length);
        for (int y = 0; y < height; y++)
        {
            if (y % 256 == 0)
                GifCheckpoints.Check(GifCheckpoint.EncodeRows, y, cancellationToken);
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (Skipped(pixels, draw, i))
                {
                    indices[i] = transparentIndex;
                    continue;
                }
                uint pixel = pixels[i];
                int e = (x + 1) * 3;
                float r = Math.Clamp(((pixel >> 16) & 0xFF) + thisRow[e], 0f, 255f),
                    g = Math.Clamp(((pixel >> 8) & 0xFF) + thisRow[e + 1], 0f, 255f),
                    b = Math.Clamp((pixel & 0xFF) + thisRow[e + 2], 0f, 255f);
                int key = ((int)MathF.Round(r) << 16) | ((int)MathF.Round(g) << 8) | (int)MathF.Round(b);
                byte entry = nearest.Of(key);
                indices[i] = entry;

                float er = r - palette[entry * 3],
                    eg = g - palette[(entry * 3) + 1],
                    eb = b - palette[(entry * 3) + 2];
                bool right = x + 1 < width && !Skipped(pixels, draw, i + 1);
                bool below = y + 1 < height;
                if (right)
                    Spread(thisRow, x + 2, er, eg, eb, 7f / 16);
                if (below && x > 0 && !Skipped(pixels, draw, i + width - 1))
                    Spread(nextRow, x, er, eg, eb, 3f / 16);
                if (below && !Skipped(pixels, draw, i + width))
                    Spread(nextRow, x + 1, er, eg, eb, 5f / 16);
                if (below && x + 1 < width && !Skipped(pixels, draw, i + width + 1))
                    Spread(nextRow, x + 2, er, eg, eb, 1f / 16);
            }
            (thisRow, nextRow) = (nextRow, thisRow);
            Array.Clear(nextRow);
        }
    }

    internal static bool Skipped(ReadOnlySpan<uint> pixels, ReadOnlySpan<bool> draw, int i) => !draw[i] || pixels[i] == 0;

    private static void Spread(float[] row, int paddedX, float er, float eg, float eb, float weight)
    {
        int e = paddedX * 3;
        row[e] += er * weight;
        row[e + 1] += eg * weight;
        row[e + 2] += eb * weight;
    }

    // The first of the palette's count entries nearest to rgb (0xRRGGBB) in squared RGB distance.
    internal static int Nearest(byte[] palette, int count, int rgb)
    {
        int r = Channel(rgb, 0),
            g = Channel(rgb, 1),
            b = Channel(rgb, 2);
        int best = 0,
            bestDistance = int.MaxValue;
        for (int e = 0; e < count; e++)
        {
            int dr = r - palette[e * 3],
                dg = g - palette[(e * 3) + 1],
                db = b - palette[(e * 3) + 2];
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
