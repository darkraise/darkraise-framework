// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/var_based_part.c, av1/encoder/var_based_part.h, aom_dsp/avg.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Search;

// av1_choose_var_based_partitioning for a key frame's 64x64 superblock (speed 9): the variance tree of the 4x4
// averages, the key-frame thresholds of set_vbp_thresholds and set_vt_partitioning's walk, which writes each chosen
// block's size plus 1 at its top-left 4x4 unit of the grid (set_block_size).
internal static class VariancePartition
{
    // RESOLUTION_720P.
    private const int Resolution720P = 1280 * 720;

    // PART_EVAL_STATUS.
    private enum PartEval
    {
        All,
        OnlySplit,
        OnlyNone,
    }

    // VPartVar: a sum of squares, a sum and log2 of the number of averages they cover.
    private struct PartVar
    {
        internal uint SumSquareError;
        internal int SumError;
        internal int Log2Count;

        // get_variance, whose 256 * (unsigned) product wraps as libaom's does.
        internal readonly int Variance =>
            (int)(256u * (SumSquareError - (uint)(((long)SumError * SumError) >> Log2Count)) >> Log2Count);

        internal static PartVar Sum(PartVar a, PartVar b) =>
            new()
            {
                SumSquareError = a.SumSquareError + b.SumSquareError,
                SumError = a.SumError + b.SumError,
                Log2Count = a.Log2Count + 1,
            };
    }

    // VPVariance: the whole block, its two horizontal halves and its two vertical halves.
    private struct PartVariances
    {
        internal PartVar None;
        internal PartVar Horz0;
        internal PartVar Horz1;
        internal PartVar Vert0;
        internal PartVar Vert1;

        // fill_variance_tree over the none variances of four children in raster order.
        internal static PartVariances Of(PartVar a, PartVar b, PartVar c, PartVar d)
        {
            var v = new PartVariances
            {
                Horz0 = PartVar.Sum(a, b),
                Horz1 = PartVar.Sum(c, d),
                Vert0 = PartVar.Sum(a, c),
                Vert1 = PartVar.Sum(b, d),
            };
            v.None = PartVar.Sum(v.Vert0, v.Vert1);
            return v;
        }
    }

