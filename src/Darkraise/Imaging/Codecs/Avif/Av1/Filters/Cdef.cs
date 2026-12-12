// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/cdef.c, av1/common/cdef.h, av1/common/cdef_block.c, av1/common/cdef_block.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Filters;

// The frame header's CDEF parameters (cdef_damping, cdef_bits and the luma and chroma strengths, each primary * 4 +
// signalled secondary) and the strength index of every 64x64 unit in raster order.
internal sealed record CdefParams(int Damping, int Bits, int[] Strengths, int[] UvStrengths, int[] Units);

// cdef_list: an 8x8 block of a 64x64 unit, in 8x8 units.
internal readonly record struct CdefBlock(int By, int Bx);

// The constrained directional enhancement filter of a key frame (av1_cdef_frame on one thread) and its block filter
// (av1_cdef_filter_fb), which the strength search shares. A 64x64 unit is filtered from a 16-bit copy of the pre-CDEF
// frame with 2 rows and 8 columns of border, CDEF_VERY_LARGE wherever the border lies outside the coded frame.
internal static class Cdef
{
    internal const int VBorder = 2;
    internal const int HBorder = 8;

    // CDEF_BSTRIDE for 64x64 units.
    internal const int Stride = 64 + 2 * HBorder;

    internal const int BufferSize = Stride * (64 + 2 * VBorder);

    // The offset of the unit's first sample in a buffer of BufferSize.
    internal const int Origin = VBorder * Stride + HBorder;

    internal const ushort VeryLarge = 0x4000;

    internal const int SecStrengths = 4;

    // 8x8 blocks per side of a 64x64 unit: dir and var are indexed by * Blocks + bx.
    internal const int Blocks = 8;

    private const int UnitMi = 16;

    // cdef_directions_padded: Cdef_Directions with two entries of padding at each end, so that dir - 2 and dir + 2
    // index it directly (entry dir + 2, offsets for k = 0 and 1).
    private static readonly int[] s_directions =
    [
        1 * Stride + 0,
        2 * Stride + 0,
        1 * Stride + 0,
        2 * Stride - 1,
        -1 * Stride + 1,
        -2 * Stride + 2,
        0 * Stride + 1,
        -1 * Stride + 2,
        0 * Stride + 1,
        0 * Stride + 2,
        0 * Stride + 1,
        1 * Stride + 2,
        1 * Stride + 1,
        2 * Stride + 2,
        1 * Stride + 0,
        2 * Stride + 1,
        1 * Stride + 0,
        2 * Stride + 0,
        1 * Stride + 0,
        2 * Stride - 1,
        -1 * Stride + 1,
        -2 * Stride + 2,
        0 * Stride + 1,
        -1 * Stride + 2,
    ];

    private static ReadOnlySpan<int> DivTable => [0, 840, 420, 280, 210, 168, 140, 120, 105];

    private static ReadOnlySpan<int> Conv422 => [7, 0, 2, 4, 5, 6, 6, 6];

    private static ReadOnlySpan<int> Conv440 => [1, 2, 2, 2, 3, 4, 6, 0];

    private static int Direction(int dir, int k) => s_directions[(dir + 2) * 2 + k];

    // cdef_find_dir_c: the direction (0 is 45 degrees up-right, 2 horizontal) whose lines best explain the 8x8 block,
    // and the difference between its cost and the orthogonal direction's, over 1024.
    internal static int FindDirection(ReadOnlySpan<ushort> image, int offset, int stride, out int variance, int coeffShift)
    {
        Span<int> cost = stackalloc int[8];
        Span<int> partial = stackalloc int[8 * 15];
        cost.Clear();
        partial.Clear();
        for (int i = 0; i < 8; i++)
        {
            for (int j = 0; j < 8; j++)
            {
                int x = (image[offset + i * stride + j] >> coeffShift) - 128;
                partial[0 * 15 + i + j] += x;
                partial[1 * 15 + i + j / 2] += x;
                partial[2 * 15 + i] += x;
                partial[3 * 15 + 3 + i - j / 2] += x;
                partial[4 * 15 + 7 + i - j] += x;
                partial[5 * 15 + 3 - i / 2 + j] += x;
                partial[6 * 15 + j] += x;
                partial[7 * 15 + i / 2 + j] += x;
            }
        }

        for (int i = 0; i < 8; i++)
        {
            cost[2] += partial[2 * 15 + i] * partial[2 * 15 + i];
            cost[6] += partial[6 * 15 + i] * partial[6 * 15 + i];
        }

        cost[2] *= DivTable[8];
        cost[6] *= DivTable[8];
        for (int i = 0; i < 7; i++)
        {
            cost[0] += (partial[i] * partial[i] + partial[14 - i] * partial[14 - i]) * DivTable[i + 1];
            cost[4] +=
                (partial[4 * 15 + i] * partial[4 * 15 + i] + partial[4 * 15 + 14 - i] * partial[4 * 15 + 14 - i])
                * DivTable[i + 1];
        }

        cost[0] += partial[7] * partial[7] * DivTable[8];
        cost[4] += partial[4 * 15 + 7] * partial[4 * 15 + 7] * DivTable[8];
        for (int i = 1; i < 8; i += 2)
        {
            for (int j = 0; j < 5; j++)
                cost[i] += partial[i * 15 + 3 + j] * partial[i * 15 + 3 + j];
            cost[i] *= DivTable[8];
            for (int j = 0; j < 3; j++)
            {
                cost[i] +=
                    (partial[i * 15 + j] * partial[i * 15 + j] + partial[i * 15 + 10 - j] * partial[i * 15 + 10 - j])
                    * DivTable[2 * j + 2];
            }
        }

        int bestCost = 0;
        int bestDir = 0;
        for (int i = 0; i < 8; i++)
        {
            if (cost[i] > bestCost)
            {
                bestCost = cost[i];
                bestDir = i;
            }
        }

        variance = (bestCost - cost[(bestDir + 4) & 7]) >> 10;
        return bestDir;
    }

