// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c, av1/common/av1_common_int.h, av1/common/blockd.h, av1/common/pred_common.h, av1/common/reconintra.h, av1/common/cfl.h, av1/common/common_data.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// MB_MODE_INFO's fields of an intra block in a key frame. TxSize is the luma transform (TX_4X4 in a lossless frame).
internal struct BlockModeInfo
{
    internal BlockSize Size;
    internal bool Skip;
    internal PredictionMode YMode;
    internal int YAngleDelta;
    internal UvPredictionMode UvMode;
    internal int UvAngleDelta;
    internal int CflAlphaIndex;
    internal int CflAlphaSigns;
    internal FilterIntraMode? Filter;
    internal TxSize TxSize;
}

// The mode info of one tile of a key frame (write_partition, write_mb_modes_kf and write_selected_tx_size) with the
// contexts they read: the mode info grid (above_mbmi, left_mbmi and the chroma neighbours), the partition contexts and
// the transform size contexts. The frame has no segmentation, delta q, intra block copy or palette, and 64x64
// superblocks; TX_MODE_SELECT unless lossless (ONLY_4X4).
internal sealed class ModeInfoWriter
{
    // MAX_TX_DEPTH.
    internal const int MaxDepth = 2;

    private const int SuperblockMi = 16;

    // tx_size_wide[TX_SIZES_LARGEST]: the transform size context before any block.
    private const byte LargestTxSide = 64;

    // partition_context_lookup's rule for blocks of at most 64x64: 32 less the side in 4x4 units.
    private const int PartitionContextBase = 32;

    private RangeEncoder _writer;
    private readonly FrameContext _fc;
    private readonly int _miRows;
    private readonly int _miCols;
    private readonly bool _monochrome;
    private readonly int _subX;
    private readonly int _subY;
    private readonly bool _lossless;
    private readonly bool _deferredCdef;
    private readonly int _units;
    private readonly Cell[] _grid;
    private readonly byte[] _abovePartition;
    private readonly byte[] _leftPartition = new byte[SuperblockMi];
    private readonly byte[] _aboveTxfm;
    private readonly byte[] _leftTxfm = new byte[SuperblockMi];
    private bool _cdefTransmitted;

    // The first row and column of the tile being coded, in 4x4 units: a neighbour above or left of them is unavailable
    // (set_mi_row_col's up_available and left_available).
    private int _tileRow;
    private int _tileCol;

    // One 4x4 unit of the mode info grid: the fields of the block covering it that its neighbours read.
    private struct Cell
    {
        internal BlockSize Size;
        internal PredictionMode Mode;
        internal UvPredictionMode UvMode;
        internal bool Skip;
    }

    // deferredCdef: each 64x64 unit's CDEF index is a marker of the range encoder (its unit in raster order), which
    // the encoder replays once the search has picked cdef_bits and the indices; otherwise cdef_bits is 0 and no index
    // is coded.
    internal ModeInfoWriter(
        RangeEncoder writer,
        FrameContext fc,
        int miRows,
        int miCols,
        Av1ChromaLayout layout,
        bool lossless,
        bool deferredCdef
    )
    {
        _writer = writer;
        _fc = fc;
        _miRows = miRows;
        _miCols = miCols;
        _monochrome = layout == Av1ChromaLayout.Mono;
        (_subX, _subY) = Av1SequenceHeader.Subsampling(layout);
        _lossless = lossless;
        _deferredCdef = deferredCdef;
        _units = (miCols + SuperblockMi - 1) / SuperblockMi;
        int alignedCols = (miCols + SuperblockMi - 1) & ~(SuperblockMi - 1);
        _grid = AllocationHook.Allocate<Cell>((long)miRows * miCols);
        _abovePartition = AllocationHook.Allocate<byte>(alignedCols);
        _aboveTxfm = AllocationHook.Allocate<byte>(alignedCols);
        _aboveTxfm.AsSpan().Fill(LargestTxSide);
    }

