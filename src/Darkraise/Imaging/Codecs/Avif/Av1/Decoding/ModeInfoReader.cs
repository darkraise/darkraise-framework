// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodemv.c, av1/decoder/decodeframe.c, av1/common/av1_common_int.h, av1/common/blockd.h, av1/common/pred_common.h, av1/common/cfl.h, av1/common/reconintra.h, av1/common/seg_common.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// MB_MODE_INFO of a block of an intra frame as the decoder reads it: the elements the encoder codes (Mode), and the
// position, partition, segment, quantizer index and loop filter deltas the later stages read.
internal class BlockInfo
{
    // FRAME_LF_COUNT.
    internal const int FrameLfCount = 4;

    private static readonly int[] s_noDeltaLf = new int[FrameLfCount];

    internal BlockModeInfo Mode;
    internal int MiRow;
    internal int MiCol;
    internal PartitionType Partition;
    internal int SegmentId;
    internal bool ChromaReference;

    // current_qindex: the frame's base qindex after the deltas read so far in the tile.
    internal int QIndex;

    // delta_lf_from_base, and delta_lf by loop filter (Y vertical, Y horizontal, U, V) under delta_lf_multi.
    internal int DeltaLfFromBase;
    internal int[] DeltaLf = s_noDeltaLf;

    // palette_mode_info: the luma and chroma palette sizes (0 without a palette) and palette_colors (Y, U and V, each
    // PALETTE_MAX_SIZE entries, in ascending order but for V), allocated only for a block with a palette.
    internal int YPaletteSize;
    internal int UvPaletteSize;
    internal ushort[]? PaletteColors;

    // use_intrabc; its displacement vector is Mv0: whole luma samples in 1/8 units, so multiples of 8.
    internal bool UseIntrabc;

    // ref_frame: 1 to 7 for LAST_FRAME to ALTREF_FRAME, 0 for INTRA_FRAME (as the second, inter-intra prediction) and
    // -1 for none.
    internal sbyte Ref0;
    internal sbyte Ref1 = -1;
    internal MotionVector Mv0;
    internal MotionVector Mv1;
    internal InterMode InterMode;
    internal MotionMode Motion;
    internal WarpModel? Warp;
    internal bool SkipMode;
    internal bool IsSegmentPredicted;

    // interp_filters, across and down.
    internal byte FilterX;
    internal byte FilterY;

    // ref_mv_idx, which only an encoder keeps: which of the candidates its mode takes.
    internal byte ListIndex;

    // comp_group_idx, compound_idx and interinter_comp; the wedge fields serve inter-intra prediction too.
    internal bool IsCompoundMasked;
    internal bool IsCompoundAverage = true;
    internal CompoundType Compound;
    internal InterIntraMode InterIntra;
    internal bool UsesWedge;
    internal byte WedgeIndex;
    internal bool WedgeSign;
    internal bool IsMaskInverse;

    // inter_tx_size of an inter block whose transforms were read by read_tx_size_vartx: each 4x4 unit's luma
    // transform, rows of the block's width in 4x4 units; null where every luma transform is Mode.TxSize.
    internal TxSize[]? InterTxSizes;

    // is_inter_block, has_second_ref and is_interintra_pred.
    internal bool IsInter => UseIntrabc || Ref0 > 0;
    internal bool IsCompound => Ref1 > 0;
    internal bool IsInterIntra => Ref0 > 0 && Ref1 == 0;
    internal int DvRow => Mv0.Row;
    internal int DvCol => Mv0.Col;

    // The luma transform covering the 4x4 unit at (row, col) of the block.
    internal TxSize LumaTxSize(int row, int col) =>
        InterTxSizes is null ? Mode.TxSize : InterTxSizes[row * BlockSizes.MiWidth(Mode.Size) + col];
}

// read_partition, read_intra_frame_mode_info and read_tx_size of one frame's tiles, with the contexts they read: the
// mode info grid, the segment map, the partition and transform size contexts, the CDEF indices, the tile's delta q
// and delta loop filter, each palette block's colors and color index maps (av1_decode_palette_tokens), and each intra
// block copy block's displacement vector and inter transform sizes (ModeInfoReader.Intrabc.cs).
internal sealed partial class ModeInfoReader
{
    // MAX_MIB_SIZE: a 128x128 superblock's side in 4x4 units.
    internal const int MaxMib = 32;

    // A CDEF unit's side (64 samples) in 4x4 units.
    private const int CdefUnitMi = 16;

    // tx_size_wide[TX_SIZES_LARGEST].
    private const byte LargestTxSide = 64;

    private const int PartitionContextBase = 32;

    private const int MaxQ = 255;

    private const int MaxLoopFilter = 63;

    // DELTA_Q_SMALL and DELTA_LF_SMALL; their CDFs have DELTA_Q_PROBS + 1 = 4 symbols.
    private const int DeltaSmall = 3;

    private const int DeltaSymbols = 4;

    // SEG_LVL_SKIP.
    private const int SegmentSkip = 6;

    // PALETTE_MAX_SIZE, PALETTE_MIN_SIZE and PALETTE_SIZES.
    internal const int PaletteMaxSize = 8;
    private const int PaletteMinSize = 2;
    private const int PaletteSizes = 7;

    // A palette block's largest plane block: 64x64.
    private const int ColorMapSide = 64;

    // av1_palette_color_index_context_lookup, by the hash of the three neighbours' scores.
    private static ReadOnlySpan<sbyte> ColorContextLookup => [-1, -1, 0, -1, -1, 4, 3, 2, 1];

