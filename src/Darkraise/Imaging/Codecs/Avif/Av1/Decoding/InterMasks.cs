// Origin: https://code.videolan.org/videolan/dav1d/-/tree/1.5.1 src/wedge.c, src/tables.c
// Version: dav1d 1.5.1, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// How much of each sample, in 64ths, comes from the first of two predictions.
internal static class InterMasks
{
    private const int MasterSide = 64;
    private const int WedgeCount = 16;

    // The wedges of the nine sizes that have them, by size, by the halving of the plane (none, across, both), by
    // rounding and by wedge.
    private static readonly byte[][] Wedges = MakeWedges();

    private static readonly (int Width, int Height, byte[] Mask)[] Smooth = MakeSmooth();

    private static ReadOnlySpan<byte> SmoothWeights =>
        [60, 52, 45, 39, 34, 30, 26, 22, 19, 17, 15, 13, 11, 10, 8, 7, 6, 6, 5, 4, 4, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1, 1];

    // dav1d_obmc_masks: the weights of a neighbour's prediction by the distance from it, for an overlap of a power of 2
    // samples, which begins at that place.
    // csharpier-ignore
    private static ReadOnlySpan<byte> OverlapWeights =>
    [
        0, 0, 19, 0, 25, 14, 5, 0, 28, 22, 16, 11, 7, 3, 0, 0,
        30, 27, 24, 21, 18, 15, 12, 10, 8, 6, 4, 3, 0, 0, 0, 0,
        31, 29, 28, 26, 24, 23, 21, 20, 19, 17, 16, 14, 13, 12, 11, 9,
        8, 7, 6, 5, 4, 4, 3, 2, 0, 0, 0, 0, 0, 0, 0, 0,
    ];

    internal static ReadOnlySpan<byte> Overlap(int length) => OverlapWeights.Slice(length, (length * 3) >> 2);

    // The wedge of a block of width x height luma samples in a plane halved so often, rows of the plane's width.
    internal static ReadOnlySpan<byte> Wedge(int width, int height, int halvings, bool isRoundedDown, int wedge) =>
        Wedges[Index(width, height, halvings, isRoundedDown ? 1 : 0, wedge)];

    // The weights of the intra prediction of a plane's block of width x height samples.
    internal static ReadOnlySpan<byte> InterIntra(int width, int height, InterIntraMode mode)
    {
        foreach ((int wide, int high, byte[] mask) in Smooth)
        {
            if (wide == width && high == height)
                return mask.AsSpan((int)mode * width * height, width * height);
        }

        throw new ArgumentOutOfRangeException(nameof(width));
    }

    private static int Index(int width, int height, int halvings, int rounding, int wedge)
    {
        int across = Math.ILogB(width) - 3;
        int down = Math.ILogB(height) - 3;
        return (((across * 3 + down) * 3 + halvings) * 2 + rounding) * WedgeCount + wedge;
    }

    private static (int Width, int Height, byte[] Mask)[] MakeSmooth()
    {
        ReadOnlySpan<(int Width, int Height)> sizes =
        [
            (32, 32),
            (32, 16),
            (16, 32),
            (16, 16),
            (16, 8),
            (8, 32),
            (8, 16),
            (8, 8),
            (8, 4),
            (4, 16),
            (4, 8),
            (4, 4),
        ];
        var made = new (int, int, byte[])[sizes.Length];
        for (int i = 0; i < sizes.Length; i++)
        {
            (int width, int height) = sizes[i];
            int area = width * height;
            int step = 32 / Math.Max(width, height);
            var mask = new byte[4 * area];
            for (int at = 0; at < area; at++)
            {
                int x = at % width;
                int y = at / width;
                mask[at] = 32;
                mask[area + at] = SmoothWeights[y * step];
                mask[2 * area + at] = SmoothWeights[x * step];
                mask[3 * area + at] = SmoothWeights[Math.Min(x, y) * step];
            }

            made[i] = (width, height, mask);
        }

        return made;
    }