    // skip_txfm of the block covering the 4x4 unit at (r, c).
    internal bool IsSkip(int r, int c) => _grid[r * _miCols + c].Skip;

    // av1_tile_init and av1_zero_above_context: the tile's symbols go to writer, and its above contexts start empty.
    internal void StartTile(RangeEncoder writer, int miRow, int miCol)
    {
        _writer = writer;
        _tileRow = miRow;
        _tileCol = miCol;
        Array.Clear(_abovePartition);
        _aboveTxfm.AsSpan().Fill(LargestTxSide);
    }

    // Whether the 4x4 row above r and the column left of c lie in the tile.
    internal bool Up(int r) => r > _tileRow;

    internal bool Left(int c) => c > _tileCol;

    // av1_zero_left_context, at the start of each superblock row.
    internal void StartSuperblockRow()
    {
        Array.Clear(_leftPartition);
        _leftTxfm.AsSpan().Fill(LargestTxSide);
    }

    // write_partition of a square block (8x8 to 64x64) at (r, c) in 4x4 units.
    internal void WritePartition(int r, int c, BlockSize size, PartitionType partition)
    {
        int halfBlock = BlockSizes.MiWidth(size) / 2;
        bool hasRows = r + halfBlock < _miRows;
        bool hasCols = c + halfBlock < _miCols;
        if (!hasRows && !hasCols)
            return;
        int bsl = BlockSizes.MiWidthLog2(size) - 1;
        int above = (_abovePartition[c] >> bsl) & 1;
        int left = (_leftPartition[r & (SuperblockMi - 1)] >> bsl) & 1;
        Span<ushort> cdf = _fc.PartitionCdf(left * 2 + above + bsl * 4);
        if (hasRows && hasCols)
            _writer.WriteSymbol((int)partition, cdf, size == BlockSize.Block8x8 ? 4 : 10);
        else if (hasCols)
            WriteSplitOrNot(
                cdf,
                partition,
                [
                    PartitionType.Vert,
                    PartitionType.Split,
                    PartitionType.HorzA,
                    PartitionType.VertA,
                    PartitionType.VertB,
                    PartitionType.Vert4,
                ]
            );
        else
            WriteSplitOrNot(
                cdf,
                partition,
                [
                    PartitionType.Horz,
                    PartitionType.Split,
                    PartitionType.HorzA,
                    PartitionType.HorzB,
                    PartitionType.VertA,
                    PartitionType.Horz4,
                ]
            );
    }

    // update_ext_partition_context of a square block coded PARTITION_NONE, _HORZ, _VERT, _HORZ_4, _VERT_4, or _SPLIT
    // at 8x8 (any other split leaves the contexts to its four blocks).
    internal void UpdatePartitionContext(int r, int c, BlockSize size, PartitionType partition)
    {
        if (partition == PartitionType.Split && size != BlockSize.Block8x8)
            return;
        if (partition is PartitionType.HorzA or PartitionType.HorzB or PartitionType.VertA or PartitionType.VertB)
            throw new NotSupportedException("The AV1 encoder codes no PARTITION_HORZ_A, _HORZ_B, _VERT_A or _VERT_B blocks.");
        BlockSize subsize = Subsize(size, partition);
        int n4 = BlockSizes.MiWidth(size);
        _abovePartition.AsSpan(c, n4).Fill((byte)(PartitionContextBase - BlockSizes.MiWidth(subsize)));
        _leftPartition.AsSpan(r & (SuperblockMi - 1), n4).Fill((byte)(PartitionContextBase - BlockSizes.MiHeight(subsize)));
    }

