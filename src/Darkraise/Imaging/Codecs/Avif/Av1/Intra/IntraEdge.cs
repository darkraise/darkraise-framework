// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/reconintra.c, av1/common/reconintra.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Intra;

// The neighbours one transform block's prediction may read: build_intra_predictors' n_top_px, n_topright_px,
// n_left_px and n_bottomleft_px (-1 where the mode needs no top-right or bottom-left pixels, 0 where it needs them and
// none are available), whether the edge filter runs, and its type (1 where an above or left block is a SMOOTH mode).
internal readonly record struct IntraEdges(
    int TopPixels,
    int TopRightPixels,
    int LeftPixels,
    int BottomLeftPixels,
    bool EdgeFilter,
    int EdgeFilterType
);

// The MACROBLOCKD state av1_predict_intra_block reads for one plane of one block: the block's (luma) size, partition
// and position in 4x4 units, the frame's extent and the tile's end (the frame's where TileMiRowEnd and TileMiColEnd are
// left 0), the plane's subsampling,
// whether the rows above and the columns left of the block are available for that plane (up_available or
// chroma_up_available), the plane block's pd->width and pd->height, enable_intra_edge_filter and the edge filter type.
internal readonly struct IntraBlock
{
    internal BlockSize SuperblockSize { get; init; }
    internal BlockSize Size { get; init; }
    internal PartitionType Partition { get; init; }
    internal int MiRow { get; init; }
    internal int MiCol { get; init; }
    internal int MiRows { get; init; }
    internal int MiCols { get; init; }

    private readonly int _tileMiRowEnd;
    private readonly int _tileMiColEnd;

    internal int TileMiRowEnd
    {
        get => _tileMiRowEnd == 0 ? MiRows : _tileMiRowEnd;
        init => _tileMiRowEnd = value;
    }

    internal int TileMiColEnd
    {
        get => _tileMiColEnd == 0 ? MiCols : _tileMiColEnd;
        init => _tileMiColEnd = value;
    }
    internal int SubX { get; init; }
    internal int SubY { get; init; }
    internal bool HaveTop { get; init; }
    internal bool HaveLeft { get; init; }
    internal int PlaneWidth { get; init; }
    internal int PlaneHeight { get; init; }
    internal bool EnableEdgeFilter { get; init; }
    internal int EdgeFilterType { get; init; }
}

// Edge availability (has_top_right, has_bottom_left and av1_predict_intra_block's pixel counts), the intra edge
// filter and the edge upsampling.
internal static class IntraEdge
{
    private const int NeedLeft = 1 << 1;
    private const int NeedAbove = 1 << 2;
    private const int NeedAboveRight = 1 << 3;
    private const int NeedAboveLeft = 1 << 4;
    private const int NeedBottomLeft = 1 << 5;

    // extend_modes, by PREDICTION_MODE.
    internal static ReadOnlySpan<byte> ExtendModes =>
        [
            NeedAbove | NeedLeft,
            NeedAbove,
            NeedLeft,
            NeedAbove | NeedAboveRight,
            NeedLeft | NeedAbove | NeedAboveLeft,
            NeedLeft | NeedAbove | NeedAboveLeft,
            NeedLeft | NeedAbove | NeedAboveLeft,
            NeedLeft | NeedBottomLeft,
            NeedAbove | NeedAboveRight,
            NeedLeft | NeedAbove,
            NeedLeft | NeedAbove,
            NeedLeft | NeedAbove,
            NeedLeft | NeedAbove | NeedAboveLeft,
        ];

    internal static bool Needs(PredictionMode mode, int flag) => (ExtendModes[(int)mode] & flag) != 0;

    internal static bool NeedsLeft(PredictionMode mode) => Needs(mode, NeedLeft);

    internal static bool NeedsAbove(PredictionMode mode) => Needs(mode, NeedAbove);

    internal static bool NeedsAboveLeft(PredictionMode mode) => Needs(mode, NeedAboveLeft);

