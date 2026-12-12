// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/utils/palette.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// Also ports ApplyPalette and its helpers from src/enc/vp8l_enc.c and VP8LBundleColorMap_C from
// src/dsp/lossless_enc.c.

// PaletteSorting (utils/palette.h).
internal enum Vp8LPaletteSorting
{
    SortedDefault = 0,

    // Minimises the L1 deltas between consecutive colours, RGB weighing more than alpha.
    MinimizeDelta = 1,

    // The modified Zeng method of Pinho and Neves, "A Survey on Palette Reordering Methods for Improving the
    // Compression of Color-Indexed Images".
    ModifiedZeng = 2,
    UnusedPalette = 3,
    Num = 4,
}

internal static class Vp8LPalette
{
    public const int MaxPaletteSize = 256;

    private const int ColorHashSize = MaxPaletteSize * 4;
    private const int ColorHashRightShift = 22;
    private const int ApplyPaletteGreedyMax = 4;
    private const int PaletteInvSizeBits = 11;
    private const int PaletteInvSize = 1 << PaletteInvSizeBits;

    private enum PaletteLookup
    {
        Greedy,
        Hash0,
        Hash1,
        Hash2,
        Sorted,
    }

    // SearchColorNoIdx: the index of color in sorted. libwebp loops forever when color is missing; this throws.
    public static int SearchColorNoIdx(ReadOnlySpan<uint> sorted, uint color, int numColors)
    {
        int low = 0,
            hi = numColors;
        if (sorted[low] == color)
        {
            return low;
        }
        while (true)
        {
            int mid = (low + hi) >> 1;
            if (sorted[mid] == color)
            {
                return mid;
            }
            if (hi - low <= 1)
            {
                throw new InvalidOperationException("The colour is not in the palette.");
            }
            if (sorted[mid] < color)
            {
                low = mid;
            }
            else
            {
                hi = mid;
            }
        }
    }

    // PrepareMapToPalette: sorted is the palette in increasing order, idxMap maps a sorted index to its palette index.
    // The colours are distinct, so the order of qsort is the only one.
    public static void PrepareMapToPalette(ReadOnlySpan<uint> palette, int numColors, Span<uint> sorted, Span<uint> idxMap)
    {
        palette[..numColors].CopyTo(sorted);
        sorted[..numColors].Sort();
        for (int i = 0; i < numColors; ++i)
        {
            idxMap[SearchColorNoIdx(sorted, palette[i], numColors)] = (uint)i;
        }
    }

    // GetColorPalette: the number of distinct colours, or MaxPaletteSize + 1 when there are more. An empty
    // paletteSorted is libwebp's NULL; otherwise it receives the colours in increasing order.
    public static int GetColorPalette(
        ReadOnlySpan<uint> argb,
        int width,
        int height,
        int stride,
        Span<uint> paletteSorted,
        CancellationToken cancellationToken
    )
    {
        int numColors = 0;
        Span<byte> inUse = stackalloc byte[ColorHashSize];
        Span<uint> colors = stackalloc uint[ColorHashSize];
        inUse.Clear();
        colors.Clear();
        uint lastPix = ~argb[0];
        int row = 0;
        for (int y = 0; y < height; ++y)
        {
            CheckRow(y, cancellationToken);
            for (int x = 0; x < width; ++x)
            {
                if (argb[row + x] == lastPix)
                {
                    continue;
                }
                lastPix = argb[row + x];
                int key = Vp8LColorCache.HashPix(lastPix, ColorHashRightShift);
                while (true)
                {
                    if (inUse[key] == 0)
                    {
                        colors[key] = lastPix;
                        inUse[key] = 1;
                        ++numColors;
                        if (numColors > MaxPaletteSize)
                        {
                            return MaxPaletteSize + 1;
                        }
                        break;
                    }
                    if (colors[key] == lastPix)
                    {
                        break;
                    }
                    // Linear probing.
                    ++key;
                    key &= ColorHashSize - 1;
                }
            }
            row += stride;
        }

        if (!paletteSorted.IsEmpty)
        {
            numColors = 0;
            for (int i = 0; i < ColorHashSize; ++i)
            {
                if (inUse[i] != 0)
                {
                    paletteSorted[numColors] = colors[i];
                    ++numColors;
                }
            }
            paletteSorted[..numColors].Sort();
        }
        return numColors;
    }