    private static int Msb(int value) => 31 - BitOperations.LeadingZeroCount((uint)value);

    // constrain
    private static int Constrain(int diff, int threshold, int damping)
    {
        if (threshold == 0)
            return 0;
        int shift = Math.Max(0, damping - Msb(threshold));
        int magnitude = Math.Abs(diff);
        int value = Math.Clamp(threshold - (magnitude >> shift), 0, magnitude);
        return diff < 0 ? -value : value;
    }

    // adjust_strength: the luma primary strength scaled by the block's directional variance.
    private static int AdjustStrength(int strength, int variance)
    {
        int i = (variance >> 6) != 0 ? Math.Min(Msb(variance >> 6), 12) : 0;
        return variance != 0 ? (strength * (4 + i) + 8) >> 4 : 0;
    }

    // cdef_filter_block_internal: the block of bw x bh samples at input[at], smoothed along dir.
    private static void FilterBlock(
        Span<ushort> dst,
        int dstOffset,
        int dstride,
        ReadOnlySpan<ushort> input,
        int at,
        int priStrength,
        int secStrength,
        int dir,
        int damping,
        int coeffShift,
        int bw,
        int bh
    )
    {
        bool primary = priStrength != 0;
        bool secondary = secStrength != 0;
        bool clip = primary && secondary;
        int tap0 = ((priStrength >> coeffShift) & 1) == 0 ? 4 : 3;
        int tap1 = ((priStrength >> coeffShift) & 1) == 0 ? 2 : 3;
        for (int i = 0; i < bh; i++)
        {
            for (int j = 0; j < bw; j++)
            {
                int position = at + i * Stride + j;
                int x = input[position];
                int sum = 0;
                int max = x;
                int min = x;
                for (int k = 0; k < 2; k++)
                {
                    if (primary)
                    {
                        int offset = Direction(dir, k);
                        int p0 = input[position + offset];
                        int p1 = input[position - offset];
                        int tap = k == 0 ? tap0 : tap1;
                        sum += tap * Constrain(p0 - x, priStrength, damping);
                        sum += tap * Constrain(p1 - x, priStrength, damping);
                        if (clip)
                        {
                            if (p0 != VeryLarge)
                                max = Math.Max(p0, max);
                            if (p1 != VeryLarge)
                                max = Math.Max(p1, max);
                            min = Math.Min(Math.Min(p0, min), p1);
                        }
                    }

                    if (secondary)
                    {
                        int plus = Direction(dir + 2, k);
                        int minus = Direction(dir - 2, k);
                        int s0 = input[position + plus];
                        int s1 = input[position - plus];
                        int s2 = input[position + minus];
                        int s3 = input[position - minus];
                        if (clip)
                        {
                            if (s0 != VeryLarge)
                                max = Math.Max(s0, max);
                            if (s1 != VeryLarge)
                                max = Math.Max(s1, max);
                            if (s2 != VeryLarge)
                                max = Math.Max(s2, max);
                            if (s3 != VeryLarge)
                                max = Math.Max(s3, max);
                            min = Math.Min(Math.Min(Math.Min(Math.Min(s0, min), s1), s2), s3);
                        }

                        int tap = k == 0 ? 2 : 1;
                        sum += tap * Constrain(s0 - x, secStrength, damping);
                        sum += tap * Constrain(s1 - x, secStrength, damping);
                        sum += tap * Constrain(s2 - x, secStrength, damping);
                        sum += tap * Constrain(s3 - x, secStrength, damping);
                    }
                }

                int y = x + ((8 + sum - (sum < 0 ? 1 : 0)) >> 4);
                if (clip)
                    y = Math.Clamp(y, min, max);
                dst[dstOffset + i * dstride + j] = (ushort)y;
            }
        }
    }