    // Chooses the partition of the superblock at (miRow, miCol) and writes each block's size at its top-left unit of
    // grid (miRows x miCols, row-major). source is the luma plane extended to the coded size, frameArea the frame's
    // width times height, qindex the superblock's and subX and subY the chroma planes' subsampling.
    internal static void Choose(
        ReadOnlySpan<ushort> source,
        int stride,
        int miRow,
        int miCol,
        int miRows,
        int miCols,
        int frameArea,
        int qindex,
        int bitDepth,
        int subX,
        int subY,
        SpeedFeatures sf,
        byte[] grid
    )
    {
        Span<long> thresholds = stackalloc long[5];
        KeyFrameThresholds(thresholds, Quantizer.AcStep(qindex, bitDepth), sf, frameArea);

        // xd->mb_to_right_edge and mb_to_bottom_edge shorten the averaged area at the frame's edge.
        int pixelsWide = 64 + Math.Min(0, (miCols - 16 - miCol) * 4);
        int pixelsHigh = 64 + Math.Min(0, (miRows - 16 - miRow) * 4);
        int origin = miRow * 4 * stride + miCol * 4;

        // The 4x4 averages less 128, 16 by 16 over the superblock, then the 8x8, 16x16 and 32x32 trees.
        Span<PartVar> leaves = stackalloc PartVar[256];
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                int sum = 0;
                if (x * 4 < pixelsWide && y * 4 < pixelsHigh)
                    sum = Average4x4(source[(origin + y * 4 * stride + x * 4)..], stride) - 128;
                leaves[y * 16 + x] = new PartVar { SumSquareError = (uint)(sum * sum), SumError = sum };
            }
        }

        var v8 = new PartVariances[64];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                int i = y * 2 * 16 + x * 2;
                v8[y * 8 + x] = PartVariances.Of(leaves[i], leaves[i + 1], leaves[i + 16], leaves[i + 17]);
            }
        }

        var v16 = new PartVariances[16];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
                v16[y * 4 + x] = Children(v8, 8, x, y);
        }

        var v32 = new PartVariances[4];
        for (int i = 0; i < 4; i++)
            v32[i] = Children(v16, 4, i & 1, i >> 1);

        // force_split: [0] the 64x64 block, [1 + i] the 32x32 blocks, [5 + i * 4 + j] the 16x16 blocks.
        var forceSplit = new PartEval[21];
        for (int lvl1 = 0; lvl1 < 4; lvl1++)
        {
            for (int lvl2 = 0; lvl2 < 4; lvl2++)
            {
                int x16 = (lvl1 & 1) * 2 + (lvl2 & 1);
                int y16 = (lvl1 >> 1) * 2 + (lvl2 >> 1);
                if (v16[y16 * 4 + x16].None.Variance > thresholds[3])
                {
                    forceSplit[5 + lvl1 * 4 + lvl2] = sf.VbpPrune16x16SplitUsingMinMaxSubBlkVar
                        ? SubBlockEval(v8, x16, y16, thresholds[3])
                        : PartEval.OnlySplit;
                    forceSplit[1 + lvl1] = PartEval.OnlySplit;
                    forceSplit[0] = PartEval.OnlySplit;
                }
            }

            if (forceSplit[1 + lvl1] == PartEval.All && v32[lvl1].None.Variance > thresholds[2])
            {
                forceSplit[1 + lvl1] = PartEval.OnlySplit;
                forceSplit[0] = PartEval.OnlySplit;
            }
        }

        var walk = new Walk(grid, miRows, miCols, subX, subY);
        PartVariances v64 = Children(v32, 2, 0, 0);
        if (walk.Set(v64, BlockSize.Block64x64, miRow, miCol, thresholds[1], BlockSize.Block16x16, PartEval.OnlySplit))
            return;
        for (int lvl1 = 0; lvl1 < 4; lvl1++)
        {
            int r32 = miRow + (lvl1 >> 1) * 8;
            int c32 = miCol + (lvl1 & 1) * 8;
            if (walk.Set(v32[lvl1], BlockSize.Block32x32, r32, c32, thresholds[2], BlockSize.Block16x16, forceSplit[1 + lvl1]))
                continue;
            for (int lvl2 = 0; lvl2 < 4; lvl2++)
            {
                int x16 = (lvl1 & 1) * 2 + (lvl2 & 1);
                int y16 = (lvl1 >> 1) * 2 + (lvl2 >> 1);
                int r16 = miRow + y16 * 4;
                int c16 = miCol + x16 * 4;
                PartEval eval = forceSplit[5 + lvl1 * 4 + lvl2];
                if (walk.Set(v16[y16 * 4 + x16], BlockSize.Block16x16, r16, c16, thresholds[3], BlockSize.Block8x8, eval))
                    continue;
                for (int lvl3 = 0; lvl3 < 4; lvl3++)
                    walk.SetBlockSize(r16 + (lvl3 >> 1) * 2, c16 + (lvl3 & 1) * 2, BlockSize.Block8x8);
            }
        }
    }

    // set_vbp_thresholds for a key frame: set_vbp_thresholds_key_frame from 120 times the AC step.
    private static void KeyFrameThresholds(Span<long> thresholds, int acStep, SpeedFeatures sf, int frameArea)
    {
        long thresholdBase = 120L * acStep;
        if (sf.ForceLargePartitionBlocksIntra)
            thresholdBase <<= sf.VarPartSplitThresholdShift - 7;
        thresholds[0] = thresholdBase;
        thresholds[1] = thresholdBase;
        if (frameArea < Resolution720P)
        {
            thresholds[2] = thresholdBase / 3;
            thresholds[3] = thresholdBase >> 1;
        }
        else
        {
            int shift = sf.ForceLargePartitionBlocksIntra ? 1 : 2;
            thresholds[2] = thresholdBase >> shift;
            thresholds[3] = thresholdBase >> shift;
        }

        thresholds[4] = thresholdBase << 2;
    }

    // aom_avg_4x4.
    private static int Average4x4(ReadOnlySpan<ushort> source, int stride)
    {
        int sum = 0;
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
                sum += source[y * stride + x];
        }

        return (sum + 8) >> 4;
    }

    private static PartVariances Children(PartVariances[] level, int side, int x, int y)
    {
        int i = y * 2 * side + x * 2;
        return PartVariances.Of(level[i].None, level[i + 1].None, level[i + side].None, level[i + side + 1].None);
    }

    // get_part_eval_based_on_sub_blk_var: only SPLIT where the 8x8 variances of the 16x16 block spread widely,
    // otherwise only NONE.
    private static PartEval SubBlockEval(PartVariances[] v8, int x16, int y16, long threshold16)
    {
        int max = 0;
        int min = int.MaxValue;
        for (int i = 0; i < 4; i++)
        {
            int variance = v8[(y16 * 2 + (i >> 1)) * 8 + x16 * 2 + (i & 1)].None.Variance;
            max = Math.Max(variance, max);
            min = Math.Min(variance, min);
        }

        return max - min > threshold16 << 2 ? PartEval.OnlySplit : PartEval.OnlyNone;
    }

    // set_vt_partitioning for a frame of one tile ending at the frame's edge, in a 64x64 superblock sequence.
    private readonly struct Walk(byte[] grid, int miRows, int miCols, int subX, int subY)
    {
        internal void SetBlockSize(int r, int c, BlockSize size)
        {
            if (miCols > c && miRows > r)
                grid[r * miCols + c] = (byte)(size + 1);
        }

        internal bool Set(in PartVariances vt, BlockSize size, int r, int c, long threshold, BlockSize minimum, PartEval force)
        {
            int side = BlockSizes.MiWidth(size);
            // On the right and bottom edge half the block need fit, as the frame is extended to the superblock.
            int widthCheck = side / 2 + 1;
            int heightCheck = side / 2 + 1;
            int vertWidthCheck = side / 4 + 1;
            int horzHeightCheck = side / 4 + 1;
            bool fits = c + widthCheck <= miCols && r + heightCheck <= miRows;
            if (fits && force == PartEval.OnlyNone)
            {
                SetBlockSize(r, c, size);
                return true;
            }

            if (force == PartEval.OnlySplit)
                return false;
            int variance = vt.None.Variance;
            if (size == minimum)
            {
                if (fits && variance < threshold)
                {
                    SetBlockSize(r, c, size);
                    return true;
                }

                return false;
            }

            if (size > BlockSize.Block32x32 || variance > threshold << 4)
                return false;
            if (fits && variance < threshold)
            {
                SetBlockSize(r, c, size);
                return true;
            }

            if (r + heightCheck <= miRows && c + vertWidthCheck <= miCols)
            {
                BlockSize subsize = BlockSizes.FromSides(BlockSizes.Width(size) / 2, BlockSizes.Height(size));
                if (vt.Vert0.Variance < threshold && vt.Vert1.Variance < threshold && HasChromaBlock(subsize))
                {
                    SetBlockSize(r, c, subsize);
                    SetBlockSize(r, c + side / 2, subsize);
                    return true;
                }
            }

            if (c + widthCheck <= miCols && r + horzHeightCheck <= miRows)
            {
                BlockSize subsize = BlockSizes.FromSides(BlockSizes.Width(size), BlockSizes.Height(size) / 2);
                if (vt.Horz0.Variance < threshold && vt.Horz1.Variance < threshold && HasChromaBlock(subsize))
                {
                    SetBlockSize(r, c, subsize);
                    SetBlockSize(r + side / 2, c, subsize);
                    return true;
                }
            }

            return false;
        }

        // AV1 forbids a partition whose blocks have no chroma block (get_plane_residual_size is BLOCK_INVALID): the
        // vertical halves in 4:2:2, whose chroma would be a quarter as wide as high.
        private bool HasChromaBlock(BlockSize size) => BlockSizes.PlaneSize(size, subX, subY) is not null;
    }
}