    // get_partition_subsize of a square block.
    internal static BlockSize Subsize(BlockSize size, PartitionType partition)
    {
        int w = BlockSizes.Width(size);
        int h = BlockSizes.Height(size);
        return partition switch
        {
            PartitionType.None => size,
            PartitionType.Horz or PartitionType.HorzA or PartitionType.HorzB => BlockSizes.FromSides(w, h / 2),
            PartitionType.Vert or PartitionType.VertA or PartitionType.VertB => BlockSizes.FromSides(w / 2, h),
            PartitionType.Split => BlockSizes.FromSides(w / 2, h / 2),
            PartitionType.Horz4 => BlockSizes.FromSides(w, h / 4),
            _ => BlockSizes.FromSides(w / 4, h),
        };
    }

    // write_mb_modes_kf, then write_selected_tx_size under TX_MODE_SELECT and set_txfm_ctxs: skip_txfm, the CDEF
    // index, the y mode with its neighbour contexts, the y angle delta, the uv mode, the CfL alphas, the uv angle
    // delta, filter intra and the transform depth.
    // The luma modes of the blocks above and left of (r, c) (DC_PRED where there is none) and the skip context
    // WriteBlock would code there.
    internal (PredictionMode Above, PredictionMode Left, int SkipContext) Neighbours(int r, int c)
    {
        bool up = Up(r);
        bool left = Left(c);
        Cell above = up ? _grid[(r - 1) * _miCols + c] : default;
        Cell leftCell = left ? _grid[r * _miCols + c - 1] : default;
        return (
            up ? above.Mode : PredictionMode.Dc,
            left ? leftCell.Mode : PredictionMode.Dc,
            (up && above.Skip ? 1 : 0) + (left && leftCell.Skip ? 1 : 0)
        );
    }

    // The bytes SaveContexts copies for a block n4 units wide: its above and left partition and transform size
    // contexts.
    internal static int ContextBytes(int n4) => 2 * (n4 + SuperblockMi);

    // av1_save_context's partition and transform size contexts of the square block at column c, n4 units wide (the
    // left contexts of the whole superblock row).
    internal void SaveContexts(int c, int n4, Span<byte> buffer)
    {
        _abovePartition.AsSpan(c, n4).CopyTo(buffer);
        _leftPartition.CopyTo(buffer[n4..]);
        _aboveTxfm.AsSpan(c, n4).CopyTo(buffer[(n4 + SuperblockMi)..]);
        _leftTxfm.CopyTo(buffer[(2 * n4 + SuperblockMi)..]);
    }

    // av1_restore_context's half for what SaveContexts copied.
    internal void RestoreContexts(int c, int n4, ReadOnlySpan<byte> buffer)
    {
        buffer[..n4].CopyTo(_abovePartition.AsSpan(c, n4));
        buffer.Slice(n4, SuperblockMi).CopyTo(_leftPartition);
        buffer.Slice(n4 + SuperblockMi, n4).CopyTo(_aboveTxfm.AsSpan(c, n4));
        buffer.Slice(2 * n4 + SuperblockMi, SuperblockMi).CopyTo(_leftTxfm);
    }

    // partition_plane_context of a square block of at least 8x8: the index of its partition CDF and costs.
    internal int PartitionContext(int r, int c, BlockSize size)
    {
        int bsl = BlockSizes.MiWidthLog2(size) - 1;
        int above = (_abovePartition[c] >> bsl) & 1;
        int left = (_leftPartition[r & (SuperblockMi - 1)] >> bsl) & 1;
        return left * 2 + above + bsl * 4;
    }

    // get_tx_size_context of a block at (r, c).
    internal int TxSizeContext(int r, int c, BlockSize size)
    {
        TxSize largest = MaxTxSize(size);
        int aboveTx = Up(r) && _aboveTxfm[c] >= TxSizes.Width(largest) ? 1 : 0;
        int leftTx = Left(c) && _leftTxfm[r & (SuperblockMi - 1)] >= TxSizes.Height(largest) ? 1 : 0;
        return aboveTx + leftTx;
    }

    // The sizes of the blocks above and left of (r, c), null where there is none.
    internal (BlockSize? Above, BlockSize? Left) NeighbourSizes(int r, int c) =>
        (Up(r) ? _grid[(r - 1) * _miCols + c].Size : null, Left(c) ? _grid[r * _miCols + c - 1].Size : null);

