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
// the U and V levels and the sharpness. Without block levels the deltas stay enabled at their defaults
// (ref_deltas[INTRA_FRAME] 1).
internal readonly record struct LoopFilterLevels(int Luma0, int Luma1, int U, int V, int Sharpness)
{
    internal bool FiltersLuma => Luma0 != 0 || Luma1 != 0;

    // mode_ref_delta_enabled 0: no block's level differs from the frame's.
    internal bool HasNoDeltas { get; init; }
}

// The block size and luma transform size of every 4x4 unit of the frame (the mi grid's fields deblocking reads). A
// grid made with blockLevels also keeps each unit's six filter levels (av1_get_filter_level by plane and direction)
// and whether its segment is lossless; without them every block takes the plane's one intra level.
internal sealed class DeblockGrid
{
    private const int LevelsPerUnit = 6;

    private readonly int _miRows;
    private readonly int _miCols;
    private readonly BlockSize[] _sizes;
    private readonly TxSize[] _txSizes;
    private readonly byte[]? _levels;
    private readonly bool[]? _lossless;
    private readonly bool[]? _isWhole;

    internal DeblockGrid(int miRows, int miCols, bool blockLevels = false)
    {
        _miRows = miRows;
        _miCols = miCols;
        long units = (long)miRows * miCols;
        _sizes = AllocationHook.Allocate<BlockSize>(units);
        _txSizes = AllocationHook.Allocate<TxSize>(units);
        if (blockLevels)
        {
            _levels = AllocationHook.Allocate<byte>(units * LevelsPerUnit);
            _lossless = AllocationHook.Allocate<bool>(units);
            _isWhole = AllocationHook.Allocate<bool>(units);
        }
    }

    internal int MiRows => _miRows;

    internal int MiCols => _miCols;

    internal bool HasBlockLevels => _levels is not null;

    internal void Record(int r, int c, BlockSize size, TxSize txSize) => Record(r, c, size, txSize, false, false, default);

    // The luma transform of one unit of a block recorded before, where they differ.
    internal void Record(int r, int c, TxSize txSize)
    {
        if (r < _miRows && c < _miCols)
            _txSizes[r * _miCols + c] = txSize;
    }

    // levels holds the block's six levels, plane * 2 + direction (0 vertical edges, 1 horizontal). isWhole says that
    // nothing was added to its prediction from another frame, so that it has no edges inside.
    internal void Record(int r, int c, BlockSize size, TxSize txSize, bool lossless, bool isWhole, ReadOnlySpan<byte> levels)
    {
        int rows = Math.Min(BlockSizes.MiHeight(size), _miRows - r);
        int cols = Math.Min(BlockSizes.MiWidth(size), _miCols - c);
        for (int y = r; y < r + rows; y++)
        {
            int at = y * _miCols + c;
            _sizes.AsSpan(at, cols).Fill(size);
            _txSizes.AsSpan(at, cols).Fill(txSize);
            if (_levels is null)
                continue;
            _lossless.AsSpan(at, cols).Fill(lossless);
            _isWhole.AsSpan(at, cols).Fill(isWhole);
            for (int x = 0; x < cols; x++)
                levels.CopyTo(_levels.AsSpan((at + x) * LevelsPerUnit, LevelsPerUnit));
        }
    }

    internal BlockSize Size(int r, int c) => _sizes[r * _miCols + c];

    internal TxSize TxSize(int r, int c) => _txSizes[r * _miCols + c];

    internal bool Lossless(int r, int c) => _lossless is not null && _lossless[r * _miCols + c];

    internal bool IsWhole(int r, int c) => _isWhole is not null && _isWhole[r * _miCols + c];

    internal int Level(int r, int c, int plane, int direction) =>
        _levels![(r * _miCols + c) * LevelsPerUnit + plane * 2 + direction];
}

// The deblocking filter of a frame (av1_loop_filter_frame): on one thread superblock row by superblock row, each plane's
// vertical edges and then its horizontal edges; on several, all vertical edges and then all horizontal ones. Every
// transform edge is filtered, but those inside blocks that only move, at the level of the block on its right or below,
// else of the block before it (set_lpf_parameters). The grid's block levels give those levels; a grid without them gives
// each plane and direction its one intra level.
internal static class Deblock
{
    private const int MaxLoopFilter = 63;
    private const int SuperblockMi = 16;

    // SEG_LVL_ALT_LF_Y_V, the first of the four loop filter segment features.
    private const int AltLfFeature = 1;

    // A test seam: called with each superblock row's index before the row is filtered and the token checked.
    [ThreadStatic]
    internal static Action<int>? RowHook;

    private static ReadOnlySpan<byte> LumaFilterLength => [4, 8, 14, 14, 14];