    // av1_predict_intra_block's neighbour counts for the transform block at (rowOff, colOff), in 4x4 units of the
    // plane, of the given mode, coded angle delta (-3 to 3) and filter intra use.
    internal static IntraEdges Availability(
        in IntraBlock block,
        TxSize txSize,
        int rowOff,
        int colOff,
        PredictionMode mode,
        int angleDelta,
        bool useFilterIntra
    )
    {
        int txwpx = TxSizes.Width(txSize);
        int txhpx = TxSizes.Height(txSize);
        int x = colOff << 2;
        int y = rowOff << 2;
        int ssX = block.SubX;
        int ssY = block.SubY;
        int bw = BlockSizes.MiWidth(block.Size);
        int bh = BlockSizes.MiHeight(block.Size);
        bool haveTop = rowOff != 0 || block.HaveTop;
        bool haveLeft = colOff != 0 || block.HaveLeft;
        int mbToRightEdge = (block.MiCols - bw - block.MiCol) * 4 * 8;
        int mbToBottomEdge = (block.MiRows - bh - block.MiRow) * 4 * 8;
        int xr = (mbToRightEdge >> (3 + ssX)) + block.PlaneWidth - x - txwpx;
        int yd = (mbToBottomEdge >> (3 + ssY)) + block.PlaneHeight - y - txhpx;
        bool isDirectional = IntraPredictor.IsDirectional(mode);
        int nTopPx = haveTop ? Math.Min(txwpx, xr + txwpx) : 0;
        int nLeftPx = haveLeft ? Math.Min(txhpx, yd + txhpx) : 0;
        if (!useFilterIntra && !isDirectional)
            return new IntraEdges(nTopPx, -1, nLeftPx, -1, block.EnableEdgeFilter, block.EdgeFilterType);

        int txw = txwpx >> 2;
        int txh = txhpx >> 2;
        bool rightAvailable = block.MiCol + ((colOff + txw) << ssX) < block.TileMiColEnd;
        bool bottomAvailable = yd > 0 && block.MiRow + ((rowOff + txh) << ssY) < block.TileMiRowEnd;
        BlockSize bsize = ssX != 0 || ssY != 0 ? ScaleChromaSize(block.Size, ssX, ssY) : block.Size;
        bool needTopRight = Needs(mode, NeedAboveRight);
        bool needBottomLeft = Needs(mode, NeedBottomLeft);
        if (useFilterIntra)
        {
            needTopRight = false;
            needBottomLeft = false;
        }

        if (isDirectional)
        {
            int angle = IntraPredictor.Angle(mode, angleDelta);
            needTopRight = angle < 90;
            needBottomLeft = angle > 180;
        }

        int haveTopRight = needTopRight
            ? HasTopRight(block, bsize, haveTop, rightAvailable, txSize, rowOff, colOff)
                ? 1
                : 0
            : -1;
        int haveBottomLeft = needBottomLeft
            ? HasBottomLeft(block, bsize, bottomAvailable, haveLeft, txSize, rowOff, colOff)
                ? 1
                : 0
            : -1;
        int nTopRightPx = haveTopRight > 0 ? Math.Min(txwpx, xr) : haveTopRight;
        int nBottomLeftPx = haveBottomLeft > 0 ? Math.Min(txhpx, yd) : haveBottomLeft;
        return new IntraEdges(nTopPx, nTopRightPx, nLeftPx, nBottomLeftPx, block.EnableEdgeFilter, block.EdgeFilterType);
    }

    // scale_chroma_bsize: the size a chroma block of a sub-8x8 luma block is predicted as.
    internal static BlockSize ScaleChromaSize(BlockSize size, int ssX, int ssY) =>
        size switch
        {
            BlockSize.Block4x4 when ssX == 1 && ssY == 1 => BlockSize.Block8x8,
            BlockSize.Block4x4 when ssX == 1 => BlockSize.Block8x4,
            BlockSize.Block4x4 when ssY == 1 => BlockSize.Block4x8,
            BlockSize.Block4x8 when ssX == 1 => BlockSize.Block8x8,
            BlockSize.Block4x8 when ssY == 1 => BlockSize.Block4x8,
            BlockSize.Block8x4 when ssX == 1 && ssY == 1 => BlockSize.Block8x8,
            BlockSize.Block8x4 when ssX == 1 => BlockSize.Block8x4,
            BlockSize.Block8x4 when ssY == 1 => BlockSize.Block8x8,
            BlockSize.Block4x16 when ssX == 1 => BlockSize.Block8x16,
            BlockSize.Block4x16 when ssY == 1 => BlockSize.Block4x16,
            BlockSize.Block16x4 when ssX == 1 && ssY == 1 => BlockSize.Block16x8,
            BlockSize.Block16x4 when ssX == 1 => BlockSize.Block16x4,
            BlockSize.Block16x4 when ssY == 1 => BlockSize.Block16x8,
            _ => size,
        };