    private readonly SequenceHeader _sequence;
    private readonly FrameHeader _header;
    private readonly int _miRows;
    private readonly int _miCols;
    private readonly int _subX;
    private readonly int _subY;
    private readonly bool _monochrome;
    private readonly BlockSize _superblock;
    private readonly int _superblockMi;
    private readonly BlockInfo?[] _grid;
    private readonly byte[] _segmentMap;
    private readonly sbyte[] _cdef;
    private readonly int _cdefCols;
    private readonly byte[] _abovePartition;
    private readonly byte[] _leftPartition = new byte[MaxMib];
    private readonly byte[] _aboveTxfm;
    private readonly byte[] _leftTxfm = new byte[MaxMib];
    private readonly bool[] _cdefTransmitted = new bool[4];
    private readonly int[] _deltaLf = new int[BlockInfo.FrameLfCount];

    // xd->plane[0].color_index_map and xd->plane[1]'s: the current block's luma and chroma color indices, rows of
    // _colorMapWidth[plane].
    private readonly byte[][] _colorMaps = [new byte[ColorMapSide * ColorMapSide], new byte[ColorMapSide * ColorMapSide]];
    private readonly int[] _colorMapWidth = new int[2];
    private RangeDecoder? _reader;
    private FrameContext? _fc;
    private int _tileRow;
    private int _tileCol;
    private int _tileRowEnd;
    private int _tileColEnd;
    private int _currentQIndex;
    private int _deltaLfFromBase;

    internal ModeInfoReader(SequenceHeader sequence, FrameHeader header, FrameReferences? references = null)
    {
        _references = references;
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(header);
        _sequence = sequence;
        _header = header;
        _miRows = header.MiRows;
        _miCols = header.MiCols;
        _subX = sequence.SubsamplingX;
        _subY = sequence.SubsamplingY;
        _monochrome = sequence.MonoChrome;
        _superblock = sequence.Use128x128Superblock ? BlockSize.Block128x128 : BlockSize.Block64x64;
        _superblockMi = BlockSizes.MiWidth(_superblock);
        int alignedCols = (_miCols + MaxMib - 1) & ~(MaxMib - 1);
        long units = (long)_miRows * _miCols;
        AllocationHook.Report(units * IntPtr.Size);
        _grid = new BlockInfo?[units];
        _segmentMap = AllocationHook.Allocate<byte>((long)_miRows * _miCols);
        _cdefCols = (_miCols + CdefUnitMi - 1) / CdefUnitMi;
        _cdef = AllocationHook.Allocate<sbyte>((long)((_miRows + CdefUnitMi - 1) / CdefUnitMi) * _cdefCols);
        _cdef.AsSpan().Fill(-1);
        _abovePartition = AllocationHook.Allocate<byte>(alignedCols);
        _aboveTxfm = AllocationHook.Allocate<byte>(alignedCols);
        if (header.IsInter)
            Motion = new MotionField(sequence, header);
    }

    // A reader of another tile of the frame of one, or of other superblock rows of the same tiles, which has their
    // contexts above.
    internal ModeInfoReader(ModeInfoReader other, bool sharesAbove = false)
    {
        _references = other._references;
        _sequence = other._sequence;
        _header = other._header;
        _miRows = other._miRows;
        _miCols = other._miCols;
        _subX = other._subX;
        _subY = other._subY;
        _monochrome = other._monochrome;
        _superblock = other._superblock;
        _superblockMi = other._superblockMi;
        _grid = other._grid;
        _segmentMap = other._segmentMap;
        _cdefCols = other._cdefCols;
        _cdef = other._cdef;
        _abovePartition = sharesAbove ? other._abovePartition : AllocationHook.Allocate<byte>(other._abovePartition.Length);
        _aboveTxfm = sharesAbove ? other._aboveTxfm : AllocationHook.Allocate<byte>(other._aboveTxfm.Length);
        Motion = other.Motion;
    }

    // The motion of an inter frame, for the frames behind it.
    internal MotionField? Motion { get; }

    internal BlockSize Superblock => _superblock;

    // The block covering the 4x4 unit at (r, c), null before it is read.
    internal BlockInfo? Block(int r, int c) => _grid[r * _miCols + c];

    // cur_frame->seg_map: each 4x4 unit's segment.
    internal ReadOnlySpan<byte> SegmentMap => _segmentMap;

    // The segments for the frames behind this one, null where all are 0.
    internal byte[]? Segments => _header.SegmentationEnabled ? _segmentMap : null;

    // cdef_strength of each 64x64 unit in raster order, -1 where every block of the unit is skipped.
    internal ReadOnlySpan<sbyte> CdefIndices => _cdef;

    // The color index map of the block read last, for its luma (mapPlane 0) or chroma (1) palette, and its row
    // length: the plane block's width, at least 4.
    internal ReadOnlySpan<byte> ColorMap(int mapPlane) => _colorMaps[mapPlane];

    internal int ColorMapWidth(int mapPlane) => _colorMapWidth[mapPlane];

    // Whether the 4x4 row above r and the column left of c lie in the tile (up_available and left_available).
    internal bool Up(int r) => r > _tileRow;

    internal bool Left(int c) => c > _tileCol;

    // get_intra_edge_filter_type for the block at (r, c): whether the plane's above or left neighbour (for chroma,
    // set_mi_row_col's chroma_above_mbmi and chroma_left_mbmi, the chroma references of the 8x8 groups above and to
    // the left) predicts with a smooth mode.
    internal int EdgeFilterType(int r, int c, BlockSize size, int plane)
    {
        if (plane == 0)
        {
            bool aboveSmooth = Up(r) && ModeInfoWriter.IsSmooth(_grid[(r - 1) * _miCols + c]!.Mode.YMode);
            bool leftSmooth = Left(c) && ModeInfoWriter.IsSmooth(_grid[r * _miCols + c - 1]!.Mode.YMode);
            return aboveSmooth || leftSmooth ? 1 : 0;
        }

        bool upAvailable = _subY == 1 && BlockSizes.MiHeight(size) < 2 ? Up(r - 1) : Up(r);
        bool leftAvailable = _subX == 1 && BlockSizes.MiWidth(size) < 2 ? Left(c - 1) : Left(c);
        int baseRow = r - (r & _subY);
        int baseCol = c - (c & _subX);
        bool chromaAbove = upAvailable && ModeInfoWriter.IsSmooth(_grid[(baseRow - 1) * _miCols + baseCol + _subX]!.Mode.UvMode);
        bool chromaLeft = leftAvailable && ModeInfoWriter.IsSmooth(_grid[(baseRow + _subY) * _miCols + baseCol - 1]!.Mode.UvMode);
        return chromaAbove || chromaLeft ? 1 : 0;
    }