    // delta_lf_id_lut and seg_lvl_lf_lut (less SEG_LVL_ALT_LF_Y_V) by plane * 2 + direction.
    private static ReadOnlySpan<byte> DeltaLfIndex => [0, 1, 2, 2, 3, 3];

    private static ReadOnlySpan<byte> SegmentFeature => [0, 1, 2, 2, 3, 3];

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
        return levels.HasNoDeltas ? level : Math.Clamp(level + (1 << (level >> 5)), 0, MaxLoopFilter);
    }

    // av1_get_filter_level for a block of segment segmentId with the frame's delta_lf values deltaLfFromBase and deltaLf
    // (the four delta_lf_multi values): the frame's level plus the block's delta (delta_lf_present), its segment's
    // ALT_LF feature, and the deltas of its reference and, from another frame, its mode (mode_ref_delta_enabled), each
    // clamped to 0 to 63.
    internal static int FilterLevel(
        FrameHeader header,
        int segmentId,
        int deltaLfFromBase,
        ReadOnlySpan<int> deltaLf,
        int plane,
        int direction,
        int reference = 0,
        bool isGlobal = false
    )
    {
        int index = plane * 2 + direction;
        int level = header.LoopFilterLevel[plane == 0 ? direction : plane + 1];
        if (header.DeltaLfPresent)
            level = Math.Clamp(level + (header.DeltaLfMulti ? deltaLf[DeltaLfIndex[index]] : deltaLfFromBase), 0, MaxLoopFilter);
        int feature = AltLfFeature + SegmentFeature[index];
        if (header.SegmentationEnabled && header.FeatureEnabled[segmentId, feature])
            level = Math.Clamp(level + header.FeatureData[segmentId, feature], 0, MaxLoopFilter);
        if (header.LoopFilterDeltaEnabled)
        {
            int delta = header.LoopFilterRefDeltas[reference];
            if (reference > 0)
                delta += header.LoopFilterModeDeltas[isGlobal ? 0 : 1];
            level = Math.Clamp(level + delta * (1 << (level >> 5)), 0, MaxLoopFilter);
        }

        return level;
    }

    // Filters the reconstruction planes in place. widths and heights are the planes' sizes before mi padding; levels
    // are the frame's, which decide the planes filtered (av1_loop_filter_frame's planes_to_lf).
    internal static void Apply(
        Av1Plane[] planes,
        ReadOnlySpan<int> widths,
        ReadOnlySpan<int> heights,
        DeblockGrid grid,
        in LoopFilterLevels levels,
        int subX,
        int subY,
        CancellationToken cancellationToken,
        int threads = 1
    )
    {
        if (!levels.FiltersLuma)
            return;
        Span<int> limits = stackalloc int[3 * (MaxLoopFilter + 1)];
        for (int level = 0; level <= MaxLoopFilter; level++)
            (limits[3 * level], limits[3 * level + 1], limits[3 * level + 2]) = Limits(level, levels.Sharpness);
        int rows = (grid.MiRows + SuperblockMi - 1) / SuperblockMi;
        if (threads <= 1)
        {
            for (int row = 0; row < rows; row++)
            {
                RowHook?.Invoke(row);
                AvifCheckpoints.Check(AvifCheckpoint.Deblock, row * SuperblockMi, cancellationToken);
                for (int p = 0; p < planes.Length; p++)
                {
                    FilterRow(planes, widths, heights, grid, levels, subX, subY, limits, row * SuperblockMi, p, 0);
                    FilterRow(planes, widths, heights, grid, levels, subX, subY, limits, row * SuperblockMi, p, 1);
                }
            }

            return;
        }

        // With every upright edge done, a row's lying edges need no other row.
        int[] ownWidths = [.. widths];
        int[] ownHeights = [.. heights];
        int[] ownLimits = [.. limits];
        LoopFilterLevels ownLevels = levels;
        for (int direction = 0; direction < 2; direction++)
        {
            int way = direction;
            Av1Rows.Run(
                rows,
                threads,
                row =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int miRow = row * SuperblockMi;
                    for (int p = 0; p < planes.Length; p++)
                        FilterRow(planes, ownWidths, ownHeights, grid, ownLevels, subX, subY, ownLimits, miRow, p, way);
                }
            );
        }
    }

    // One plane alone at one level, for whoever looks for the best.
    internal static void ApplyTo(
        Av1Plane plane,
        int index,
        int width,
        int height,
        DeblockGrid grid,
        int level,
        int subX,
        int subY,
        int threads
    )
    {
        var planes = new Av1Plane[index + 1];
        planes[index] = plane;
        var widths = new int[index + 1];
        var heights = new int[index + 1];
        (widths[index], heights[index]) = (width, height);
        var limits = new int[3 * (MaxLoopFilter + 1)];
        for (int i = 0; i <= MaxLoopFilter; i++)
            (limits[3 * i], limits[3 * i + 1], limits[3 * i + 2]) = Limits(i, 0);
        var levels = new LoopFilterLevels(level, level, level, level, Sharpness: 0) { HasNoDeltas = true };
        for (int direction = 0; direction < 2; direction++)
        {
            int way = direction;
            Av1Rows.Run(
                (grid.MiRows + SuperblockMi - 1) / SuperblockMi,
                threads,
                row => FilterRow(planes, widths, heights, grid, levels, subX, subY, limits, row * SuperblockMi, index, way)
            );
        }
    }

    private static void FilterRow(
        Av1Plane[] planes,
        ReadOnlySpan<int> widths,
        ReadOnlySpan<int> heights,
        DeblockGrid grid,
        in LoopFilterLevels levels,
        int subX,
        int subY,
        ReadOnlySpan<int> limits,
        int miRow,
        int p,
        int direction
    )
    {
        if ((p == 1 && levels.U == 0) || (p == 2 && levels.V == 0))
            return;
        int uniform = grid.HasBlockLevels ? -1 : IntraLevel(levels, p, direction);
        if (uniform == 0)
            return;
        int sx = p == 0 ? 0 : subX;
        int sy = p == 0 ? 0 : subY;
        var plane = new PlaneEdges(planes[p], widths[p], heights[p], grid, p, direction, uniform, sx, sy, limits);
        for (int miCol = 0; miCol < grid.MiCols; miCol += SuperblockMi)
        {
            if (direction == 0)
                plane.Vertical(miRow, miCol);
            else
                plane.Horizontal(miRow, miCol);
        }
    }

    // One plane's edges in one direction (av1_filter_block_plane_vert/horz and set_lpf_parameters). uniform is the
    // level of every block, or -1 where the grid gives each block's.
    private readonly ref struct PlaneEdges(
        Av1Plane plane,
        int width,
        int height,
        DeblockGrid grid,
        int index,
        int direction,
        int uniform,
        int subX,
        int subY,
        ReadOnlySpan<int> limits
    )
    {
        private readonly int _planeMiRows = (grid.MiRows + subY) >> subY;
        private readonly int _planeMiCols = (grid.MiCols + subX) >> subX;
        private readonly ReadOnlySpan<int> _limits = limits;

        // Lines of different 4-row units never meet across a vertical edge, so two units are walked together: an edge
        // both have at one column with one length and level is filtered over their 8 lines at once (the _dual
        // filters), and each unit's edges keep their left-to-right order.
        internal void Vertical(int miRow, int miCol)
        {
            int yRange = Math.Min(_planeMiRows - (miRow >> subY), SuperblockMi >> subY);
            int xRange = Math.Min(_planeMiCols - (miCol >> subX), SuperblockMi >> subX);
            int stride = plane.Width;
            Span<int> first = stackalloc int[3 * SuperblockMi];
            Span<int> second = stackalloc int[3 * SuperblockMi];
            for (int y = 0; y < yRange; y += 2)
            {
                int currY = ((miRow * 4) >> subY) + y * 4;
                int a = RowEdges(miCol, currY, xRange, first);
                int b = y + 1 < yRange ? RowEdges(miCol, currY + 4, xRange, second) : 0;
                Walk(first[..(3 * a)], second[..(3 * b)], currY * stride, 4 * stride, 1, 1);
            }
        }

        // Columns of different 4-column units never meet across a horizontal edge: as Vertical, two units at once.
        internal void Horizontal(int miRow, int miCol)
        {
            int yRange = Math.Min(_planeMiRows - (miRow >> subY), SuperblockMi >> subY);
            int xRange = Math.Min(_planeMiCols - (miCol >> subX), SuperblockMi >> subX);
            int stride = plane.Width;
            Span<int> first = stackalloc int[3 * SuperblockMi];
            Span<int> second = stackalloc int[3 * SuperblockMi];
            for (int x = 0; x < xRange; x += 2)
            {
                int currX = ((miCol * 4) >> subX) + x * 4;
                int a = ColumnEdges(miRow, currX, yRange, first);
                int b = x + 1 < xRange ? ColumnEdges(miRow, currX + 4, yRange, second) : 0;
                Walk(first[..(3 * a)], second[..(3 * b)], currX, 4, stride, stride);
            }
        }

        // The (column, length, level) triples of the vertical edges in the 4-row unit at currY, left to right.
        private int RowEdges(int miCol, int currY, int xRange, Span<int> edges)
        {
            int count = 0;
            for (int x = 0; x < xRange; )
            {
                int currX = ((miCol * 4) >> subX) + x * 4;
                (TxSize txSize, int length, int level) = Parameters(currX, currY);
                if (length != 0)
                {
                    edges[3 * count] = currX;
                    edges[3 * count + 1] = length;
                    edges[3 * count++ + 2] = level;
                }
                x += TxSizes.Width(txSize) >> 2;
            }
            return count;
        }

        // The (row, length, level) triples of the horizontal edges in the 4-column unit at currX, top to bottom.
        private int ColumnEdges(int miRow, int currX, int yRange, Span<int> edges)
        {
            int count = 0;
            for (int y = 0; y < yRange; )
            {
                int currY = ((miRow * 4) >> subY) + y * 4;
                (TxSize txSize, int length, int level) = Parameters(currX, currY);
                if (length != 0)
                {
                    edges[3 * count] = currY;
                    edges[3 * count + 1] = length;
                    edges[3 * count++ + 2] = level;
                }
                y += TxSizes.Height(txSize) >> 2;
            }
            return count;
        }

        // Filters two units' edges (coordinate, length, level triples) in their own order. start is the first unit's
        // sample offset without the edge coordinate, next the step to the second unit, scale the edge coordinate's step.
        private void Walk(ReadOnlySpan<int> first, ReadOnlySpan<int> second, int start, int next, int scale, int across)
        {
            int i = 0;
            int j = 0;
            while (i < first.Length || j < second.Length)
            {
                if (
                    i < first.Length
                    && j < second.Length
                    && first[i] == second[j]
                    && first[i + 1] == second[j + 1]
                    && first[i + 2] == second[j + 2]
                )
                {
                    Filter(start + first[i] * scale, across, 8, first[i + 1], first[i + 2]);
                    i += 3;
                    j += 3;
                }
                else if (j >= second.Length || (i < first.Length && first[i] <= second[j]))
                {
                    Filter(start + first[i] * scale, across, 4, first[i + 1], first[i + 2]);
                    i += 3;
                }
                else
                {
                    Filter(start + next + second[j] * scale, across, 4, second[j + 1], second[j + 2]);
                    j += 3;
                }
            }
        }

        private void Filter(int position, int across, int lines, int length, int level) =>
            LoopFilterSimd.Filter(
                plane.Samples,
                position,
                across,
                across == 1 ? plane.Width : 1,
                lines,
                length,
                _limits[3 * level],
                _limits[3 * level + 1],
                _limits[3 * level + 2],
                plane.BitDepth
            );

        // set_lpf_parameters: the transform size at (x, y), the filter length of the edge there (0: none) and its level.
        private (TxSize TxSize, int Length, int Level) Parameters(int x, int y)
        {
            if (x >= width || y >= height)
                return (Transform.TxSize.Tx4x4, 0, 0);
            bool vertical = direction == 0;

            // A subsampled plane reads the bottom-right mi of its co-located luma (the chroma reference block).
            int miRow = subY | ((y << subY) >> 2);
            int miCol = subX | ((x << subX) >> 2);
            TxSize ts = TxSizeAt(miRow, miCol);
            int coord = vertical ? x : y;
            int side = vertical ? TxSizes.Width(ts) : TxSizes.Height(ts);
            if ((coord & (side - 1)) != 0 || coord == 0)
                return (ts, 0, 0);

            int previousRow = vertical ? miRow : miRow - (1 << subY);
            int previousCol = vertical ? miCol - (1 << subX) : miCol;
            int level = LevelAt(miRow, miCol);
            int previousLevel = LevelAt(previousRow, previousCol);
            if (level == 0 && previousLevel == 0)
                return (ts, 0, 0);
            if (grid.IsWhole(miRow, miCol) && grid.IsWhole(previousRow, previousCol))
            {
                BlockSize size = grid.Size(miRow, miCol);
                int extent = vertical ? BlockSizes.Width(size) >> subX : BlockSizes.Height(size) >> subY;
                if ((coord & (Math.Max(extent, 4) - 1)) != 0)
                    return (ts, 0, 0);
            }

            TxSize previous = TxSizeAt(previousRow, previousCol);
            int dim = vertical
                ? Math.Min(Log2Units(TxSizes.Width(ts)), Log2Units(TxSizes.Width(previous)))
                : Math.Min(Log2Units(TxSizes.Height(ts)), Log2Units(TxSizes.Height(previous)));
            int length =
                index == 0 ? LumaFilterLength[dim]
                : dim == 0 ? 4
                : 6;
            return (ts, length, level != 0 ? level : previousLevel);
        }

        private int LevelAt(int miRow, int miCol) => uniform >= 0 ? uniform : grid.Level(miRow, miCol, index, direction);

        // get_transform_size: 4x4 in a lossless segment.
        private TxSize TxSizeAt(int miRow, int miCol) =>
            index == 0 ? grid.TxSize(miRow, miCol)
            : grid.Lossless(miRow, miCol) ? Transform.TxSize.Tx4x4
            : ModeInfoWriter.ChromaTxSize(grid.Size(miRow, miCol), subX, subY);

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
