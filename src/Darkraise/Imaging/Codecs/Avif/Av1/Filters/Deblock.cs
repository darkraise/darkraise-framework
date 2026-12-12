// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/av1_loopfilter.c, aom_dsp/loopfilter.c, av1/common/thread_common.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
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

        internal void Vertical(int miRow, int miCol, int mblim, int lim, int hevThr)
        {
            int yRange = Math.Min(_planeMiRows - (miRow >> subY), SuperblockMi >> subY);
            int xRange = Math.Min(_planeMiCols - (miCol >> subX), SuperblockMi >> subX);
            int stride = plane.Width;
            for (int y = 0; y < yRange; y++)
            {
                int currY = ((miRow * 4) >> subY) + y * 4;
                for (int x = 0; x < xRange; )
                {
                    int currX = ((miCol * 4) >> subX) + x * 4;
                    (TxSize txSize, int length) = Parameters(currX, currY, vertical: true);
                    if (length != 0)
                        Filter(plane.Samples, currY * stride + currX, 1, stride, length, mblim, lim, hevThr, plane.BitDepth);
                    x += TxSizes.Width(txSize) >> 2;
                }
            }
        }

        internal void Horizontal(int miRow, int miCol, int mblim, int lim, int hevThr)
        {
            int yRange = Math.Min(_planeMiRows - (miRow >> subY), SuperblockMi >> subY);
            int xRange = Math.Min(_planeMiCols - (miCol >> subX), SuperblockMi >> subX);
            int stride = plane.Width;
            for (int x = 0; x < xRange; x++)
            {
                int currX = ((miCol * 4) >> subX) + x * 4;
                for (int y = 0; y < yRange; )
                {
                    int currY = ((miRow * 4) >> subY) + y * 4;
                    (TxSize txSize, int length) = Parameters(currX, currY, vertical: false);
                    if (length != 0)
                        Filter(plane.Samples, currY * stride + currX, stride, 1, length, mblim, lim, hevThr, plane.BitDepth);
                    y += TxSizes.Height(txSize) >> 2;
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

    // aom_highbd_lpf_{vertical,horizontal}_{4,6,8,14}_c (equal to the 8-bit filters at depth 8) over the 4 lines of an
    // edge: position is q0 of the first line, across steps from p0 to q0, along steps to the next line.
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
    )
    {
        int shift = bitDepth - 8;
        int limit = lim << shift;
        int blimit = mblim << shift;
        int thresh = hevThr << shift;
        int flatThresh = 1 << shift;
        for (int i = 0; i < 4; i++, position += along)
        {
            int p0 = s[position - across];
            int p1 = s[position - 2 * across];
            int q0 = s[position];
            int q1 = s[position + across];
            switch (length)
            {
                case 4:
                {
                    bool mask = Within(limit, p1, p0) && Within(limit, q1, q0) && EdgeWithin(blimit, p1, p0, q0, q1);
                    Filter4(s, position, across, mask, thresh, bitDepth);
                    break;
                }
                case 6:
                {
                    int p2 = s[position - 3 * across];
                    int q2 = s[position + 2 * across];
                    bool mask =
                        Within(limit, p2, p1)
                        && Within(limit, p1, p0)
                        && Within(limit, q1, q0)
                        && Within(limit, q2, q1)
                        && EdgeWithin(blimit, p1, p0, q0, q1);
                    bool flat =
                        Within(flatThresh, p1, p0)
                        && Within(flatThresh, q1, q0)
                        && Within(flatThresh, p2, p0)
                        && Within(flatThresh, q2, q0);
                    if (flat && mask)
                    {
                        s[position - 2 * across] = Round(p2 * 3 + p1 * 2 + p0 * 2 + q0, 3);
                        s[position - across] = Round(p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1, 3);
                        s[position] = Round(p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2, 3);
                        s[position + across] = Round(p0 + q0 * 2 + q1 * 2 + q2 * 3, 3);
                    }
                    else
                    {
                        Filter4(s, position, across, mask, thresh, bitDepth);
                    }

                    break;
                }
                default:
                {
                    int p2 = s[position - 3 * across];
                    int p3 = s[position - 4 * across];
                    int q2 = s[position + 2 * across];
                    int q3 = s[position + 3 * across];
                    bool mask =
                        Within(limit, p3, p2)
                        && Within(limit, p2, p1)
                        && Within(limit, p1, p0)
                        && Within(limit, q1, q0)
                        && Within(limit, q2, q1)
                        && Within(limit, q3, q2)
                        && EdgeWithin(blimit, p1, p0, q0, q1);
                    bool flat =
                        Within(flatThresh, p1, p0)
                        && Within(flatThresh, q1, q0)
                        && Within(flatThresh, p2, p0)
                        && Within(flatThresh, q2, q0)
                        && Within(flatThresh, p3, p0)
                        && Within(flatThresh, q3, q0);
                    bool flat2 =
                        length == 14
                        && Within(flatThresh, s[position - 7 * across], p0)
                        && Within(flatThresh, s[position + 6 * across], q0)
                        && Within(flatThresh, s[position - 6 * across], p0)
                        && Within(flatThresh, s[position + 5 * across], q0)
                        && Within(flatThresh, s[position - 5 * across], p0)
                        && Within(flatThresh, s[position + 4 * across], q0);
                    if (flat2 && flat && mask)
                        Filter14(s, position, across);
                    else if (flat && mask)
                        Filter8(s, position, across, p3, p2, p1, p0, q0, q1, q2, q3);
                    else
                        Filter4(s, position, across, mask, thresh, bitDepth);
                    break;
                }
            }
        }
    }

    private static bool Within(int limit, int a, int b) => Math.Abs(a - b) <= limit;

    private static bool EdgeWithin(int blimit, int p1, int p0, int q0, int q1) =>
        Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 <= blimit;

    private static ushort Round(int value, int bits) => (ushort)((value + (1 << (bits - 1))) >> bits);

    // signed_char_clamp_high.
    private static int SignedClamp(int value, int bitDepth)
    {
        int half = 128 << (bitDepth - 8);
        return Math.Clamp(value, -half, half - 1);
    }

    // highbd_filter4: the 4-tap filter, also the fallback of the longer ones.
    private static void Filter4(ushort[] s, int position, int across, bool mask, int thresh, int bitDepth)
    {
        int offset = 0x80 << (bitDepth - 8);
        int ps1 = s[position - 2 * across] - offset;
        int ps0 = s[position - across] - offset;
        int qs0 = s[position] - offset;
        int qs1 = s[position + across] - offset;
        bool hev = Math.Abs(ps1 - ps0) > thresh || Math.Abs(qs1 - qs0) > thresh;
        int filter = hev ? SignedClamp(ps1 - qs1, bitDepth) : 0;
        filter = mask ? SignedClamp(filter + 3 * (qs0 - ps0), bitDepth) : 0;
        int filter1 = SignedClamp(filter + 4, bitDepth) >> 3;
        int filter2 = SignedClamp(filter + 3, bitDepth) >> 3;
        s[position] = (ushort)(SignedClamp(qs0 - filter1, bitDepth) + offset);
        s[position - across] = (ushort)(SignedClamp(ps0 + filter2, bitDepth) + offset);
        filter = hev ? 0 : (filter1 + 1) >> 1;
        s[position + across] = (ushort)(SignedClamp(qs1 - filter, bitDepth) + offset);
        s[position - 2 * across] = (ushort)(SignedClamp(ps1 + filter, bitDepth) + offset);
    }

    private static void Filter8(
        ushort[] s,
        int position,
        int across,
        int p3,
        int p2,
        int p1,
        int p0,
        int q0,
        int q1,
        int q2,
        int q3
    )
    {
        s[position - 3 * across] = Round(p3 + p3 + p3 + 2 * p2 + p1 + p0 + q0, 3);
        s[position - 2 * across] = Round(p3 + p3 + p2 + 2 * p1 + p0 + q0 + q1, 3);
        s[position - across] = Round(p3 + p2 + p1 + 2 * p0 + q0 + q1 + q2, 3);
        s[position] = Round(p2 + p1 + p0 + 2 * q0 + q1 + q2 + q3, 3);
        s[position + across] = Round(p1 + p0 + q0 + 2 * q1 + q2 + q3 + q3, 3);
        s[position + 2 * across] = Round(p0 + q0 + q1 + 2 * q2 + q3 + q3 + q3, 3);
    }

    private static void Filter14(ushort[] s, int position, int across)
    {
        int p6 = s[position - 7 * across];
        int p5 = s[position - 6 * across];
        int p4 = s[position - 5 * across];
        int p3 = s[position - 4 * across];
        int p2 = s[position - 3 * across];
        int p1 = s[position - 2 * across];
        int p0 = s[position - across];
        int q0 = s[position];
        int q1 = s[position + across];
        int q2 = s[position + 2 * across];
        int q3 = s[position + 3 * across];
        int q4 = s[position + 4 * across];
        int q5 = s[position + 5 * across];
        int q6 = s[position + 6 * across];
        s[position - 6 * across] = Round(p6 * 7 + p5 * 2 + p4 * 2 + p3 + p2 + p1 + p0 + q0, 4);
        s[position - 5 * across] = Round(p6 * 5 + p5 * 2 + p4 * 2 + p3 * 2 + p2 + p1 + p0 + q0 + q1, 4);
        s[position - 4 * across] = Round(p6 * 4 + p5 + p4 * 2 + p3 * 2 + p2 * 2 + p1 + p0 + q0 + q1 + q2, 4);
        s[position - 3 * across] = Round(p6 * 3 + p5 + p4 + p3 * 2 + p2 * 2 + p1 * 2 + p0 + q0 + q1 + q2 + q3, 4);
        s[position - 2 * across] = Round(p6 * 2 + p5 + p4 + p3 + p2 * 2 + p1 * 2 + p0 * 2 + q0 + q1 + q2 + q3 + q4, 4);
        s[position - across] = Round(p6 + p5 + p4 + p3 + p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1 + q2 + q3 + q4 + q5, 4);
        s[position] = Round(p5 + p4 + p3 + p2 + p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2 + q3 + q4 + q5 + q6, 4);
        s[position + across] = Round(p4 + p3 + p2 + p1 + p0 + q0 * 2 + q1 * 2 + q2 * 2 + q3 + q4 + q5 + q6 * 2, 4);
        s[position + 2 * across] = Round(p3 + p2 + p1 + p0 + q0 + q1 * 2 + q2 * 2 + q3 * 2 + q4 + q5 + q6 * 3, 4);
        s[position + 3 * across] = Round(p2 + p1 + p0 + q0 + q1 + q2 * 2 + q3 * 2 + q4 * 2 + q5 + q6 * 4, 4);
        s[position + 4 * across] = Round(p1 + p0 + q0 + q1 + q2 + q3 * 2 + q4 * 2 + q5 * 2 + q6 * 5, 4);
        s[position + 5 * across] = Round(p0 + q0 + q1 + q2 + q3 + q4 * 2 + q5 * 2 + q6 * 7, 4);
    }
}