    private static bool HasTopRight(
        in IntraBlock block,
        BlockSize bsize,
        bool topAvailable,
        bool rightAvailable,
        TxSize txSize,
        int rowOff,
        int colOff
    )
    {
        if (!topAvailable || !rightAvailable)
            return false;
        int ssX = block.SubX;
        int ssY = block.SubY;
        int bwUnit = BlockSizes.MiWidth(bsize);
        int planeBwUnit = Math.Max(bwUnit >> ssX, 1);
        int topRightCountUnit = TxSizes.Width(txSize) >> 2;
        if (rowOff > 0)
        {
            if (BlockSizes.Width(bsize) > 64)
            {
                if (rowOff == 16 >> ssY && colOff + topRightCountUnit == 16 >> ssX)
                    return true;
                int planeBwUnit64 = 16 >> ssX;
                int colOff64 = colOff % planeBwUnit64;
                return colOff64 + topRightCountUnit < planeBwUnit64;
            }

            return colOff + topRightCountUnit < planeBwUnit;
        }

        if (colOff + topRightCountUnit < planeBwUnit)
            return true;
        int bwLog2 = BlockSizes.MiWidthLog2(bsize);
        int bhLog2 = BlockSizes.MiHeightLog2(bsize);
        int sbMiSize = BlockSizes.MiHeight(block.SuperblockSize);
        int blkRowInSb = (block.MiRow & (sbMiSize - 1)) >> bhLog2;
        int blkColInSb = (block.MiCol & (sbMiSize - 1)) >> bwLog2;
        if (blkRowInSb == 0)
            return true;
        if (((blkColInSb + 1) << bwLog2) >= sbMiSize)
            return false;
        int index = (blkRowInSb << (5 - bwLog2)) + blkColInSb;
        byte[] table = Table(block.Partition, bsize, HasTrTables, HasTrVertTables);
        return ((table[index / 8] >> (index % 8)) & 1) != 0;
    }

    private static bool HasBottomLeft(
        in IntraBlock block,
        BlockSize bsize,
        bool bottomAvailable,
        bool leftAvailable,
        TxSize txSize,
        int rowOff,
        int colOff
    )
    {
        if (!bottomAvailable || !leftAvailable)
            return false;
        int ssX = block.SubX;
        int ssY = block.SubY;
        if (BlockSizes.Width(bsize) > 64 && colOff > 0)
        {
            int planeBwUnit64 = 16 >> ssX;
            if (colOff % planeBwUnit64 == 0)
            {
                int planeBhUnit64 = 16 >> ssY;
                int rowOff64 = rowOff % planeBhUnit64;
                int planeBhUnit = Math.Min(BlockSizes.MiHeight(bsize) >> ssY, planeBhUnit64);
                return rowOff64 + (TxSizes.Height(txSize) >> 2) < planeBhUnit;
            }
        }

        if (colOff > 0)
            return false;
        int bhUnit = BlockSizes.MiHeight(bsize);
        int planeBh = Math.Max(bhUnit >> ssY, 1);
        int bottomLeftCountUnit = TxSizes.Height(txSize) >> 2;
        if (rowOff + bottomLeftCountUnit < planeBh)
            return true;
        int bwLog2 = BlockSizes.MiWidthLog2(bsize);
        int bhLog2 = BlockSizes.MiHeightLog2(bsize);
        int sbMiSize = BlockSizes.MiHeight(block.SuperblockSize);
        int blkRowInSb = (block.MiRow & (sbMiSize - 1)) >> bhLog2;
        int blkColInSb = (block.MiCol & (sbMiSize - 1)) >> bwLog2;
        if (blkColInSb == 0)
        {
            int blkStartRowOff = (blkRowInSb << bhLog2) >> ssY;
            int rowOffInSb = blkStartRowOff + rowOff;
            int sbHeightUnit = sbMiSize >> ssY;
            return rowOffInSb + bottomLeftCountUnit < sbHeightUnit;
        }

        if (((blkRowInSb + 1) << bhLog2) >= sbMiSize)
            return false;
        int index = (blkRowInSb << (5 - bwLog2)) + blkColInSb;
        byte[] table = Table(block.Partition, bsize, HasBlTables, HasBlVertTables);
        return ((table[index / 8] >> (index % 8)) & 1) != 0;
    }