    // What WriteBlock records for the block's neighbours (the mode info grid and the transform size contexts),
    // without coding it: a dry run's encode_superblock.
    internal void RecordBlock(int r, int c, in BlockModeInfo mi)
    {
        int bw = BlockSizes.MiWidth(mi.Size);
        int bh = BlockSizes.MiHeight(mi.Size);
        var cell = new Cell
        {
            Size = mi.Size,
            Mode = mi.YMode,
            UvMode = mi.UvMode,
            Skip = mi.Skip,
        };
        for (int y = r; y < Math.Min(r + bh, _miRows); y++)
            _grid.AsSpan(y * _miCols + c, Math.Min(bw, _miCols - c)).Fill(cell);
        _aboveTxfm.AsSpan(c, bw).Fill((byte)TxSizes.Width(mi.TxSize));
        _leftTxfm.AsSpan(r & (SuperblockMi - 1), bh).Fill((byte)TxSizes.Height(mi.TxSize));
    }

    internal void WriteBlock(int r, int c, in BlockModeInfo mi)
    {
        BlockSize size = mi.Size;
        bool up = Up(r);
        bool left = Left(c);
        Cell above = up ? _grid[(r - 1) * _miCols + c] : default;
        Cell leftCell = left ? _grid[r * _miCols + c - 1] : default;
        int txContext = TxSizeContext(r, c, size);
        RecordBlock(r, c, mi);

        int skipContext = (up && above.Skip ? 1 : 0) + (left && leftCell.Skip ? 1 : 0);
        _writer.WriteSymbol(mi.Skip ? 1 : 0, _fc.SkipTxfmCdfs(skipContext), 2);
        WriteCdef(r, c, mi.Skip);

        PredictionMode aboveMode = up ? above.Mode : PredictionMode.Dc;
        PredictionMode leftMode = left ? leftCell.Mode : PredictionMode.Dc;
        _writer.WriteSymbol((int)mi.YMode, _fc.KfYCdf(ModeContext[(int)aboveMode], ModeContext[(int)leftMode]), 13);
        bool angleDeltas = UsesAngleDelta(size);
        if (angleDeltas && IntraPredictor.IsDirectional(mi.YMode))
            WriteAngleDelta(mi.YAngleDelta, mi.YMode);

        if (!_monochrome && IsChromaReference(r, c, size, _subX, _subY))
        {
            bool cflAllowed = CflAllowed(size, _lossless, _subX, _subY);
            _writer.WriteSymbol((int)mi.UvMode, _fc.UvModeCdf(cflAllowed ? 1 : 0, (int)mi.YMode), cflAllowed ? 14 : 13);
            if (mi.UvMode == UvPredictionMode.Cfl)
                WriteCflAlphas(mi.CflAlphaIndex, mi.CflAlphaSigns);
            PredictionMode uvIntra = UvIntraMode(mi.UvMode);
            if (angleDeltas && IntraPredictor.IsDirectional(uvIntra))
                WriteAngleDelta(mi.UvAngleDelta, uvIntra);
        }

        if (FilterIntraAllowed(mi.YMode, size))
        {
            _writer.WriteSymbol(mi.Filter is null ? 0 : 1, _fc.FilterIntraCdfs((int)size), 2);
            if (mi.Filter is FilterIntraMode filter)
                _writer.WriteSymbol((int)filter, _fc.FilterIntraModeCdf(), 5);
        }

        if (!_lossless && size > BlockSize.Block4x4)
        {
            int depth = TxDepth(mi.TxSize, size);
            _writer.WriteSymbol(depth, _fc.TxSizeCdf(TxSizeCategory(size), txContext), MaxTxDepth(size) + 1);
        }
    }

