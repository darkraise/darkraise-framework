// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/cdef.c, av1/common/cdef.h, av1/common/cdef_block.c, av1/common/cdef_block.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Filters;

// The frame header's CDEF parameters (cdef_damping, cdef_bits and the luma and chroma strengths, each primary * 4 +
// signalled secondary) and the strength index of every 64x64 unit in raster order.
internal sealed record CdefParams(int Damping, int Bits, int[] Strengths, int[] UvStrengths, int[] Units);

// cdef_list: an 8x8 block of a 64x64 unit, in 8x8 units.
internal readonly record struct CdefBlock(int By, int Bx);

// The constrained directional enhancement filter of a frame (av1_cdef_frame) and its block filter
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

    private static ReadOnlySpan<int> Conv422 => [7, 0, 2, 4, 5, 6, 6, 6];

    private static ReadOnlySpan<int> Conv440 => [1, 2, 2, 2, 3, 4, 6, 0];

    internal static int Direction(int dir, int k) => s_directions[(dir + 2) * 2 + k];

    internal static int Msb(int value) => 31 - BitOperations.LeadingZeroCount((uint)value);

    // adjust_strength: the luma primary strength scaled by the block's directional variance.
    private static int AdjustStrength(int strength, int variance)
    {
        int i = (variance >> 6) != 0 ? Math.Min(Msb(variance >> 6), 12) : 0;
        return variance != 0 ? (strength * (4 + i) + 8) >> 4 : 0;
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
                dir[b.By * Blocks + b.Bx] = CdefSimd.FindDirection(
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
            CdefSimd.FilterBlock(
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
            int before = first - col + HBorder;
            target[..before].Fill(VeryLarge);
            plane.Samples.AsSpan(py * plane.Width + first, end - first).CopyTo(target[before..]);
            target[(before + end - first)..].Fill(VeryLarge);
        }
    }

    // av1_cdef_frame: each 64x64 unit with a block that is not skipped is filtered at its strengths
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
        CancellationToken cancellationToken,
        int threads = 1
    )
    {
        var unfiltered = new Av1Plane[planes.Length];
        for (int p = 0; p < planes.Length; p++)
        {
            unfiltered[p] = new Av1Plane(planes[p].Width, planes[p].Height, planes[p].BitDepth);
            planes[p].Samples.AsSpan().CopyTo(unfiltered[p].Samples);
        }

        int coeffShift = Math.Max(bitDepth - 8, 0);
        int columns = (miCols + UnitMi - 1) / UnitMi;
        Av1Rows.Run((miRows + UnitMi - 1) / UnitMi, threads, static _ => AllocationHook.Allocate<ushort>(BufferSize), FilterRow);

        void FilterRow(ushort[] buffer, int fbr)
        {
            Span<CdefBlock> list = stackalloc CdefBlock[Blocks * Blocks];
            Span<int> dir = stackalloc int[Blocks * Blocks];
            Span<int> variance = stackalloc int[Blocks * Blocks];
            int unit = fbr * columns;
            AvifCheckpoints.Check(AvifCheckpoint.Cdef, fbr * UnitMi, cancellationToken);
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