    // PaletteSort: palette receives paletteSorted (the output of GetColorPalette) reordered by method. False for the
    // methods that are not sortings, where libwebp asserts. ModifiedZeng leaves palette untouched for one colour, as
    // libwebp does.
    public static bool PaletteSort(
        Vp8LPaletteSorting method,
        ReadOnlySpan<uint> argb,
        int width,
        int height,
        int stride,
        ReadOnlySpan<uint> paletteSorted,
        int numColors,
        Span<uint> palette,
        CancellationToken cancellationToken
    )
    {
        switch (method)
        {
            case Vp8LPaletteSorting.SortedDefault:
                // A trailing 0 need not be stored, and it is the first sorted colour.
                if (paletteSorted[0] == 0 && numColors > 17)
                {
                    paletteSorted[1..numColors].CopyTo(palette);
                    palette[numColors - 1] = 0;
                }
                else
                {
                    paletteSorted[..numColors].CopyTo(palette);
                }
                return true;
            case Vp8LPaletteSorting.MinimizeDelta:
                PaletteSortMinimizeDeltas(paletteSorted, numColors, palette);
                return true;
            case Vp8LPaletteSorting.ModifiedZeng:
                PaletteSortModifiedZeng(argb, width, height, stride, paletteSorted, (uint)numColors, palette, cancellationToken);
                return true;
            default:
                return false;
        }
    }

    // ApplyPalette: each row of src becomes palette indices bundled by BundleColorMap into dst. Every src colour must
    // be in the palette. src and dst may be the same memory when dstStride <= srcStride: a source row is read whole
    // before its destination row is written.
    public static void ApplyPalette(
        ReadOnlySpan<uint> src,
        int srcStride,
        Span<uint> dst,
        int dstStride,
        ReadOnlySpan<uint> palette,
        int paletteSize,
        int width,
        int height,
        int xbits,
        CancellationToken cancellationToken
    )
    {
        byte[] tmpRow = new byte[width];
        Span<ushort> buffer = stackalloc ushort[PaletteInvSize];
        Span<uint> idxMap = stackalloc uint[MaxPaletteSize];
        Span<uint> paletteSorted = stackalloc uint[MaxPaletteSize];
        PaletteLookup lookup;
        if (paletteSize < ApplyPaletteGreedyMax)
        {
            lookup = PaletteLookup.Greedy;
        }
        else
        {
            // The first hash that maps the palette to distinct slots of a 1 << PaletteInvSizeBits table.
            int i;
            for (i = 0; i < 3; ++i)
            {
                bool useLut = true;
                buffer.Fill(0xffff);
                for (int j = 0; j < paletteSize; ++j)
                {
                    uint ind = Hash(i, palette[j]);
                    if (buffer[(int)ind] != 0xffff)
                    {
                        useLut = false;
                        break;
                    }
                    buffer[(int)ind] = (ushort)j;
                }
                if (useLut)
                {
                    break;
                }
            }
            lookup = (PaletteLookup)(i + 1);
            if (lookup == PaletteLookup.Sorted)
            {
                PrepareMapToPalette(palette, paletteSize, paletteSorted, idxMap);
            }
        }

        // APPLY_PALETTE_FOR, with a one-pixel cache.
        uint prevPix = palette[0];
        uint prevIdx = 0;
        int srcRow = 0;
        int dstRow = 0;
        for (int y = 0; y < height; ++y)
        {
            CheckRow(y, cancellationToken);
            for (int x = 0; x < width; ++x)
            {
                uint pix = src[srcRow + x];
                if (pix != prevPix)
                {
                    prevIdx = lookup switch
                    {
                        PaletteLookup.Greedy => SearchColorGreedy(palette, pix),
                        PaletteLookup.Hash0 => buffer[(int)ApplyPaletteHash0(pix)],
                        PaletteLookup.Hash1 => buffer[(int)ApplyPaletteHash1(pix)],
                        PaletteLookup.Hash2 => buffer[(int)ApplyPaletteHash2(pix)],
                        _ => idxMap[SearchColorNoIdx(paletteSorted, pix, paletteSize)],
                    };
                    prevPix = pix;
                }
                tmpRow[x] = (byte)prevIdx;
            }
            BundleColorMap(tmpRow, width, xbits, dst[dstRow..]);
            srcRow += srcStride;
            dstRow += dstStride;
        }
    }