    // get_intra_edge_filter_type: whether the plane's above or left neighbour (xd->chroma_above_mbmi and
    // chroma_left_mbmi for chroma) predicts with a smooth mode.
    internal int EdgeFilterType(int r, int c, BlockSize size, int plane)
    {
        if (plane == 0)
        {
            bool aboveSmooth = Up(r) && IsSmooth(_grid[(r - 1) * _miCols + c].Mode);
            bool leftSmooth = Left(c) && IsSmooth(_grid[r * _miCols + c - 1].Mode);
            return aboveSmooth || leftSmooth ? 1 : 0;
        }

        bool upAvailable = _subY == 1 && BlockSizes.MiHeight(size) < 2 ? Up(r - 1) : Up(r);
        bool leftAvailable = _subX == 1 && BlockSizes.MiWidth(size) < 2 ? Left(c - 1) : Left(c);
        int baseRow = r - (r & _subY);
        int baseCol = c - (c & _subX);
        bool chromaAbove = upAvailable && IsSmooth(_grid[(baseRow - 1) * _miCols + baseCol + _subX].UvMode);
        bool chromaLeft = leftAvailable && IsSmooth(_grid[(baseRow + _subY) * _miCols + baseCol - 1].UvMode);
        return chromaAbove || chromaLeft ? 1 : 0;
    }

