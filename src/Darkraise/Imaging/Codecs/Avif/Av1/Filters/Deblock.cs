// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/av1_loopfilter.c, aom_dsp/loopfilter.c, av1/common/thread_common.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Filters;

// The frame header's loop filter parameters: loop_filter_level[0] (vertical luma edges), [1] (horizontal luma edges),
// the U and V levels and the sharpness. The deltas stay enabled at their defaults (ref_deltas[INTRA_FRAME] 1).
internal readonly record struct LoopFilterLevels(int Luma0, int Luma1, int U, int V, int Sharpness)
{
    internal bool FiltersLuma => Luma0 != 0 || Luma1 != 0;
}

// The block size and luma transform size of every 4x4 unit of the frame (the mi grid's fields deblocking reads).
internal sealed class DeblockGrid(int miRows, int miCols)
{
    private readonly BlockSize[] _sizes = AllocationHook.Allocate<BlockSize>((long)miRows * miCols);
    private readonly TxSize[] _txSizes = AllocationHook.Allocate<TxSize>((long)miRows * miCols);

    internal int MiRows => miRows;

    internal int MiCols => miCols;

    internal void Record(int r, int c, BlockSize size, TxSize txSize)
    {
        int rows = Math.Min(BlockSizes.MiHeight(size), miRows - r);
        int cols = Math.Min(BlockSizes.MiWidth(size), miCols - c);
        for (int y = r; y < r + rows; y++)
        {
            _sizes.AsSpan(y * miCols + c, cols).Fill(size);
            _txSizes.AsSpan(y * miCols + c, cols).Fill(txSize);
        }
    }

    internal BlockSize Size(int r, int c) => _sizes[r * miCols + c];

    internal TxSize TxSize(int r, int c) => _txSizes[r * miCols + c];
}

// The deblocking filter of a key frame (av1_loop_filter_frame on one thread): superblock row by superblock row, each
// plane's vertical edges and then its horizontal edges. Every block is intra, so none counts as skipped and every
// transform edge is filtered at the plane's one intra level.
internal static class Deblock
{
    private const int MaxLoopFilter = 63;
    private const int SuperblockMi = 16;

    // A test seam: called with each superblock row's index before the row is filtered and the token checked.
    [ThreadStatic]
    internal static Action<int>? RowHook;

    private static ReadOnlySpan<byte> LumaFilterLength => [4, 8, 14, 14, 14];

    // update_sharpness and av1_loop_filter_init: mblim, lim and hev_thr of a level.
    internal static (int Mblim, int Lim, int HevThr) Limits(int level, int sharpness)
    {
        int lim = level >> ((sharpness > 0 ? 1 : 0) + (sharpness > 4 ? 1 : 0));
        if (sharpness > 0 && lim > 9 - sharpness)
            lim = 9 - sharpness;
        if (lim < 1)
            lim = 1;
        return (2 * (level + 2) + lim, lim, level >> 4);
    }

    // av1_loop_filter_frame_init with mode_ref_delta_enabled: an intra block's level for one plane and edge direction
    // (0 vertical, 1 horizontal), or 0 where the plane is not filtered.
    internal static int IntraLevel(in LoopFilterLevels levels, int plane, int direction)
    {
        if (!levels.FiltersLuma)
            return 0;
        int level = plane switch
        {
            0 => direction == 0 ? levels.Luma0 : levels.Luma1,
            1 => levels.U,
            _ => levels.V,
        };
        if (plane > 0 && level == 0)
            return 0;
        return Math.Clamp(level + (1 << (level >> 5)), 0, MaxLoopFilter);
    }