    private static byte[] Table(PartitionType partition, BlockSize bsize, byte[]?[] tables, byte[]?[] vertTables)
    {
        byte[]? table = partition is PartitionType.VertA or PartitionType.VertB ? vertTables[(int)bsize] : tables[(int)bsize];
        return table ?? throw new InvalidOperationException($"No availability table for {bsize} under {partition}.");
    }

    // intra_edge_filter_strength.
    internal static int FilterStrength(int bs0, int bs1, int delta, int type)
    {
        int d = Math.Abs(delta);
        int strength = 0;
        int blkWh = bs0 + bs1;
        if (type == 0)
        {
            if (blkWh <= 8)
            {
                if (d >= 56)
                    strength = 1;
            }
            else if (blkWh <= 16)
            {
                if (d >= 40)
                    strength = 1;
            }
            else if (blkWh <= 24)
            {
                if (d >= 8)
                    strength = 1;
                if (d >= 16)
                    strength = 2;
                if (d >= 32)
                    strength = 3;
            }
            else if (blkWh <= 32)
            {
                if (d >= 1)
                    strength = 1;
                if (d >= 4)
                    strength = 2;
                if (d >= 32)
                    strength = 3;
            }
            else if (d >= 1)
            {
                strength = 3;
            }
        }
        else
        {
            if (blkWh <= 8)
            {
                if (d >= 40)
                    strength = 1;
                if (d >= 64)
                    strength = 2;
            }
            else if (blkWh <= 16)
            {
                if (d >= 20)
                    strength = 1;
                if (d >= 48)
                    strength = 2;
            }
            else if (blkWh <= 24)
            {
                if (d >= 4)
                    strength = 3;
            }
            else if (d >= 1)
            {
                strength = 3;
            }
        }

        return strength;
    }

    // av1_use_intra_edge_upsample.
    internal static bool UseUpsample(int bs0, int bs1, int delta, int type)
    {
        int d = Math.Abs(delta);
        int blkWh = bs0 + bs1;
        if (d == 0 || d >= 40)
            return false;
        return type != 0 ? blkWh <= 8 : blkWh <= 16;
    }

    // av1_highbd_filter_intra_edge: the sz samples from p, the first kept.
    internal static void Filter(Span<ushort> p, int sz, int strength)
    {
        if (strength == 0)
            return;
        ReadOnlySpan<int> kernel = strength switch
        {
            1 => [0, 4, 8, 4, 0],
            2 => [0, 5, 6, 5, 0],
            _ => [2, 4, 4, 4, 2],
        };
        Span<ushort> edge = stackalloc ushort[129];
        p[..sz].CopyTo(edge);
        for (int i = 1; i < sz; i++)
        {
            int s = 0;
            for (int j = 0; j < 5; j++)
                s += edge[Math.Clamp(i - 2 + j, 0, sz - 1)] * kernel[j];
            p[i] = (ushort)((s + 8) >> 4);
        }
    }

    // highbd_filter_intra_edge_corner: the above-left sample of both edges, at above[aboveLeft] and left[leftAboveLeft].
    internal static void FilterCorner(Span<ushort> above, int aboveLeft, Span<ushort> left, int leftAboveLeft)
    {
        int s = left[leftAboveLeft + 1] * 5 + above[aboveLeft] * 6 + above[aboveLeft + 1] * 5;
        s = (s + 8) >> 4;
        above[aboveLeft] = (ushort)s;
        left[leftAboveLeft] = (ushort)s;
    }