    // av1_tile_init, av1_zero_above_context and av1_reset_loop_filter_delta, with the tile's current_base_qindex: the
    // tile's first 4x4 row and column and the row and column past its last.
    internal void StartTile(RangeDecoder reader, FrameContext fc, int miRow, int miCol, int miRowEnd, int miColEnd)
    {
        _reader = reader;
        _fc = fc;
        _tileRow = miRow;
        _tileCol = miCol;
        _tileRowEnd = miRowEnd;
        _tileColEnd = miColEnd;
        Array.Clear(_abovePartition);
        _aboveTxfm.AsSpan().Fill(LargestTxSide);
        _currentQIndex = _header.BaseQIdx;
        _deltaLfFromBase = 0;
        Array.Clear(_deltaLf);
    }

    // av1_zero_left_context's partition and transform size halves.
    internal void StartSuperblockRow()
    {
        Array.Clear(_leftPartition);
        _leftTxfm.AsSpan().Fill(LargestTxSide);
    }

    // read_partition of a square block of at least 8x8 at (r, c).
    internal PartitionType ReadPartition(int r, int c, BlockSize size, bool hasRows, bool hasCols)
    {
        if (!hasRows && !hasCols)
            return PartitionType.Split;
        Span<ushort> cdf = _fc!.PartitionCdf(PartitionContext(r, c, size));
        if (hasRows && hasCols)
            return (PartitionType)_reader!.ReadSymbol(cdf, PartitionCount(size));
        Span<ushort> gathered = [SplitWord(cdf, size, hasCols), 0, 0];
        bool split = _reader!.ReadSymbol(gathered, 2) != 0;
        return split ? PartitionType.Split
            : hasCols ? PartitionType.Horz
            : PartitionType.Vert;
    }

    // partition_plane_context.
    internal int PartitionContext(int r, int c, BlockSize size)
    {
        int bsl = BlockSizes.MiWidthLog2(size) - 1;
        int above = (_abovePartition[c] >> bsl) & 1;
        int left = (_leftPartition[r & (MaxMib - 1)] >> bsl) & 1;
        return left * 2 + above + bsl * 4;
    }

    // partition_cdf_length.
    internal static int PartitionCount(BlockSize size) =>
        size == BlockSize.Block8x8 ? 4
        : size == BlockSize.Block128x128 ? 8
        : 10;

    // partition_gather_vert_alike and partition_gather_horz_alike: the first word of the gathered two-symbol CDF, which
    // does not adapt, of a block that reaches past the last row (hasCols) or column.
    internal static ushort SplitWord(ReadOnlySpan<ushort> cdf, BlockSize size, bool hasCols)
    {
        ReadOnlySpan<PartitionType> vertical =
        [
            PartitionType.Vert,
            PartitionType.Split,
            PartitionType.HorzA,
            PartitionType.VertA,
            PartitionType.VertB,
            PartitionType.Vert4,
        ];
        ReadOnlySpan<PartitionType> horizontal =
        [
            PartitionType.Horz,
            PartitionType.Split,
            PartitionType.HorzA,
            PartitionType.HorzB,
            PartitionType.VertA,
            PartitionType.Horz4,
        ];
        int probability = Cdf.ProbabilityTop;
        foreach (PartitionType element in hasCols ? vertical : horizontal)
        {
            if (size == BlockSize.Block128x128 && element is PartitionType.Horz4 or PartitionType.Vert4)
                continue;
            int e = (int)element;
            probability -= (e > 0 ? cdf[e - 1] : Cdf.ProbabilityTop) - cdf[e];
        }

        return (ushort)(Cdf.ProbabilityTop - probability);
    }

    // get_partition_subsize of a square block, null where libaom has BLOCK_INVALID.
    internal static BlockSize? Subsize(BlockSize size, PartitionType partition)
    {
        int w = BlockSizes.Width(size);
        int h = BlockSizes.Height(size);
        (int sw, int sh) = partition switch
        {
            PartitionType.None => (w, h),
            PartitionType.Horz or PartitionType.HorzA or PartitionType.HorzB => (w, h / 2),
            PartitionType.Vert or PartitionType.VertA or PartitionType.VertB => (w / 2, h),
            PartitionType.Split => (w / 2, h / 2),
            PartitionType.Horz4 => (w, h / 4),
            _ => (w / 4, h),
        };
        for (int i = 0; i < BlockSizes.Count; i++)
        {
            var candidate = (BlockSize)i;
            if (BlockSizes.Width(candidate) == sw && BlockSizes.Height(candidate) == sh)
                return candidate;
        }

        return null;
    }

    // update_ext_partition_context.
    internal void UpdatePartitionContext(int r, int c, BlockSize subsize, BlockSize size, PartitionType partition)
    {
        if (size < BlockSize.Block8x8)
            return;
        int hbs = BlockSizes.MiWidth(size) / 2;
        BlockSize split = Subsize(size, PartitionType.Split)!.Value;
        switch (partition)
        {
            case PartitionType.Split when size != BlockSize.Block8x8:
                break;
            case PartitionType.HorzA:
                Update(r, c, split, subsize);
                Update(r + hbs, c, subsize, subsize);
                break;
            case PartitionType.HorzB:
                Update(r, c, subsize, subsize);
                Update(r + hbs, c, split, subsize);
                break;
            case PartitionType.VertA:
                Update(r, c, split, subsize);
                Update(r, c + hbs, subsize, subsize);
                break;
            case PartitionType.VertB:
                Update(r, c, subsize, subsize);
                Update(r, c + hbs, split, subsize);
                break;
            default:
                Update(r, c, subsize, size);
                break;
        }
    }