    // Filters the reconstruction planes in place. widths and heights are the planes' sizes before mi padding.
    internal static void Apply(
        Av1Plane[] planes,
        ReadOnlySpan<int> widths,
        ReadOnlySpan<int> heights,
        DeblockGrid grid,
        in LoopFilterLevels levels,
        int subX,
        int subY,
        CancellationToken cancellationToken
    )
    {
        if (!levels.FiltersLuma)
            return;
        int row = 0;
        for (int miRow = 0; miRow < grid.MiRows; miRow += SuperblockMi)
        {
            RowHook?.Invoke(row++);
            cancellationToken.ThrowIfCancellationRequested();
            for (int p = 0; p < planes.Length; p++)
            {
                int sx = p == 0 ? 0 : subX;
                int sy = p == 0 ? 0 : subY;
                var plane = new PlaneEdges(planes[p], widths[p], heights[p], grid, p, sx, sy);
                for (int direction = 0; direction < 2; direction++)
                {
                    int level = IntraLevel(levels, p, direction);
                    if (level == 0)
                        continue;
                    (int mblim, int lim, int hevThr) = Limits(level, levels.Sharpness);
                    for (int miCol = 0; miCol < grid.MiCols; miCol += SuperblockMi)
                    {
                        if (direction == 0)
                            plane.Vertical(miRow, miCol, mblim, lim, hevThr);
                        else
                            plane.Horizontal(miRow, miCol, mblim, lim, hevThr);
                    }
                }
            }
        }
    }