    // VP8LBundleColorMap_C: packs 1, 2, 4 or 8 indices (xbits 3, 2, 1, 0) into the green channel of one pixel.
    public static void BundleColorMap(ReadOnlySpan<byte> row, int width, int xbits, Span<uint> dst)
    {
        if (xbits > 0)
        {
            int bitDepth = 1 << (3 - xbits);
            int mask = (1 << xbits) - 1;
            uint code = 0xff000000;
            for (int x = 0; x < width; ++x)
            {
                int xsub = x & mask;
                if (xsub == 0)
                {
                    code = 0xff000000;
                }
                code |= (uint)(row[x] << (8 + bitDepth * xsub));
                dst[x >> xbits] = code;
            }
        }
        else
        {
            for (int x = 0; x < width; ++x)
            {
                dst[x] = 0xff000000 | (uint)(row[x] << 8);
            }
        }
    }

    private static void CheckRow(int y, CancellationToken cancellationToken)
    {
        if (y == 0 || (y & 15) == 0)
        {
            WebPCheckpoints.Check(WebPCheckpoint.EncodeRows, y, cancellationToken);
        }
    }

    // SearchColorGreedy reads palette[1] and palette[2] whatever the palette size (libwebp's palette array always has
    // MaxPaletteSize entries); a colour of the palette is found before any entry past its size.
    private static uint SearchColorGreedy(ReadOnlySpan<uint> palette, uint color)
    {
        if (color == palette[0])
        {
            return 0;
        }
        if (palette.Length > 1 && color == palette[1])
        {
            return 1;
        }
        if (palette.Length > 2 && color == palette[2])
        {
            return 2;
        }
        return 3;
    }

    private static uint Hash(int index, uint color) =>
        index switch
        {
            0 => ApplyPaletteHash0(color),
            1 => ApplyPaletteHash1(color),
            _ => ApplyPaletteHash2(color),
        };

    // Green only.
    private static uint ApplyPaletteHash0(uint color) => (color >> 8) & 0xff;

    // The next two ignore alpha.
    private static uint ApplyPaletteHash1(uint color) =>
        (uint)((color & 0x00ffffffu) * 4222244071ul) >> (32 - PaletteInvSizeBits);

    private static uint ApplyPaletteHash2(uint color) =>
        (uint)((color & 0x00ffffffu) * ((1ul << 31) - 1)) >> (32 - PaletteInvSizeBits);

    private static uint PaletteComponentDistance(uint v) => v <= 128 ? v : 256 - v;

    // Relates to the entropy of the palette's delta coding.
    private static uint PaletteColorDistance(uint col1, uint col2)
    {
        const uint MoreWeightForRgbThanForAlpha = 9;
        uint diff = SubPixels(col1, col2);
        uint score = PaletteComponentDistance(diff & 0xff);
        score += PaletteComponentDistance((diff >> 8) & 0xff);
        score += PaletteComponentDistance((diff >> 16) & 0xff);
        score *= MoreWeightForRgbThanForAlpha;
        score += PaletteComponentDistance((diff >> 24) & 0xff);
        return score;
    }

    private static uint SubPixels(uint a, uint b)
    {
        uint alphaAndGreen = 0x00ff00ffu + (a & 0xff00ff00u) - (b & 0xff00ff00u);
        uint redAndBlue = 0xff00ff00u + (a & 0x00ff00ffu) - (b & 0x00ff00ffu);
        return (alphaAndGreen & 0xff00ff00u) | (redAndBlue & 0x00ff00ffu);
    }