    // av1_cdef_filter_fb: filters the listed blocks of one plane of a unit whose samples start at input[Origin].
    // level is the primary strength, secStrength the secondary strength the filter applies (signalled 3 is 4), both
    // before the depth shift. The frame pass (search false) writes each block at its place in dst; the search (search
    // true) packs the blocks in list order, copies the input when both strengths are 0, and finds the luma directions
    // once per unit (dirInit). Chroma takes the luma directions, converted for 4:2:2 in place on the first chroma plane.
    internal static void FilterUnit(
        Span<ushort> dst,
        int dstOffset,
        int dstride,
        ReadOnlySpan<ushort> input,
        int xdec,
        int ydec,
        Span<int> dir,
        Span<int> variance,
        bool search,
        ref bool dirInit,
        int plane,
        ReadOnlySpan<CdefBlock> list,
        int level,
        int secStrength,
        int damping,
        int coeffShift
    )
    {
        int priStrength = level << coeffShift;
        secStrength <<= coeffShift;
        damping += coeffShift - (plane != 0 ? 1 : 0);
        int bwLog2 = 3 - xdec;
        int bhLog2 = 3 - ydec;
        if (search && priStrength == 0 && secStrength == 0)
        {
            for (int bi = 0; bi < list.Length; bi++)
            {
                for (int iy = 0; iy < 1 << bhLog2; iy++)
                {
                    input
                        .Slice(Origin + ((list[bi].By << bhLog2) + iy) * Stride + (list[bi].Bx << bwLog2), 1 << bwLog2)
                        .CopyTo(dst[(dstOffset + (bi << (bwLog2 + bhLog2)) + (iy << bwLog2))..]);
                }
            }

            return;
        }

        if (plane == 0 && (!search || !dirInit))
        {
            foreach (CdefBlock b in list)
            {
                dir[b.By * Blocks + b.Bx] = FindDirection(
                    input,
                    Origin + 8 * b.By * Stride + 8 * b.Bx,
                    Stride,
                    out variance[b.By * Blocks + b.Bx],
                    coeffShift
                );
            }

            dirInit = true;
        }

        if (plane == 1 && xdec != ydec)
        {
            ReadOnlySpan<int> conversion = xdec != 0 ? Conv422 : Conv440;
            foreach (CdefBlock b in list)
                dir[b.By * Blocks + b.Bx] = conversion[dir[b.By * Blocks + b.Bx]];
        }

        int bw = 8 >> xdec;
        int bh = 8 >> ydec;
        for (int bi = 0; bi < list.Length; bi++)
        {
            int by = list[bi].By;
            int bx = list[bi].Bx;
            int t = plane != 0 ? priStrength : AdjustStrength(priStrength, variance[by * Blocks + bx]);
            int at = search ? dstOffset + (bi << (bwLog2 + bhLog2)) : dstOffset + (by << bhLog2) * dstride + (bx << bwLog2);
            FilterBlock(
                dst,
                at,
                search ? 1 << bwLog2 : dstride,
                input,
                Origin + (by * Stride << bhLog2) + (bx << bwLog2),
                t,
                secStrength,
                priStrength != 0 ? dir[by * Blocks + bx] : 0,
                damping,
                coeffShift,
                bw,
                bh
            );
        }
    }

    // av1_cdef_compute_sb_list: the 8x8 blocks of the unit at (miRow, miCol) with a block that is not skipped.
    internal static int ComputeList(Func<int, int, bool> skip, int miRows, int miCols, int miRow, int miCol, Span<CdefBlock> list)
    {
        int maxRows = Math.Min(miRows - miRow, UnitMi);
        int maxCols = Math.Min(miCols - miCol, UnitMi);
        int count = 0;
        for (int r = 0; r < maxRows; r += 2)
        {
            for (int c = 0; c < maxCols; c += 2)
            {
                if (
                    !skip(miRow + r, miCol + c)
                    || !skip(miRow + r, miCol + c + 1)
                    || !skip(miRow + r + 1, miCol + c)
                    || !skip(miRow + r + 1, miCol + c + 1)
                )
                    list[count++] = new CdefBlock(r >> 1, c >> 1);
            }
        }

        return count;
    }