    // set_offsets, read_intra_frame_mode_info and parse_decode_block's read_tx_size and set_txfm_ctxs for the block at
    // (r, c); an intra block copy block returns after read_intrabc_info with its inter transform sizes.
    internal BlockInfo ReadBlock(int r, int c, BlockSize size, PartitionType partition)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int bw = BlockSizes.MiWidth(size);
        int bh = BlockSizes.MiHeight(size);
        int xMis = Math.Min(bw, _miCols - c);
        int yMis = Math.Min(bh, _miRows - r);
        bool up = Up(r);
        bool left = Left(c);
        BlockInfo? above = up ? _grid[(r - 1) * _miCols + c] : null;
        BlockInfo? leftBlock = left ? _grid[r * _miCols + c - 1] : null;
        var block = new BlockInfo
        {
            MiRow = r,
            MiCol = c,
            Partition = partition,
            ChromaReference = ModeInfoWriter.IsChromaReference(r, c, size, _subX, _subY),
        };
        block.Mode.Size = size;
        for (int y = 0; y < yMis; y++)
            _grid.AsSpan((r + y) * _miCols + c, xMis).Fill(block);

        if (_header.IsInter)
        {
            ReadInterFrameBlock(block, xMis, yMis, above, leftBlock);
            Motion!.Record(block, xMis, yMis);
            return block;
        }

        if (_header.SegIdPreSkip)
            block.SegmentId = ReadSegmentId(r, c, xMis, yMis, skip: false);
        block.Mode.Skip = ReadSkip(block.SegmentId, above, leftBlock);
        if (!_header.SegIdPreSkip)
            block.SegmentId = ReadSegmentId(r, c, xMis, yMis, block.Mode.Skip);
        ReadCdef(r, c, xMis, yMis, block.Mode.Skip);
        ReadDeltaQ(block, r, c);
        block.QIndex = _currentQIndex;

        bool lossless = _header.Lossless[block.SegmentId];
        if (_header.AllowIntrabc && reader.ReadSymbol(fc.IntrabcCdf(), 2) != 0)
        {
            block.UseIntrabc = true;
            block.Mode.YMode = PredictionMode.Dc;
            block.Mode.UvMode = UvPredictionMode.Dc;
            ReadDisplacement(block);
            ReadInterTxSize(block, lossless);
            return block;
        }