    // dav1d_init_ii_wedge_masks. The six edges, each through the middle of 64 x 64 samples: level, upright and four
    // slanted ones.
    private static byte[][] MakeWedges()
    {
        ReadOnlySpan<byte> odd = [1, 2, 6, 18, 37, 53, 60, 63];
        ReadOnlySpan<byte> even = [1, 4, 11, 27, 46, 58, 62, 63];
        ReadOnlySpan<byte> straight = [0, 2, 7, 21, 43, 57, 62, 64];
        var masters = new byte[6][];
        for (int i = 0; i < masters.Length; i++)
            masters[i] = new byte[MasterSide * MasterSide];
        for (int y = 0; y < MasterSide; y++)
        {
            Border(masters[1].AsSpan(y * MasterSide, MasterSide), straight, 32);
            Border(masters[3].AsSpan(y * MasterSide, MasterSide), (y & 1) == 0 ? even : odd, 48 - ((y + 1) >> 1));
        }

        for (int y = 0; y < MasterSide; y++)
        {
            for (int x = 0; x < MasterSide; x++)
            {
                masters[0][x * MasterSide + y] = masters[1][y * MasterSide + x];
                masters[2][x * MasterSide + y] = masters[3][y * MasterSide + x];
            }
        }

        for (int y = 0; y < MasterSide; y++)
        {
            for (int x = 0; x < MasterSide; x++)
            {
                masters[4][y * MasterSide + MasterSide - 1 - x] = masters[3][y * MasterSide + x];
                masters[5][y * MasterSide + MasterSide - 1 - x] = masters[2][y * MasterSide + x];
            }
        }

        var wedges = new byte[Index(32, 32, 2, 1, WedgeCount)][];
        Fill(32, 32, 0x7bfb);
        Fill(32, 16, 0x7beb);
        Fill(32, 8, 0x6beb);
        Fill(16, 32, 0x7beb);
        Fill(16, 16, 0x7bfb);
        Fill(16, 8, 0x7beb);
        Fill(8, 32, 0x7aeb);
        Fill(8, 16, 0x7beb);
        Fill(8, 8, 0x7bfb);
        return wedges;

        void Fill(int width, int height, int signs)
        {
            ReadOnlySpan<byte> book =
                width == height ? Square
                : width < height ? Tall
                : Wide;
            for (int i = 0; i < WedgeCount; i++)
            {
                byte[] master = masters[book[3 * i]];
                int left = 32 - ((width * book[3 * i + 1]) >> 3);
                int top = 32 - ((height * book[3 * i + 2]) >> 3);
                bool isTurned = ((signs >> i) & 1) != 0;
                var mask = new byte[width * height];
                for (int at = 0; at < mask.Length; at++)
                {
                    byte value = master[(top + at / width) * MasterSide + left + at % width];
                    mask[at] = isTurned ? (byte)(64 - value) : value;
                }

                for (int rounding = 0; rounding < 2; rounding++)
                {
                    wedges[Index(width, height, 0, rounding, i)] = mask;
                    wedges[Index(width, height, 1, rounding, i)] = Halve(mask, width, height, 0, rounding);
                    wedges[Index(width, height, 2, rounding, i)] = Halve(mask, width, height, 1, rounding);
                }
            }
        }
    }

    // init_chroma.
    private static byte[] Halve(byte[] mask, int width, int height, int down, int rounding)
    {
        var halved = new byte[(width >> 1) * (height >> down)];
        for (int at = 0; at < halved.Length; at++)
        {
            int from = ((at / (width >> 1)) << down) * width + at % (width >> 1) * 2;
            int sum = mask[from] + mask[from + 1] + 1;
            if (down != 0)
                sum += mask[from + width] + mask[from + width + 1] + 1;
            halved[at] = (byte)((sum - rounding) >> (1 + down));
        }

        return halved;
    }

    // insert_border.
    private static void Border(Span<byte> row, ReadOnlySpan<byte> edge, int middle)
    {
        for (int x = 0; x < row.Length; x++)
        {
            int at = x - middle + 4;
            row[x] =
                at < 0 ? (byte)0
                : at < edge.Length ? edge[at]
                : (byte)64;
        }
    }

    // wedge_codebook_16: the edge and its middle in eighths of the width and height; 0 level, 1 upright, 2 to 5 slanted
    // by 27, 63, 117 and 153 degrees.
    // csharpier-ignore
    private static ReadOnlySpan<byte> Tall =>
    [
        2, 4, 4, 3, 4, 4, 4, 4, 4, 5, 4, 4, 0, 4, 2, 0, 4, 4, 0, 4, 6, 1, 4, 4,
        2, 4, 2, 2, 4, 6, 5, 4, 2, 5, 4, 6, 3, 2, 4, 3, 6, 4, 4, 2, 4, 4, 6, 4,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<byte> Wide =>
    [
        2, 4, 4, 3, 4, 4, 4, 4, 4, 5, 4, 4, 1, 2, 4, 1, 4, 4, 1, 6, 4, 0, 4, 4,
        2, 4, 2, 2, 4, 6, 5, 4, 2, 5, 4, 6, 3, 2, 4, 3, 6, 4, 4, 2, 4, 4, 6, 4,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<byte> Square =>
    [
        2, 4, 4, 3, 4, 4, 4, 4, 4, 5, 4, 4, 0, 4, 2, 0, 4, 6, 1, 2, 4, 1, 6, 4,
        2, 4, 2, 2, 4, 6, 5, 4, 2, 5, 4, 6, 3, 2, 4, 3, 6, 4, 4, 2, 4, 4, 6, 4,
    ];
}