    // Whether the RGB deltas of the sorted palette change sign; monotonic palettes (grey or green-only images) gain
    // nothing from the greedy reordering.
    private static bool PaletteHasNonMonotonousDeltas(ReadOnlySpan<uint> palette, int numColors)
    {
        uint predict = 0x000000;
        int signFound = 0x00;
        for (int i = 0; i < numColors; ++i)
        {
            uint diff = SubPixels(palette[i], predict);
            byte rd = (byte)((diff >> 16) & 0xff);
            byte gd = (byte)((diff >> 8) & 0xff);
            byte bd = (byte)(diff & 0xff);
            if (rd != 0x00)
            {
                signFound |= rd < 0x80 ? 1 : 2;
            }
            if (gd != 0x00)
            {
                signFound |= gd < 0x80 ? 8 : 16;
            }
            if (bd != 0x00)
            {
                signFound |= bd < 0x80 ? 64 : 128;
            }
            predict = palette[i];
        }
        return (signFound & (signFound << 1)) != 0;
    }

    private static void PaletteSortMinimizeDeltas(ReadOnlySpan<uint> paletteSorted, int numColors, Span<uint> palette)
    {
        uint predict = 0x00000000;
        paletteSorted[..numColors].CopyTo(palette);
        if (!PaletteHasNonMonotonousDeltas(paletteSorted, numColors))
        {
            return;
        }
        if (numColors > 17 && palette[0] == 0)
        {
            --numColors;
            (palette[numColors], palette[0]) = (palette[0], palette[numColors]);
        }
        // Greedily the closest colour to the previous one: the palette is stored delta-coded.
        for (int i = 0; i < numColors; ++i)
        {
            int bestIx = i;
            uint bestScore = ~0u;
            for (int k = i; k < numColors; ++k)
            {
                uint curScore = PaletteColorDistance(palette[k], predict);
                if (bestScore > curScore)
                {
                    bestScore = curScore;
                    bestIx = k;
                }
            }
            (palette[bestIx], palette[i]) = (palette[i], palette[bestIx]);
            predict = palette[i];
        }
    }

    // CoOccurrenceFindMax: c1 is the index most often next to other indices, c2 the one most often next to c1.
    private static void CoOccurrenceFindMax(ReadOnlySpan<uint> cooccurrence, uint numColors, out byte c1, out byte c2)
    {
        uint bestSum = 0u;
        c1 = 0;
        for (uint i = 0; i < numColors; ++i)
        {
            uint sum = 0;
            for (uint j = 0; j < numColors; ++j)
            {
                sum += cooccurrence[(int)(i * numColors + j)];
            }
            if (sum > bestSum)
            {
                bestSum = sum;
                c1 = (byte)i;
            }
        }
        c2 = 0;
        uint bestCooccurrence = 0u;
        for (uint i = 0; i < numColors; ++i)
        {
            if (cooccurrence[(int)(c1 * numColors + i)] > bestCooccurrence)
            {
                bestCooccurrence = cooccurrence[(int)(c1 * numColors + i)];
                c2 = (byte)i;
            }
        }
    }

    // CoOccurrenceBuild: 4-connected neighbour counts of the palette indices.
    private static void CoOccurrenceBuild(
        ReadOnlySpan<uint> argb,
        int width,
        int height,
        int stride,
        ReadOnlySpan<uint> palette,
        uint numColors,
        Span<uint> cooccurrence,
        CancellationToken cancellationToken
    )
    {
        uint[] lines = new uint[2 * width];
        int lineTop = 0;
        int lineCurrent = width;
        int src = 0;
        uint prevPix = ~argb[0];
        uint prevIdx = 0u;
        Span<uint> idxMap = stackalloc uint[MaxPaletteSize];
        Span<uint> paletteSorted = stackalloc uint[MaxPaletteSize];
        idxMap.Clear();
        PrepareMapToPalette(palette, (int)numColors, paletteSorted, idxMap);
        for (int y = 0; y < height; ++y)
        {
            CheckRow(y, cancellationToken);
            for (int x = 0; x < width; ++x)
            {
                uint pix = argb[src + x];
                if (pix != prevPix)
                {
                    prevIdx = idxMap[SearchColorNoIdx(paletteSorted, pix, (int)numColors)];
                    prevPix = pix;
                }
                lines[lineCurrent + x] = prevIdx;
                if (x > 0 && prevIdx != lines[lineCurrent + x - 1])
                {
                    uint leftIdx = lines[lineCurrent + x - 1];
                    ++cooccurrence[(int)(prevIdx * numColors + leftIdx)];
                    ++cooccurrence[(int)(leftIdx * numColors + prevIdx)];
                }
                if (y > 0 && prevIdx != lines[lineTop + x])
                {
                    uint topIdx = lines[lineTop + x];
                    ++cooccurrence[(int)(prevIdx * numColors + topIdx)];
                    ++cooccurrence[(int)(topIdx * numColors + prevIdx)];
                }
            }
            (lineTop, lineCurrent) = (lineCurrent, lineTop);
            src += stride;
        }
    }