        PredictionMode aboveMode = above?.Mode.YMode ?? PredictionMode.Dc;
        PredictionMode leftMode = leftBlock?.Mode.YMode ?? PredictionMode.Dc;
        block.Mode.YMode = (PredictionMode)
            reader.ReadSymbol(
                fc.KfYCdf(ModeInfoWriter.ModeContext[(int)aboveMode], ModeInfoWriter.ModeContext[(int)leftMode]),
                13
            );
        ReadIntraModes(block, lossless, above, leftBlock);
        return block;
    }

    // read_intra_frame_mode_info and read_intra_block_mode_info behind the luma mode, the palettes' color indices and
    // the transform size.
    private void ReadIntraModes(BlockInfo block, bool lossless, BlockInfo? above, BlockInfo? leftBlock)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int r = block.MiRow;
        int c = block.MiCol;
        BlockSize size = block.Mode.Size;
        bool angleDeltas = ModeInfoWriter.UsesAngleDelta(size);
        if (angleDeltas && IntraPredictor.IsDirectional(block.Mode.YMode))
            block.Mode.YAngleDelta = ReadAngleDelta(block.Mode.YMode);

        if (!_monochrome && block.ChromaReference)
        {
            bool cflAllowed = ModeInfoWriter.CflAllowed(size, lossless, _subX, _subY);
            block.Mode.UvMode = (UvPredictionMode)
                reader.ReadSymbol(fc.UvModeCdf(cflAllowed ? 1 : 0, (int)block.Mode.YMode), cflAllowed ? 14 : 13);
            if (block.Mode.UvMode == UvPredictionMode.Cfl)
                (block.Mode.CflAlphaIndex, block.Mode.CflAlphaSigns) = ReadCflAlphas();
            PredictionMode uvIntra = ModeInfoWriter.UvIntraMode(block.Mode.UvMode);
            if (angleDeltas && IntraPredictor.IsDirectional(uvIntra))
                block.Mode.UvAngleDelta = ReadAngleDelta(uvIntra);
        }

        if (AllowsPalette(size))
            ReadPaletteModeInfo(block, size, r, above, leftBlock);

        if (
            _sequence.EnableFilterIntra
            && block.Mode.YMode == PredictionMode.Dc
            && block.YPaletteSize == 0
            && BlockSizes.Width(size) <= 32
            && BlockSizes.Height(size) <= 32
            && reader.ReadSymbol(fc.FilterIntraCdfs((int)size), 2) != 0
        )
            block.Mode.Filter = (FilterIntraMode)reader.ReadSymbol(fc.FilterIntraModeCdf(), 5);

        // av1_visit_palette with av1_decode_palette_tokens, before the transform size.
        if (block.YPaletteSize > 0)
            ReadColorMap(block, 0, r, c);
        if (block.UvPaletteSize > 0)
            ReadColorMap(block, 1, r, c);

        block.Mode.TxSize = ReadTxSize(r, c, size, lossless, above, leftBlock);
        SetTxContexts(block, TxSizes.Width(block.Mode.TxSize), TxSizes.Height(block.Mode.TxSize));
    }

    // update_partition_context: the above contexts across extent's width and the left contexts down its height take
    // the values of size.
    private void Update(int r, int c, BlockSize size, BlockSize extent)
    {
        _abovePartition.AsSpan(c, BlockSizes.MiWidth(extent)).Fill((byte)(PartitionContextBase - BlockSizes.MiWidth(size)));
        _leftPartition
            .AsSpan(r & (MaxMib - 1), BlockSizes.MiHeight(extent))
            .Fill((byte)(PartitionContextBase - BlockSizes.MiHeight(size)));
    }

    // read_intra_segment_id: the segment read against av1_get_spatial_seg_pred's prediction, or the prediction itself
    // when skip, stored for the block's 4x4 units.
    private int ReadSegmentId(int r, int c, int xMis, int yMis, bool skip)
    {
        if (!_header.SegmentationEnabled)
            return 0;
        bool up = Up(r);
        bool left = Left(c);
        int upLeft = up && left ? _segmentMap[(r - 1) * _miCols + c - 1] : -1;
        int above = up ? _segmentMap[(r - 1) * _miCols + c] : -1;
        int leftId = left ? _segmentMap[r * _miCols + c - 1] : -1;
        int cdfIndex =
            upLeft < 0 ? 0
            : upLeft == above && upLeft == leftId ? 2
            : upLeft == above || upLeft == leftId || above == leftId ? 1
            : 0;
        int prediction =
            above < 0 ? Math.Max(leftId, 0)
            : leftId < 0 ? above
            : upLeft == above ? above
            : leftId;

        int segment = prediction;
        if (!skip)
        {
            int coded = _reader!.ReadSymbol(_fc!.SegSpatialPredSegCdf(cdfIndex), FrameHeader.MaxSegments);
            segment = NegDeinterleave(coded, prediction, _header.LastActiveSegId + 1);
            if (segment < 0 || segment > _header.LastActiveSegId)
                throw new MalformedFileException("An AV1 block's segment_id is past the last active segment.");
        }

        for (int y = 0; y < yMis; y++)
            _segmentMap.AsSpan((r + y) * _miCols + c, xMis).Fill((byte)segment);
        return segment;
    }

    // av1_neg_deinterleave.
    internal static int NegDeinterleave(int diff, int reference, int max)
    {
        if (reference == 0)
            return diff;
        if (reference >= max - 1)
            return max - diff - 1;
        if (2 * reference < max)
        {
            if (diff <= 2 * reference)
                return (diff & 1) != 0 ? reference + ((diff + 1) >> 1) : reference - (diff >> 1);
            return diff;
        }

        if (diff <= 2 * (max - reference - 1))
            return (diff & 1) != 0 ? reference + ((diff + 1) >> 1) : reference - (diff >> 1);
        return max - (diff + 1);
    }

    // read_skip_txfm.
    private bool ReadSkip(int segment, BlockInfo? above, BlockInfo? left)
    {
        if (_header.SegmentationEnabled && _header.FeatureEnabled[segment, SegmentSkip])
            return true;
        return _reader!.ReadSymbol(_fc!.SkipTxfmCdfs(SkipContext(above, left)), 2) != 0;
    }

    // av1_get_skip_txfm_context.
    internal static int SkipContext(BlockInfo? above, BlockInfo? left) =>
        (above?.Mode.Skip == true ? 1 : 0) + (left?.Mode.Skip == true ? 1 : 0);

    // read_cdef: the strength index of each 64x64 unit, on its first block that is not skipped. A block wider or taller
    // than 64 samples gives its index to every unit it covers, as the spec's loop and dav1d's decode.c do.
    private void ReadCdef(int r, int c, int xMis, int yMis, bool skip)
    {
        if (_header.CodedLossless || _header.AllowIntrabc)
            return;
        int mask = _superblockMi - 1;
        if ((r & mask) == 0 && (c & mask) == 0)
            Array.Clear(_cdefTransmitted);
        int index =
            _superblock == BlockSize.Block128x128 ? ((c & CdefUnitMi) != 0 ? 1 : 0) + 2 * ((r & CdefUnitMi) != 0 ? 1 : 0) : 0;
        if (_cdefTransmitted[index] || skip)
            return;
        sbyte strength = (sbyte)_reader!.ReadLiteral(_header.CdefBits);
        for (int y = r; y < r + yMis; y += CdefUnitMi)
        {
            for (int x = c; x < c + xMis; x += CdefUnitMi)
            {
                _cdef[(y / CdefUnitMi) * _cdefCols + x / CdefUnitMi] = strength;
                if (_superblock == BlockSize.Block128x128)
                    _cdefTransmitted[((x & CdefUnitMi) != 0 ? 1 : 0) + 2 * ((y & CdefUnitMi) != 0 ? 1 : 0)] = true;
            }
        }

        _cdefTransmitted[index] = true;
    }

    // read_delta_q_params: the tile's current_base_qindex, then its delta loop filter levels.
    private void ReadDeltaQ(BlockInfo block, int r, int c)
    {
        if (!_header.DeltaQPresent)
            return;
        BlockSize size = block.Mode.Size;
        bool skip = block.Mode.Skip;
        int delta = ReadDelta(_fc!.DeltaQCdf(), r, c, size, skip);
        _currentQIndex = Math.Clamp(_currentQIndex + (delta << _header.DeltaQResLog2), 1, MaxQ);
        if (!_header.DeltaLfPresent)
            return;
        if (_header.DeltaLfMulti)
        {
            int count = _sequence.NumPlanes > 1 ? BlockInfo.FrameLfCount : BlockInfo.FrameLfCount - 2;
            block.DeltaLf = new int[BlockInfo.FrameLfCount];
            for (int i = 0; i < count; i++)
            {
                int level = _deltaLf[i] + (ReadDelta(_fc!.DeltaLfMultiCdf(i), r, c, size, skip) << _header.DeltaLfResLog2);
                block.DeltaLf[i] = _deltaLf[i] = Math.Clamp(level, -MaxLoopFilter, MaxLoopFilter);
            }
        }
        else
        {
            int level = _deltaLfFromBase + (ReadDelta(_fc!.DeltaLfCdf(), r, c, size, skip) << _header.DeltaLfResLog2);
            block.DeltaLfFromBase = _deltaLfFromBase = Math.Clamp(level, -MaxLoopFilter, MaxLoopFilter);
        }
    }

    // read_delta_qindex and read_delta_lflevel: coded on a superblock's first block unless it is a skipped block of
    // the superblock's size.
    private int ReadDelta(Span<ushort> cdf, int r, int c, BlockSize size, bool skip)
    {
        int mask = _superblockMi - 1;
        if ((r & mask) != 0 || (c & mask) != 0 || (size == _superblock && skip))
            return 0;
        RangeDecoder reader = _reader!;
        int abs = reader.ReadSymbol(cdf, DeltaSymbols);
        if (abs >= DeltaSmall)
        {
            int remainingBits = reader.ReadLiteral(3) + 1;
            abs = reader.ReadLiteral(remainingBits) + (1 << remainingBits) + 1;
        }

        bool negative = abs == 0 || reader.ReadBit() != 0;
        return negative ? -abs : abs;
    }

    private int ReadAngleDelta(PredictionMode mode) =>
        _reader!.ReadSymbol(_fc!.AngleDeltaCdf(mode - PredictionMode.V), 2 * IntraPredictor.MaxAngleDelta + 1)
        - IntraPredictor.MaxAngleDelta;

    // read_cfl_alphas: the joint sign, then each nonzero sign's magnitude.
    private (int AlphaIndex, int JointSign) ReadCflAlphas()
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int jointSign = reader.ReadSymbol(fc.CflSignCdf(), ChromaFromLuma.JointSigns);
        int index = 0;
        if (ChromaFromLuma.SignU(jointSign) != 0)
            index = reader.ReadSymbol(fc.CflAlphaCdf(ChromaFromLuma.ContextU(jointSign)), ChromaFromLuma.AlphabetSize) << 4;
        if (ChromaFromLuma.SignV(jointSign) != 0)
            index += reader.ReadSymbol(fc.CflAlphaCdf(ChromaFromLuma.ContextV(jointSign)), ChromaFromLuma.AlphabetSize);
        return (index, jointSign);
    }

    // av1_allow_palette; sb_type >= BLOCK_8X8 compares BLOCK_SIZE values, so 4x16 and 16x4 pass it.
    private bool AllowsPalette(BlockSize size) =>
        _header.AllowScreenContentTools
        && BlockSizes.Width(size) <= 64
        && BlockSizes.Height(size) <= 64
        && size >= BlockSize.Block8x8;

    // read_palette_mode_info: each palette's use flag (in the context of the neighbours' palettes), its size and its
    // colors.
    private void ReadPaletteModeInfo(BlockInfo block, BlockSize size, int r, BlockInfo? above, BlockInfo? left)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int sizeContext = System.Numerics.BitOperations.Log2((uint)(BlockSizes.Width(size) * BlockSizes.Height(size))) - 6;
        if (block.Mode.YMode == PredictionMode.Dc)
        {
            int context = (above?.YPaletteSize > 0 ? 1 : 0) + (left?.YPaletteSize > 0 ? 1 : 0);
            if (reader.ReadSymbol(fc.PaletteYModeCdf(sizeContext, context), 2) != 0)
            {
                block.YPaletteSize = reader.ReadSymbol(fc.PaletteYSizeCdf(sizeContext), PaletteSizes) + PaletteMinSize;
                block.PaletteColors = new ushort[3 * PaletteMaxSize];
                ReadLumaColors(block, r, above, left);
            }
        }

        if (
            _sequence.NumPlanes > 1
            && block.Mode.UvMode == UvPredictionMode.Dc
            && block.ChromaReference
            && reader.ReadSymbol(fc.PaletteUvModeCdf(block.YPaletteSize > 0 ? 1 : 0), 2) != 0
        )
        {
            block.UvPaletteSize = reader.ReadSymbol(fc.PaletteUvSizeCdf(sizeContext), PaletteSizes) + PaletteMinSize;
            block.PaletteColors ??= new ushort[3 * PaletteMaxSize];
            ReadChromaColors(block, r, above, left);
        }
    }

    // read_palette_colors_y: colors taken from the neighbours' cache, then the rest in ascending deltas, merged.
    private void ReadLumaColors(BlockInfo block, int r, BlockInfo? above, BlockInfo? left)
    {
        RangeDecoder reader = _reader!;
        int bitDepth = _sequence.BitDepth;
        int n = block.YPaletteSize;
        Span<ushort> colors = block.PaletteColors.AsSpan(0, n);
        Span<ushort> cache = stackalloc ushort[2 * PaletteMaxSize];
        Span<ushort> cached = stackalloc ushort[PaletteMaxSize];
        int cacheCount = PaletteCache(r, above, left, 0, cache);
        int index = 0;
        for (int i = 0; i < cacheCount && index < n; i++)
        {
            if (reader.ReadBit() != 0)
                cached[index++] = cache[i];
        }

        if (index == n)
        {
            cached[..n].CopyTo(colors);
            return;
        }

        int cachedCount = index;
        colors[index++] = (ushort)reader.ReadLiteral(bitDepth);
        if (index < n)
        {
            int bits = bitDepth - 3 + reader.ReadLiteral(2);
            int range = (1 << bitDepth) - colors[index - 1] - 1;
            for (; index < n; index++)
            {
                int delta = reader.ReadLiteral(bits) + 1;
                colors[index] = (ushort)Math.Clamp(colors[index - 1] + delta, 0, (1 << bitDepth) - 1);
                range -= colors[index] - colors[index - 1];
                bits = Math.Min(bits, CeilLog2(range));
            }
        }

        MergeColors(colors, cached, cachedCount);
    }

    // read_palette_colors_uv: U as luma's colors are read (deltas from 0), then V raw or as wrapped signed deltas.
    private void ReadChromaColors(BlockInfo block, int r, BlockInfo? above, BlockInfo? left)
    {
        RangeDecoder reader = _reader!;
        int bitDepth = _sequence.BitDepth;
        int n = block.UvPaletteSize;
        Span<ushort> u = block.PaletteColors.AsSpan(PaletteMaxSize, n);
        Span<ushort> cache = stackalloc ushort[2 * PaletteMaxSize];
        Span<ushort> cached = stackalloc ushort[PaletteMaxSize];
        int cacheCount = PaletteCache(r, above, left, 1, cache);
        int index = 0;
        for (int i = 0; i < cacheCount && index < n; i++)
        {
            if (reader.ReadBit() != 0)
                cached[index++] = cache[i];
        }

        if (index == n)
        {
            cached[..n].CopyTo(u);
        }
        else
        {
            int cachedCount = index;
            u[index++] = (ushort)reader.ReadLiteral(bitDepth);
            if (index < n)
            {
                int bits = bitDepth - 3 + reader.ReadLiteral(2);
                int range = (1 << bitDepth) - u[index - 1];
                for (; index < n; index++)
                {
                    int delta = reader.ReadLiteral(bits);
                    u[index] = (ushort)Math.Clamp(u[index - 1] + delta, 0, (1 << bitDepth) - 1);
                    range -= u[index] - u[index - 1];
                    bits = Math.Min(bits, CeilLog2(range));
                }
            }

            MergeColors(u, cached, cachedCount);
        }

        Span<ushort> v = block.PaletteColors.AsSpan(2 * PaletteMaxSize, n);
        if (reader.ReadBit() != 0)
        {
            int maxValue = 1 << bitDepth;
            int bits = bitDepth - 4 + reader.ReadLiteral(2);
            v[0] = (ushort)reader.ReadLiteral(bitDepth);
            for (int i = 1; i < n; i++)
            {
                int delta = reader.ReadLiteral(bits);
                if (delta != 0 && reader.ReadBit() != 0)
                    delta = -delta;
                int value = v[i - 1] + delta;
                if (value < 0)
                    value += maxValue;
                if (value >= maxValue)
                    value -= maxValue;
                v[i] = (ushort)value;
            }
        }
        else
        {
            for (int i = 0; i < n; i++)
                v[i] = (ushort)reader.ReadLiteral(bitDepth);
        }
    }

    // av1_get_palette_cache: the above and left blocks' colors of the plane's palette merged in ascending order, a
    // value equal to the one before it dropped; the above block counts only inside the 64-row superblock row.
    private static int PaletteCache(int r, BlockInfo? above, BlockInfo? left, int plane, Span<ushort> cache)
    {
        BlockInfo? aboveBlock = (r * 4) % 64 != 0 ? above : null;
        int aboveCount =
            aboveBlock is null ? 0
            : plane == 0 ? aboveBlock.YPaletteSize
            : aboveBlock.UvPaletteSize;
        int leftCount =
            left is null ? 0
            : plane == 0 ? left.YPaletteSize
            : left.UvPaletteSize;
        if (aboveCount == 0 && leftCount == 0)
            return 0;
        int aboveIndex = plane * PaletteMaxSize;
        int leftIndex = plane * PaletteMaxSize;
        ReadOnlySpan<ushort> aboveColors = aboveBlock?.PaletteColors;
        ReadOnlySpan<ushort> leftColors = left?.PaletteColors;
        int n = 0;
        while (aboveCount > 0 && leftCount > 0)
        {
            ushort fromAbove = aboveColors[aboveIndex];
            ushort fromLeft = leftColors[leftIndex];
            if (fromLeft < fromAbove)
            {
                Add(cache, ref n, fromLeft);
                leftIndex++;
                leftCount--;
            }
            else
            {
                Add(cache, ref n, fromAbove);
                aboveIndex++;
                aboveCount--;
                if (fromLeft == fromAbove)
                {
                    leftIndex++;
                    leftCount--;
                }
            }
        }

        while (aboveCount-- > 0)
            Add(cache, ref n, aboveColors[aboveIndex++]);
        while (leftCount-- > 0)
            Add(cache, ref n, leftColors[leftIndex++]);
        return n;

        static void Add(Span<ushort> cache, ref int n, ushort value)
        {
            if (n > 0 && value == cache[n - 1])
                return;
            cache[n++] = value;
        }
    }

    // merge_colors: the sorted cached colors and the sorted coded ones (colors[cachedCount..]) merged into colors.
    private static void MergeColors(Span<ushort> colors, ReadOnlySpan<ushort> cached, int cachedCount)
    {
        if (cachedCount == 0)
            return;
        int cacheIndex = 0;
        int codedIndex = cachedCount;
        for (int i = 0; i < colors.Length; i++)
        {
            if (cacheIndex < cachedCount && (codedIndex >= colors.Length || cached[cacheIndex] <= colors[codedIndex]))
                colors[i] = cached[cacheIndex++];
            else
                colors[i] = colors[codedIndex++];
        }
    }

    // aom_ceil_log2.
    private static int CeilLog2(int n)
    {
        if (n < 2)
            return 0;
        int i = 1;
        for (int p = 2; p < n; p <<= 1)
            i++;
        return i;
    }

    // av1_decode_palette_tokens of mapPlane (0 luma, 1 chroma): the first index uniform, the rest along anti-diagonals
    // in the context of their coded neighbours (decode_color_map_tokens), the part past the frame copied from the last
    // coded column and row. av1_get_block_dimensions gives the map's size.
    private void ReadColorMap(BlockInfo block, int mapPlane, int r, int c)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        BlockSize size = block.Mode.Size;
        int n = mapPlane == 0 ? block.YPaletteSize : block.UvPaletteSize;
        int sx = mapPlane == 0 ? 0 : _subX;
        int sy = mapPlane == 0 ? 0 : _subY;
        int blockWidth = BlockSizes.Width(size);
        int blockHeight = BlockSizes.Height(size);
        int sub8X = mapPlane > 0 && (blockWidth >> sx) < 4 ? 2 : 0;
        int sub8Y = mapPlane > 0 && (blockHeight >> sy) < 4 ? 2 : 0;
        int width = (blockWidth >> sx) + sub8X;
        int height = (blockHeight >> sy) + sub8Y;
        int rows = (Math.Min(blockHeight, (_miRows - r) * 4) >> sy) + sub8Y;
        int cols = (Math.Min(blockWidth, (_miCols - c) * 4) >> sx) + sub8X;
        byte[] map = _colorMaps[mapPlane];
        _colorMapWidth[mapPlane] = width;
        Span<byte> order = stackalloc byte[PaletteMaxSize];

        map[0] = (byte)ReadUniform(reader, n);
        for (int i = 1; i < rows + cols - 1; i++)
        {
            for (int j = Math.Min(i, cols - 1); j >= Math.Max(0, i - rows + 1); j--)
            {
                int context = ColorIndexContext(map, width, i - j, j, n, order);
                Span<ushort> cdf =
                    mapPlane == 0
                        ? fc.PaletteYColorIndexCdf(n - PaletteMinSize, context)
                        : fc.PaletteUvColorIndexCdf(n - PaletteMinSize, context);
                map[(i - j) * width + j] = order[reader.ReadSymbol(cdf, n)];
            }
        }

        if (cols < width)
        {
            for (int i = 0; i < rows; i++)
                map.AsSpan(i * width + cols, width - cols).Fill(map[i * width + cols - 1]);
        }

        for (int i = rows; i < height; i++)
            map.AsSpan((rows - 1) * width, width).CopyTo(map.AsSpan(i * width));
    }

    // av1_read_uniform: a value in [0, n) in l - 1 or l bits.
    private static int ReadUniform(RangeDecoder reader, int n)
    {
        int l = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)n);
        int m = (1 << l) - n;
        int v = reader.ReadLiteral(l - 1);
        return v < m ? v : (v << 1) - m + reader.ReadLiteral(1);
    }

    // av1_get_palette_color_index_context: the colors ranked by their weighted count among the left, top-left and top
    // neighbours (color_order), and the context the top three scores hash to.
    private static int ColorIndexContext(byte[] map, int stride, int r, int c, int paletteSize, Span<byte> order)
    {
        Span<int> neighbours =
        [
            c - 1 >= 0 ? map[r * stride + c - 1] : -1,
            c - 1 >= 0 && r - 1 >= 0 ? map[(r - 1) * stride + c - 1] : -1,
            r - 1 >= 0 ? map[(r - 1) * stride + c] : -1,
        ];
        ReadOnlySpan<int> weights = [2, 1, 2];
        Span<int> scores = stackalloc int[PaletteMaxSize];
        scores.Clear();
        for (int i = 0; i < 3; i++)
        {
            if (neighbours[i] >= 0)
                scores[neighbours[i]] += weights[i];
        }

        for (int i = 0; i < PaletteMaxSize; i++)
            order[i] = (byte)i;
        for (int i = 0; i < 3; i++)
        {
            int max = scores[i];
            int maxIndex = i;
            for (int j = i + 1; j < paletteSize; j++)
            {
                if (scores[j] > max)
                {
                    max = scores[j];
                    maxIndex = j;
                }
            }

            if (maxIndex == i)
                continue;
            int maxScore = scores[maxIndex];
            byte maxOrder = order[maxIndex];
            for (int k = maxIndex; k > i; k--)
            {
                scores[k] = scores[k - 1];
                order[k] = order[k - 1];
            }

            scores[i] = maxScore;
            order[i] = maxOrder;
        }

        int hash = scores[0] + scores[1] * 2 + scores[2] * 2;
        int context = ColorContextLookup[hash];
        if (context < 0)
            throw new MalformedFileException("An AV1 palette color index has no context.");
        return context;
    }

    // read_tx_size for an intra block: TX_4X4 in a lossless segment, the coded depth under TX_MODE_SELECT (in
    // get_tx_size_context, an inter neighbour counts by its block size), else tx_size_from_tx_mode.
    private TxSize ReadTxSize(int r, int c, BlockSize size, bool lossless, BlockInfo? above, BlockInfo? left)
    {
        if (lossless)
            return TxSize.Tx4x4;
        if (size == BlockSize.Block4x4)
            return TxSize.Tx4x4;
        if (_header.TxMode == TxMode.Only4x4)
            return TxSize.Tx4x4;
        if (_header.TxMode != TxMode.Select)
            return ModeInfoWriter.MaxTxSize(size);
        int depth = _reader!.ReadSymbol(
            _fc!.TxSizeCdf(ModeInfoWriter.TxSizeCategory(size), TxSizeContext(r, c, size, above, left)),
            ModeInfoWriter.MaxTxDepth(size) + 1
        );
        return ModeInfoWriter.LumaTxSize(size, depth);
    }

    // get_tx_size_context.
    internal int TxSizeContext(int r, int c, BlockSize size, BlockInfo? above, BlockInfo? left)
    {
        TxSize largest = ModeInfoWriter.MaxTxSize(size);
        int aboveTx =
            (above?.IsInter == true ? BlockSizes.Width(above.Mode.Size) : _aboveTxfm[c]) >= TxSizes.Width(largest) ? 1 : 0;
        int leftTx =
            (left?.IsInter == true ? BlockSizes.Height(left.Mode.Size) : _leftTxfm[r & (MaxMib - 1)]) >= TxSizes.Height(largest)
                ? 1
                : 0;
        return (Up(r) ? aboveTx : 0) + (Left(c) ? leftTx : 0);
    }
}