    // The unit's input: the plane's samples from (row - 2, col - 8) to (row + vsize + 2, col + hsize + 8) at Origin,
    // CDEF_VERY_LARGE outside the plane (whose size is the coded frame's).
    internal static void FillInput(Span<ushort> buffer, Av1Plane plane, int row, int col, int hsize, int vsize)
    {
        for (int y = -VBorder; y < vsize + VBorder; y++)
        {
            Span<ushort> target = buffer.Slice(Origin + y * Stride - HBorder, hsize + 2 * HBorder);
            int py = row + y;
            if (py < 0 || py >= plane.Height)
            {
                target.Fill(VeryLarge);
                continue;
            }

            int first = Math.Max(0, col - HBorder);
            int end = Math.Min(plane.Width, col + hsize + HBorder);
            target.Fill(VeryLarge);
            plane.Samples.AsSpan(py * plane.Width + first, end - first).CopyTo(target[(first - col + HBorder)..]);
        }
    }

    // av1_cdef_frame on one thread: each 64x64 unit with a block that is not skipped is filtered at its strengths
    // from the pre-CDEF frame. planes are the reconstruction at the coded size (miCols * 4 by miRows * 4, subsampled
    // for chroma), filtered in place; the token is checked before each row of units.
    internal static void Apply(
        Av1Plane[] planes,
        int subX,
        int subY,
        CdefParams cdef,
        Func<int, int, bool> skip,
        int miRows,
        int miCols,
        int bitDepth,
        CancellationToken cancellationToken
    )
    {
        var unfiltered = new Av1Plane[planes.Length];
        for (int p = 0; p < planes.Length; p++)
        {
            unfiltered[p] = new Av1Plane(planes[p].Width, planes[p].Height, planes[p].BitDepth);
            planes[p].Samples.AsSpan().CopyTo(unfiltered[p].Samples);
        }

        int coeffShift = Math.Max(bitDepth - 8, 0);
        ushort[] buffer = AllocationHook.Allocate<ushort>(BufferSize);
        Span<CdefBlock> list = stackalloc CdefBlock[Blocks * Blocks];
        Span<int> dir = stackalloc int[Blocks * Blocks];
        Span<int> variance = stackalloc int[Blocks * Blocks];
        int unit = 0;
        for (int fbr = 0; fbr * UnitMi < miRows; fbr++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int fbc = 0; fbc * UnitMi < miCols; fbc++, unit++)
            {
                int index = cdef.Units[unit];
                if (index < 0)
                    continue;
                int lumaLevel = cdef.Strengths[index] / SecStrengths;
                int lumaSec = SecondaryOf(cdef.Strengths[index]);
                int uvLevel = planes.Length > 1 ? cdef.UvStrengths[index] / SecStrengths : 0;
                int uvSec = planes.Length > 1 ? SecondaryOf(cdef.UvStrengths[index]) : 0;
                bool uvZero = uvLevel == 0 && uvSec == 0;
                if (lumaLevel == 0 && lumaSec == 0 && uvZero)
                    continue;
                int count = ComputeList(skip, miRows, miCols, fbr * UnitMi, fbc * UnitMi, list);
                if (count == 0)
                    continue;
                dir.Clear();
                variance.Clear();
                bool dirInit = false;
                for (int p = 0; p < planes.Length; p++)
                {
                    if (p > 0 && uvZero)
                        continue;
                    int xdec = p == 0 ? 0 : subX;
                    int ydec = p == 0 ? 0 : subY;
                    int hsize = Math.Min(UnitMi, miCols - fbc * UnitMi) << (2 - xdec);
                    int vsize = Math.Min(UnitMi, miRows - fbr * UnitMi) << (2 - ydec);
                    int row = fbr * 64 >> ydec;
                    int col = fbc * 64 >> xdec;
                    FillInput(buffer, unfiltered[p], row, col, hsize, vsize);
                    FilterUnit(
                        planes[p].Samples,
                        row * planes[p].Width + col,
                        planes[p].Width,
                        buffer,
                        xdec,
                        ydec,
                        dir,
                        variance,
                        search: false,
                        ref dirInit,
                        p,
                        list[..count],
                        p == 0 ? lumaLevel : uvLevel,
                        p == 0 ? lumaSec : uvSec,
                        cdef.Damping,
                        coeffShift
                    );
                }
            }
        }
    }

    // The secondary strength the filter applies for a strength's signalled one (3 applies 4).
    internal static int SecondaryOf(int strength)
    {
        int signalled = strength % SecStrengths;
        return signalled + (signalled == 3 ? 1 : 0);
    }
}