    private static void PaletteSortModifiedZeng(
        ReadOnlySpan<uint> argb,
        int width,
        int height,
        int stride,
        ReadOnlySpan<uint> paletteIn,
        uint numColors,
        Span<uint> palette,
        CancellationToken cancellationToken
    )
    {
        if (numColors <= 1)
        {
            return;
        }
        uint[] cooccurrence = new uint[numColors * numColors];
        CoOccurrenceBuild(argb, width, height, stride, paletteIn, numColors, cooccurrence, cancellationToken);

        Span<byte> remapping = stackalloc byte[MaxPaletteSize];
        CoOccurrenceFindMax(cooccurrence, numColors, out remapping[0], out remapping[1]);

        // The list grows at both ends: first and last index a circular buffer of numColors entries.
        uint first = 0;
        uint last = 1;
        uint numSums = numColors - 2;
        if (numSums > 0)
        {
            // libwebp's struct Sum array, split in two.
            Span<byte> sumIndex = stackalloc byte[MaxPaletteSize];
            Span<uint> sumValue = stackalloc uint[MaxPaletteSize];
            int bestSum = 0;
            sumIndex[0] = 0;
            sumValue[0] = 0;
            for (uint i = 0, j = 0; i < numColors; ++i)
            {
                if (i == remapping[0] || i == remapping[1])
                {
                    continue;
                }
                sumIndex[(int)j] = (byte)i;
                sumValue[(int)j] =
                    cooccurrence[(int)(i * numColors + remapping[0])] + cooccurrence[(int)(i * numColors + remapping[1])];
                if (sumValue[(int)j] > sumValue[bestSum])
                {
                    bestSum = (int)j;
                }
                ++j;
            }

            while (numSums > 0)
            {
                byte bestIndex = sumIndex[bestSum];
                // Prepend when the index sits better next to the first entries, append otherwise.
                int delta = 0;
                int n = (int)(numColors - numSums);
                for (uint ind = first, j = 0; (ind + j) % numColors != last + 1; ++j)
                {
                    ushort lJ = remapping[(int)((ind + j) % numColors)];
                    delta += (n - 1 - 2 * (int)j) * (int)cooccurrence[(int)(bestIndex * numColors + lJ)];
                }
                if (delta > 0)
                {
                    first = first == 0 ? numColors - 1 : first - 1;
                    remapping[(int)first] = bestIndex;
                }
                else
                {
                    ++last;
                    remapping[(int)last] = bestIndex;
                }
                sumIndex[bestSum] = sumIndex[(int)numSums - 1];
                sumValue[bestSum] = sumValue[(int)numSums - 1];
                --numSums;
                bestSum = 0;
                for (int i = 0; i < (int)numSums; ++i)
                {
                    sumValue[i] += cooccurrence[(int)(bestIndex * numColors + sumIndex[i])];
                    if (sumValue[i] > sumValue[bestSum])
                    {
                        bestSum = i;
                    }
                }
            }
        }

        for (uint i = 0; i < numColors; ++i)
        {
            palette[(int)i] = paletteIn[remapping[(int)((first + i) % numColors)]];
        }
    }
}