    // av1_highbd_upsample_intra_edge: doubles the sz samples from p[start], reading p[start - 1] and writing from
    // p[start - 2].
    internal static void Upsample(Span<ushort> p, int start, int sz, int bitDepth)
    {
        Span<int> input = stackalloc int[16 + 3];
        input[0] = p[start - 1];
        input[1] = p[start - 1];
        for (int i = 0; i < sz; i++)
            input[i + 2] = p[start + i];
        input[sz + 2] = p[start + sz - 1];
        int max = (1 << bitDepth) - 1;
        p[start - 2] = (ushort)input[0];
        for (int i = 0; i < sz; i++)
        {
            int s = -input[i] + 9 * input[i + 1] + 9 * input[i + 2] - input[i + 3];
            s = Math.Clamp((s + 8) >> 4, 0, max);
            p[start + 2 * i - 1] = (ushort)s;
            p[start + 2 * i] = (ushort)input[i + 2];
        }
    }

    // has_tr_*, has_bl_* and their _vert_ tables by BLOCK_SIZE: the top-right and bottom-left availability of each
    // block of the size in a 128x128 superblock, in coding order, one bit per block.
    // csharpier-ignore-start
    private static readonly byte[]?[] HasTrTables =
    [
        [255, 255, 255, 255, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85, 127, 127, 127, 127, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85, 255, 127, 255, 127, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85, 127, 127, 127, 127, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85, 255, 255, 255, 127, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85, 127, 127, 127, 127, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85, 255, 127, 255, 127, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85, 127, 127, 127, 127, 85, 85, 85, 85, 119, 119, 119, 119, 85, 85, 85, 85],
        [255, 255, 255, 255, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119, 255, 127, 255, 127, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119, 255, 255, 255, 127, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119, 255, 127, 255, 127, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119],
        [255, 255, 0, 0, 85, 85, 0, 0, 119, 119, 0, 0, 85, 85, 0, 0, 127, 127, 0, 0, 85, 85, 0, 0, 119, 119, 0, 0, 85, 85, 0, 0, 255, 127, 0, 0, 85, 85, 0, 0, 119, 119, 0, 0, 85, 85, 0, 0, 127, 127, 0, 0, 85, 85, 0, 0, 119, 119, 0, 0, 85, 85, 0, 0],
        [255, 255, 85, 85, 119, 119, 85, 85, 127, 127, 85, 85, 119, 119, 85, 85, 255, 127, 85, 85, 119, 119, 85, 85, 127, 127, 85, 85, 119, 119, 85, 85],
        [255, 255, 119, 119, 127, 127, 119, 119, 255, 127, 119, 119, 127, 127, 119, 119],
        [255, 0, 85, 0, 119, 0, 85, 0, 127, 0, 85, 0, 119, 0, 85, 0],
        [255, 85, 119, 85, 127, 85, 119, 85],
        [255, 119, 127, 119],
        [15, 5, 7, 5],
        [95, 87],
        [127],
        [19],
        [7],
        [3],
        [1],
        [1],
        [255, 255, 255, 255, 127, 127, 127, 127, 255, 127, 255, 127, 127, 127, 127, 127, 255, 255, 255, 127, 127, 127, 127, 127, 255, 127, 255, 127, 127, 127, 127, 127],
        [255, 0, 0, 0, 85, 0, 0, 0, 119, 0, 0, 0, 85, 0, 0, 0, 127, 0, 0, 0, 85, 0, 0, 0, 119, 0, 0, 0, 85, 0, 0, 0],
        [255, 255, 127, 127, 255, 127, 127, 127],
        [15, 0, 5, 0, 7, 0, 5, 0],
        [255, 127],
        [3, 1],
    ];