    // One plane's edges (av1_filter_block_plane_vert/horz and set_lpf_parameters).
    private readonly ref struct PlaneEdges(Av1Plane plane, int width, int height, DeblockGrid grid, int index, int subX, int subY)
    {
        private readonly int _planeMiRows = (grid.MiRows + subY) >> subY;
        private readonly int _planeMiCols = (grid.MiCols + subX) >> subX;

        // Lines of different 4-row units never meet across a vertical edge, so two units are walked together: an edge
        // both have at one column with one length is filtered over their 8 lines at once (the _dual filters), and each
        // unit's edges keep their left-to-right order.
        internal void Vertical(int miRow, int miCol, int mblim, int lim, int hevThr)
        {
            int yRange = Math.Min(_planeMiRows - (miRow >> subY), SuperblockMi >> subY);
            int xRange = Math.Min(_planeMiCols - (miCol >> subX), SuperblockMi >> subX);
            int stride = plane.Width;
            Span<int> first = stackalloc int[2 * SuperblockMi];
            Span<int> second = stackalloc int[2 * SuperblockMi];
            for (int y = 0; y < yRange; y += 2)
            {
                int currY = ((miRow * 4) >> subY) + y * 4;
                int a = RowEdges(miCol, currY, xRange, first);
                int b = y + 1 < yRange ? RowEdges(miCol, currY + 4, xRange, second) : 0;
                Walk(first[..(2 * a)], second[..(2 * b)], currY * stride, 4 * stride, 1, 1, mblim, lim, hevThr);
            }
        }

        // Columns of different 4-column units never meet across a horizontal edge: as Vertical, two units at once.
        internal void Horizontal(int miRow, int miCol, int mblim, int lim, int hevThr)
        {
            int yRange = Math.Min(_planeMiRows - (miRow >> subY), SuperblockMi >> subY);
            int xRange = Math.Min(_planeMiCols - (miCol >> subX), SuperblockMi >> subX);
            int stride = plane.Width;
            Span<int> first = stackalloc int[2 * SuperblockMi];
            Span<int> second = stackalloc int[2 * SuperblockMi];
            for (int x = 0; x < xRange; x += 2)
            {
                int currX = ((miCol * 4) >> subX) + x * 4;
                int a = ColumnEdges(miRow, currX, yRange, first);
                int b = x + 1 < xRange ? ColumnEdges(miRow, currX + 4, yRange, second) : 0;
                Walk(first[..(2 * a)], second[..(2 * b)], currX, 4, stride, stride, mblim, lim, hevThr);
            }
        }

        // The (column, length) pairs of the vertical edges in the 4-row unit at currY, left to right.
        private int RowEdges(int miCol, int currY, int xRange, Span<int> edges)
        {
            int count = 0;
            for (int x = 0; x < xRange; )
            {
                int currX = ((miCol * 4) >> subX) + x * 4;
                (TxSize txSize, int length) = Parameters(currX, currY, vertical: true);
                if (length != 0)
                {
                    edges[2 * count] = currX;
                    edges[2 * count++ + 1] = length;
                }
                x += TxSizes.Width(txSize) >> 2;
            }
            return count;
        }

        // The (row, length) pairs of the horizontal edges in the 4-column unit at currX, top to bottom.
        private int ColumnEdges(int miRow, int currX, int yRange, Span<int> edges)
        {
            int count = 0;
            for (int y = 0; y < yRange; )
            {
                int currY = ((miRow * 4) >> subY) + y * 4;
                (TxSize txSize, int length) = Parameters(currX, currY, vertical: false);
                if (length != 0)
                {
                    edges[2 * count] = currY;
                    edges[2 * count++ + 1] = length;
                }
                y += TxSizes.Height(txSize) >> 2;
            }
            return count;
        }

        // Filters two units' edges (coordinate, length pairs) in their own order. start is the first unit's sample
        // offset without the edge coordinate, next the step to the second unit, scale the edge coordinate's step.
        private void Walk(
            ReadOnlySpan<int> first,
            ReadOnlySpan<int> second,
            int start,
            int next,
            int scale,
            int across,
            int mblim,
            int lim,
            int hevThr
        )
        {
            int along = across == 1 ? plane.Width : 1;
            int i = 0;
            int j = 0;
            while (i < first.Length || j < second.Length)
            {
                if (i < first.Length && j < second.Length && first[i] == second[j] && first[i + 1] == second[j + 1])
                {
                    LoopFilterSimd.Filter(
                        plane.Samples,
                        start + first[i] * scale,
                        across,
                        along,
                        8,
                        first[i + 1],
                        mblim,
                        lim,
                        hevThr,
                        plane.BitDepth
                    );
                    i += 2;
                    j += 2;
                }
                else if (j >= second.Length || (i < first.Length && first[i] <= second[j]))
                {
                    LoopFilterSimd.Filter(
                        plane.Samples,
                        start + first[i] * scale,
                        across,
                        along,
                        4,
                        first[i + 1],
                        mblim,
                        lim,
                        hevThr,
                        plane.BitDepth
                    );
                    i += 2;
                }
                else
                {
                    LoopFilterSimd.Filter(
                        plane.Samples,
                        start + next + second[j] * scale,
                        across,
                        along,
                        4,
                        second[j + 1],
                        mblim,
                        lim,
                        hevThr,
                        plane.BitDepth
                    );
                    j += 2;
                }
            }
        }

        // set_lpf_parameters: the transform size at (x, y) and the filter length of the edge there (0: none).
        private (TxSize TxSize, int Length) Parameters(int x, int y, bool vertical)
        {
            if (x >= width || y >= height)
                return (Transform.TxSize.Tx4x4, 0);

            // A subsampled plane reads the bottom-right mi of its co-located luma (the chroma reference block).
            int miRow = subY | ((y << subY) >> 2);
            int miCol = subX | ((x << subX) >> 2);
            TxSize ts = TxSizeAt(miRow, miCol);
            int coord = vertical ? x : y;
            int side = vertical ? TxSizes.Width(ts) : TxSizes.Height(ts);
            if ((coord & (side - 1)) != 0 || coord == 0)
                return (ts, 0);

            TxSize previous = vertical ? TxSizeAt(miRow, miCol - (1 << subX)) : TxSizeAt(miRow - (1 << subY), miCol);
            int dim = vertical
                ? Math.Min(Log2Units(TxSizes.Width(ts)), Log2Units(TxSizes.Width(previous)))
                : Math.Min(Log2Units(TxSizes.Height(ts)), Log2Units(TxSizes.Height(previous)));
            int length =
                index == 0 ? LumaFilterLength[dim]
                : dim == 0 ? 4
                : 6;
            return (ts, length);
        }

        // get_transform_size for an intra block of a lossy frame.
        private TxSize TxSizeAt(int miRow, int miCol) =>
            index == 0 ? grid.TxSize(miRow, miCol) : ModeInfoWriter.ChromaTxSize(grid.Size(miRow, miCol), subX, subY);

        private static int Log2Units(int side) => System.Numerics.BitOperations.Log2((uint)side >> 2);
    }

    // aom_highbd_lpf_{vertical,horizontal}_{4,6,8,14} over the 4 lines of an edge: position is q0 of the first line,
    // across steps from p0 to q0, along steps to the next line.
    internal static void Filter(
        ushort[] s,
        int position,
        int across,
        int along,
        int length,
        int mblim,
        int lim,
        int hevThr,
        int bitDepth
    ) => LoopFilterSimd.Filter(s, position, across, along, 4, length, mblim, lim, hevThr, bitDepth);
}