    // av1_write_tx_type of an intra luma transform in a frame without segmentation and with reduced_tx_set_used 0,
    // written where the transform has coefficients and its set has more than one type.
    internal static void WriteIntraTxType(
        RangeEncoder w,
        FrameContext fc,
        TxSize txSize,
        TxType txType,
        int intraDirection,
        int baseQIndex
    )
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(fc);
        ExtTxSet set = TxSizes.IntraSet(txSize);
        if (set == ExtTxSet.DctOnly || baseQIndex == 0)
            return;
        int squareIndex = System.Numerics.BitOperations.Log2((uint)Math.Min(TxSizes.Width(txSize), TxSizes.Height(txSize))) - 2;
        if (set == ExtTxSet.Dtt4Idtx)
            w.WriteSymbol(ExtTxIndexDtt4Idtx[(int)txType], fc.IntraExtTxCdf(2, squareIndex, intraDirection), 5);
        else
            w.WriteSymbol(ExtTxIndexDtt4Idtx1DDct[(int)txType], fc.IntraExtTxCdf(1, squareIndex, intraDirection), 7);
    }

    // av1_get_tx_type of an intra chroma transform: intra_mode_to_tx_type of the uv mode where its set allows it,
    // DCT_DCT in a lossless frame and at 32 or more.
    internal static TxType ChromaTxType(UvPredictionMode uvMode, TxSize txSize, bool lossless)
    {
        if (lossless)
            return TxType.DctDct;
        TxType type = UvIntraMode(uvMode) switch
        {
            PredictionMode.V or PredictionMode.D113 or PredictionMode.D67 or PredictionMode.SmoothV => TxType.AdstDct,
            PredictionMode.H or PredictionMode.D157 or PredictionMode.D203 or PredictionMode.SmoothH => TxType.DctAdst,
            PredictionMode.D135 or PredictionMode.Smooth or PredictionMode.Paeth => TxType.AdstAdst,
            _ => TxType.DctDct,
        };
        return TxSizes.Allows(TxSizes.IntraSet(txSize), type) ? type : TxType.DctDct;
    }

    // get_uv_mode: the intra mode a uv mode predicts with (DC_PRED for CfL).
    internal static PredictionMode UvIntraMode(UvPredictionMode uvMode) =>
        uvMode == UvPredictionMode.Cfl ? PredictionMode.Dc : (PredictionMode)uvMode;

    // is_chroma_reference: whether the block codes the chroma of its 8x8 area (the last of a sub-8x8 group does).
    internal static bool IsChromaReference(int r, int c, BlockSize size, int subX, int subY)
    {
        int bw = BlockSizes.MiWidth(size);
        int bh = BlockSizes.MiHeight(size);
        return ((r & 1) != 0 || (bh & 1) == 0 || subY == 0) && ((c & 1) != 0 || (bw & 1) == 0 || subX == 0);
    }

    // is_cfl_allowed: luma blocks of at most 32x32, and in a lossless frame only where the chroma block is 4x4.
    internal static bool CflAllowed(BlockSize size, bool lossless, int subX, int subY)
    {
        if (lossless)
            return BlockSizes.PlaneSize(size, subX, subY) == BlockSize.Block4x4;
        return BlockSizes.Width(size) <= 32 && BlockSizes.Height(size) <= 32;
    }

    // av1_use_angle_delta.
    internal static bool UsesAngleDelta(BlockSize size) => size >= BlockSize.Block8x8;

    // av1_filter_intra_allowed with enable_filter_intra on and no palette: DC_PRED blocks of at most 32x32.
    internal static bool FilterIntraAllowed(PredictionMode mode, BlockSize size) =>
        mode == PredictionMode.Dc && BlockSizes.Width(size) <= 32 && BlockSizes.Height(size) <= 32;

    // max_txsize_rect_lookup.
    internal static TxSize MaxTxSize(BlockSize size) =>
        size switch
        {
            BlockSize.Block4x4 => TxSize.Tx4x4,
            BlockSize.Block4x8 => TxSize.Tx4x8,
            BlockSize.Block8x4 => TxSize.Tx8x4,
            BlockSize.Block8x8 => TxSize.Tx8x8,
            BlockSize.Block8x16 => TxSize.Tx8x16,
            BlockSize.Block16x8 => TxSize.Tx16x8,
            BlockSize.Block16x16 => TxSize.Tx16x16,
            BlockSize.Block16x32 => TxSize.Tx16x32,
            BlockSize.Block32x16 => TxSize.Tx32x16,
            BlockSize.Block32x32 => TxSize.Tx32x32,
            BlockSize.Block32x64 => TxSize.Tx32x64,
            BlockSize.Block64x32 => TxSize.Tx64x32,
            BlockSize.Block4x16 => TxSize.Tx4x16,
            BlockSize.Block16x4 => TxSize.Tx16x4,
            BlockSize.Block8x32 => TxSize.Tx8x32,
            BlockSize.Block32x8 => TxSize.Tx32x8,
            BlockSize.Block16x64 => TxSize.Tx16x64,
            BlockSize.Block64x16 => TxSize.Tx64x16,
            _ => TxSize.Tx64x64,
        };

    // bsize_to_max_depth.
    internal static int MaxTxDepth(BlockSize size) =>
        size switch
        {
            BlockSize.Block4x4 => 0,
            BlockSize.Block4x8 or BlockSize.Block8x4 or BlockSize.Block8x8 => 1,
            _ => MaxDepth,
        };

    // The luma transform depth levels below the largest (sub_tx_size_map applied depth times).
    internal static TxSize LumaTxSize(BlockSize size, int depth)
    {
        TxSize txSize = MaxTxSize(size);
        for (int d = 0; d < depth; d++)
            txSize = TxSizes.Sub(txSize);
        return txSize;
    }

    // av1_get_max_uv_txsize.
    internal static TxSize ChromaTxSize(BlockSize size, int subX, int subY)
    {
        BlockSize plane =
            BlockSizes.PlaneSize(size, subX, subY)
            ?? throw new ArgumentException($"A {size} block has no chroma block at this subsampling.", nameof(size));
        return TxSizes.Adjusted(MaxTxSize(plane));
    }

    // tx_size_to_depth.
    internal static int TxDepth(TxSize txSize, BlockSize size)
    {
        TxSize current = MaxTxSize(size);
        int depth = 0;
        while (txSize != current)
        {
            if (depth == MaxTxDepth(size))
                throw new ArgumentException($"A {size} block cannot code a {txSize} transform.", nameof(txSize));
            depth++;
            current = TxSizes.Sub(current);
        }

        return depth;
    }

    // bsize_to_tx_size_cat.
    internal static int TxSizeCategory(BlockSize size) => TxSizeDepths[(int)size] - 1;

    // bsize_to_tx_size_cat's table.
    private static ReadOnlySpan<byte> TxSizeDepths => [0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4, 4, 4, 4, 2, 2, 3, 3, 4, 4];

    // intra_mode_context, by PREDICTION_MODE.
    internal static ReadOnlySpan<byte> ModeContext => [0, 1, 2, 3, 4, 4, 4, 4, 3, 0, 1, 2, 0];

    // av1_ext_tx_ind[EXT_TX_SET_DTT4_IDTX] and [EXT_TX_SET_DTT4_IDTX_1DDCT], by TX_TYPE.
    private static ReadOnlySpan<byte> ExtTxIndexDtt4Idtx => [1, 3, 4, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    private static ReadOnlySpan<byte> ExtTxIndexDtt4Idtx1DDct => [1, 5, 6, 4, 0, 0, 0, 0, 0, 0, 2, 3, 0, 0, 0, 0];

    internal static bool IsSmooth(PredictionMode mode) =>
        mode is PredictionMode.Smooth or PredictionMode.SmoothV or PredictionMode.SmoothH;

    internal static bool IsSmooth(UvPredictionMode mode) =>
        mode is UvPredictionMode.Smooth or UvPredictionMode.SmoothV or UvPredictionMode.SmoothH;

    // write_angle_delta.
    private void WriteAngleDelta(int angleDelta, PredictionMode mode) =>
        _writer.WriteSymbol(
            angleDelta + IntraPredictor.MaxAngleDelta,
            _fc.AngleDeltaCdf(mode - PredictionMode.V),
            2 * IntraPredictor.MaxAngleDelta + 1
        );

    // write_cfl_alphas: the joint sign, then each nonzero sign's magnitude.
    private void WriteCflAlphas(int alphaIndex, int jointSign)
    {
        _writer.WriteSymbol(jointSign, _fc.CflSignCdf(), ChromaFromLuma.JointSigns);
        if (ChromaFromLuma.SignU(jointSign) != 0)
            _writer.WriteSymbol(
                alphaIndex >> 4,
                _fc.CflAlphaCdf(ChromaFromLuma.ContextU(jointSign)),
                ChromaFromLuma.AlphabetSize
            );
        if (ChromaFromLuma.SignV(jointSign) != 0)
            _writer.WriteSymbol(
                alphaIndex & (ChromaFromLuma.AlphabetSize - 1),
                _fc.CflAlphaCdf(ChromaFromLuma.ContextV(jointSign)),
                ChromaFromLuma.AlphabetSize
            );
    }

    // write_cdef: the strength index of the 64x64 unit, once, on its first block that is not skipped (64x64
    // superblocks hold one unit each).
    private void WriteCdef(int r, int c, bool skip)
    {
        if (_lossless)
            return;
        if ((r & (SuperblockMi - 1)) == 0 && (c & (SuperblockMi - 1)) == 0)
            _cdefTransmitted = false;
        if (_cdefTransmitted || skip)
            return;
        if (_deferredCdef)
            _writer.WriteMarker((r / SuperblockMi) * _units + c / SuperblockMi);
        _cdefTransmitted = true;
    }

    // partition_gather_vert_alike and partition_gather_horz_alike, then aom_write_cdf of whether the block splits: the
    // gathered two-symbol CDF does not adapt.
    private void WriteSplitOrNot(ReadOnlySpan<ushort> cdf, PartitionType partition, ReadOnlySpan<PartitionType> gathered)
    {
        int probability = Cdf.ProbabilityTop;
        foreach (PartitionType element in gathered)
        {
            int e = (int)element;
            probability -= (e > 0 ? cdf[e - 1] : Cdf.ProbabilityTop) - cdf[e];
        }

        Span<ushort> split = [(ushort)(Cdf.ProbabilityTop - probability), 0, 0];
        _writer.WriteSymbol(partition == PartitionType.Split ? 1 : 0, split, 2);
    }
}