    private static readonly byte[]?[] HasTrVertTables =
    [
        null,
        [255, 255, 255, 255, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119, 255, 127, 255, 127, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119, 255, 255, 255, 127, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119, 255, 127, 255, 127, 119, 119, 119, 119, 127, 127, 127, 127, 119, 119, 119, 119],
        null,
        [255, 255, 0, 0, 119, 119, 0, 0, 127, 127, 0, 0, 119, 119, 0, 0, 255, 127, 0, 0, 119, 119, 0, 0, 127, 127, 0, 0, 119, 119, 0, 0],
        [255, 255, 119, 119, 127, 127, 119, 119, 255, 127, 119, 119, 127, 127, 119, 119],
        null,
        [255, 0, 119, 0, 127, 0, 119, 0],
        [255, 119, 127, 119],
        null,
        [15, 7],
        [127],
        null,
        [3],
        [3],
        null,
        [1],
    ];

    private static readonly byte[]?[] HasBlTables =
    [
        [84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 1, 1, 1, 84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 0, 1, 0, 84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 1, 1, 1, 84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 0, 0, 0, 84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 1, 1, 1, 84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 0, 1, 0, 84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 1, 1, 1, 84, 85, 85, 85, 16, 17, 17, 17, 84, 85, 85, 85, 0, 0, 0, 0],
        [16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 1, 0, 16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 0, 0, 16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 1, 0, 16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 0, 0],
        [254, 255, 84, 85, 254, 255, 16, 17, 254, 255, 84, 85, 254, 255, 0, 1, 254, 255, 84, 85, 254, 255, 16, 17, 254, 255, 84, 85, 254, 255, 0, 0, 254, 255, 84, 85, 254, 255, 16, 17, 254, 255, 84, 85, 254, 255, 0, 1, 254, 255, 84, 85, 254, 255, 16, 17, 254, 255, 84, 85, 254, 255, 0, 0],
        [84, 85, 16, 17, 84, 85, 0, 1, 84, 85, 16, 17, 84, 85, 0, 0, 84, 85, 16, 17, 84, 85, 0, 1, 84, 85, 16, 17, 84, 85, 0, 0],
        [16, 17, 0, 1, 16, 17, 0, 0, 16, 17, 0, 1, 16, 17, 0, 0],
        [254, 84, 254, 16, 254, 84, 254, 0, 254, 84, 254, 16, 254, 84, 254, 0],
        [84, 16, 84, 0, 84, 16, 84, 0],
        [16, 0, 16, 0],
        [78, 14, 78, 14],
        [4, 4],
        [0],
        [34],
        [0],
        [0],
        [0],
        [0],
        [0, 1, 1, 1, 0, 0, 1, 0, 0, 1, 1, 1, 0, 0, 0, 0, 0, 1, 1, 1, 0, 0, 1, 0, 0, 1, 1, 1, 0, 0, 0, 0],
        [254, 254, 254, 84, 254, 254, 254, 16, 254, 254, 254, 84, 254, 254, 254, 0, 254, 254, 254, 84, 254, 254, 254, 16, 254, 254, 254, 84, 254, 254, 254, 0],
        [0, 1, 0, 0, 0, 1, 0, 0],
        [238, 78, 238, 14, 238, 78, 238, 14],
        [0, 0],
        [42, 42],
    ];

    private static readonly byte[]?[] HasBlVertTables =
    [
        null,
        [16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 1, 0, 16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 0, 0, 16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 1, 0, 16, 17, 17, 17, 0, 1, 1, 1, 16, 17, 17, 17, 0, 0, 0, 0],
        null,
        [254, 255, 16, 17, 254, 255, 0, 1, 254, 255, 16, 17, 254, 255, 0, 0, 254, 255, 16, 17, 254, 255, 0, 1, 254, 255, 16, 17, 254, 255, 0, 0],
        [16, 17, 0, 1, 16, 17, 0, 0, 16, 17, 0, 1, 16, 17, 0, 0],
        null,
        [254, 16, 254, 0, 254, 16, 254, 0],
        [16, 0, 16, 0],
        null,
        [14, 14],
        [0],
        null,
        [2],
        [0],
        null,
        [0],
    ];
    // csharpier-ignore-end
}
