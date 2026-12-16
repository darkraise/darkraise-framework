// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodeframe.c, av1/decoder/decodetxb.c, av1/common/blockd.c, av1/common/av1_common_int.h, av1/common/txb_common.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// What a tile's parse hands on, in decoding order.
internal interface ITileBlockVisitor
{
    // A block's mode info, before its transform blocks.
    void Block(BlockInfo block);

    // One transform block of the block: its plane, its top-left sample in the plane, its size and type, and its
    // quantized coefficients (the coded area, column by column as TxSizes.Scan addresses it), all zero and eob 0 where
    // the block is skipped. Every transform block is visited, coded or not, as libaom predicts each one.
    void TransformBlock(
        BlockInfo block,
        int plane,
        int x,
        int y,
        TxSize txSize,
        TxType txType,
        ReadOnlySpan<int> coefficients,
        int eob
    );
}

// decode_tile and decode_partition of an intra frame with parse_decode_flag 0x3: each tile's superblocks in raster
// order, their partitions, each block's mode info (ModeInfoReader) and each transform block's coefficients
// (CoefficientReader) in decode_token_recon_block's order, handed to the visitor, and each superblock's loop
// restoration units (loop_restoration_read_sb_coeffs). Intra block copy is UnsupportedFormatException.
internal sealed class TileDecoder
{
    // MAX_MIB_SIZE.
    private const int MaxMib = 32;

    // WIENER_FILT_TAPn_MIDV, SGRPROJ_PARAMS_BITS, SGRPROJ_PRJ_BITS, SGRPROJ_PRJ_MIN0/MAX0/MIN1/MAX1 and
    // SGRPROJ_PRJ_SUBEXP_K.
    private const int WienerTap0Mid = 3;
    private const int WienerTap1Mid = -7;
    private const int WienerTap2Mid = 15;
    private const int SgrprojParamsBits = 4;
    private const int SgrprojPrjBits = 7;
    private const int SgrprojMin0 = -96;
    private const int SgrprojMax0 = 31;
    private const int SgrprojMin1 = -32;
    private const int SgrprojMax1 = 95;
    private const int SgrprojSubexpK = 4;
    private const int SuperresNumerator = 8;

    // The 64x64 unit decode_token_recon_block walks a larger block in, in 4x4 units.
    private const int MaxUnitMi = 16;

    private readonly SequenceHeader _sequence;
    private readonly FrameHeader _header;
    private readonly ITileBlockVisitor _visitor;
    private readonly ModeInfoReader _modeInfo;
    private readonly int _planes;
    private readonly int _subX;
    private readonly int _subY;
    private readonly byte[][] _aboveEntropy;
    private readonly byte[][] _leftEntropy;
    private readonly int[] _coefficients = new int[32 * 32];
    private readonly RestorationPlane?[] _restoration;

    // xd->wiener_info and xd->sgrproj_info: each plane's last Wiener taps (hfilter, then vfilter) and self-guided
    // projection, the references the next unit's coefficients are coded against.
    private readonly short[][] _wienerReference;
    private readonly int[][] _sgrReference;
    private RangeDecoder? _reader;
    private FrameContext? _fc;

    internal TileDecoder(SequenceHeader sequence, FrameHeader header, ITileBlockVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(visitor);
        if (header.IsInter || !header.FrameIsIntra)
            throw new UnsupportedFormatException("Only AV1 key and intra-only frames are decoded.");
        if (header.AllowIntrabc)
            throw new UnsupportedFormatException("AV1 intra block copy is not decoded.");
        _sequence = sequence;
        _header = header;
        _visitor = visitor;
        _modeInfo = new ModeInfoReader(sequence, header);
        _planes = sequence.NumPlanes;
        _subX = sequence.SubsamplingX;
        _subY = sequence.SubsamplingY;
        int alignedCols = (header.MiCols + MaxMib - 1) & ~(MaxMib - 1);
        _aboveEntropy = new byte[_planes][];
        _leftEntropy = new byte[_planes][];
        for (int p = 0; p < _planes; p++)
        {
            _aboveEntropy[p] = AllocationHook.Allocate<byte>(alignedCols);
            _leftEntropy[p] = new byte[MaxMib];
        }

        _restoration = new RestorationPlane?[_planes];
        _wienerReference = new short[_planes][];
        _sgrReference = new int[_planes][];
        for (int p = 0; p < _planes; p++)
        {
            _wienerReference[p] = new short[2 * RestorationPlane.WienerTaps];
            _sgrReference[p] = new int[2];
            int type = header.FrameRestorationType[p];
            if (type == RestorationType.None)
                continue;
            int sx = p == 0 ? 0 : _subX;
            int sy = p == 0 ? 0 : _subY;
            _restoration[p] = new RestorationPlane(
                type,
                header.LoopRestorationSize[p],
                (header.UpscaledWidth + sx) >> sx,
                (header.FrameHeight + sy) >> sy
            );
        }
    }

    internal ModeInfoReader ModeInfo => _modeInfo;

    // Each plane's restoration units as the tiles code them, null for a plane without loop restoration.
    internal IReadOnlyList<RestorationPlane?> Restoration => _restoration;

    // The tile of index tileIndex (raster order) over length bytes of data at offset: setup_bool_decoder, then
    // decode_tile with libaom's corruption checks (a symbol read past the data, or trailing bits that are not one 1
    // then zeros) as MalformedFileException. The token is checked once per superblock row.
    internal void DecodeTile(byte[] data, int offset, int length, int tileIndex, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        TileInfo tiles = _header.Tiles;
        if (length <= 0 || offset < 0 || offset > data.Length - length)
            throw new MalformedFileException("An AV1 tile's size is truncated or corrupt.");
        int tileRow = tileIndex / tiles.Cols;
        int tileCol = tileIndex % tiles.Cols;
        int rowStart = tiles.MiRowStarts[tileRow];
        int rowEnd = Math.Min(tiles.MiRowStarts[tileRow + 1], _header.MiRows);
        int colStart = tiles.MiColStarts[tileCol];
        int colEnd = Math.Min(tiles.MiColStarts[tileCol + 1], _header.MiCols);
        int superblockMi = BlockSizes.MiWidth(_modeInfo.Superblock);

        _fc = DefaultCdfs.Create(_header.BaseQIdx);
        _reader = new RangeDecoder(data, offset, length) { AllowUpdateCdf = !_header.DisableCdfUpdate };
        _modeInfo.StartTile(_reader, _fc, rowStart, colStart);
        foreach (byte[] above in _aboveEntropy)
            Array.Clear(above);
        ResetRestorationReferences();
        for (int r = rowStart; r < rowEnd; r += superblockMi)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _modeInfo.StartSuperblockRow();
            foreach (byte[] left in _leftEntropy)
                Array.Clear(left);
            for (int c = colStart; c < colEnd; c += superblockMi)
            {
                DecodePartition(r, c, _modeInfo.Superblock);
                if (_reader.HasOverflowed)
                    throw new MalformedFileException("An AV1 tile's symbols run past its data.");
            }
        }

        CheckTrailingBits(data, offset, length, _reader.Tell);
    }

    // check_trailing_bits_after_symbol_coder: the byte holding the last bit read ends in a 1 then zeros, and every
    // byte after it is zero.
    private static void CheckTrailingBits(byte[] data, int offset, int length, int bits)
    {
        int bytes = (bits + 7) >> 3;
        int pattern = 128 >> ((bits - 1) & 7);
        if ((data[offset + bytes - 1] & (2 * pattern - 1)) != pattern)
            throw new MalformedFileException("An AV1 tile's trailing bits are not one 1 followed by zeros.");
        for (int i = offset + bytes; i < offset + length; i++)
        {
            if (data[i] != 0)
                throw new MalformedFileException("An AV1 tile's padding is not zero.");
        }
    }

    private void DecodePartition(int r, int c, BlockSize size)
    {
        int miRows = _header.MiRows;
        int miCols = _header.MiCols;
        if (r >= miRows || c >= miCols)
            return;
        if (size == _modeInfo.Superblock)
            ReadRestorationUnits(r, c);
        int bw = BlockSizes.MiWidth(size);
        int hbs = bw >> 1;
        int quarter = bw / 4;
        bool hasRows = r + hbs < miRows;
        bool hasCols = c + hbs < miCols;
        PartitionType partition =
            size < BlockSize.Block8x8 ? PartitionType.None : _modeInfo.ReadPartition(r, c, size, hasRows, hasCols);
        BlockSize subsize =
            ModeInfoReader.Subsize(size, partition)
            ?? throw new MalformedFileException($"An AV1 {size} block cannot take partition {partition}.");
        if (BlockSizes.PlaneSize(subsize, _subX, _subY) is null)
            throw new MalformedFileException($"An AV1 {subsize} block is invalid with this chroma subsampling.");
        BlockSize split = ModeInfoReader.Subsize(size, PartitionType.Split) ?? subsize;
        switch (partition)
        {
            case PartitionType.None:
                DecodeBlock(r, c, subsize, partition);
                break;
            case PartitionType.Horz:
                DecodeBlock(r, c, subsize, partition);
                if (hasRows)
                    DecodeBlock(r + hbs, c, subsize, partition);
                break;
            case PartitionType.Vert:
                DecodeBlock(r, c, subsize, partition);
                if (hasCols)
                    DecodeBlock(r, c + hbs, subsize, partition);
                break;
            case PartitionType.Split:
                DecodePartition(r, c, subsize);
                DecodePartition(r, c + hbs, subsize);
                DecodePartition(r + hbs, c, subsize);
                DecodePartition(r + hbs, c + hbs, subsize);
                break;
            case PartitionType.HorzA:
                DecodeBlock(r, c, split, partition);
                DecodeBlock(r, c + hbs, split, partition);
                DecodeBlock(r + hbs, c, subsize, partition);
                break;
            case PartitionType.HorzB:
                DecodeBlock(r, c, subsize, partition);
                DecodeBlock(r + hbs, c, split, partition);
                DecodeBlock(r + hbs, c + hbs, split, partition);
                break;
            case PartitionType.VertA:
                DecodeBlock(r, c, split, partition);
                DecodeBlock(r + hbs, c, split, partition);
                DecodeBlock(r, c + hbs, subsize, partition);
                break;
            case PartitionType.VertB:
                DecodeBlock(r, c, subsize, partition);
                DecodeBlock(r, c + hbs, split, partition);
                DecodeBlock(r + hbs, c + hbs, split, partition);
                break;
            case PartitionType.Horz4:
                for (int i = 0; i < 4; i++)
                {
                    int row = r + i * quarter;
                    if (i > 0 && row >= miRows)
                        break;
                    DecodeBlock(row, c, subsize, partition);
                }

                break;
            default:
                for (int i = 0; i < 4; i++)
                {
                    int col = c + i * quarter;
                    if (i > 0 && col >= miCols)
                        break;
                    DecodeBlock(r, col, subsize, partition);
                }

                break;
        }

        _modeInfo.UpdatePartitionContext(r, c, subsize, size, partition);
    }

    // parse_decode_block's parse: the mode info, the entropy contexts of a skipped block cleared
    // (av1_reset_entropy_context), then decode_token_recon_block's transform blocks: each 64x64 unit of the block in
    // raster order, and in each unit every coded plane's transform blocks in raster order, clipped to the frame.
    private void DecodeBlock(int r, int c, BlockSize size, PartitionType partition)
    {
        BlockInfo block = _modeInfo.ReadBlock(r, c, size, partition);
        _visitor.Block(block);
        int planes = block.ChromaReference ? _planes : 1;
        if (block.Mode.Skip)
        {
            for (int p = 0; p < planes; p++)
            {
                BlockSize planeSize = PlaneSize(size, p);
                AboveContexts(p, c).Slice(0, BlockSizes.MiWidth(planeSize)).Clear();
                LeftContexts(p, r).Slice(0, BlockSizes.MiHeight(planeSize)).Clear();
            }
        }

        int maxWide = Math.Min(BlockSizes.MiWidth(size), _header.MiCols - c);
        int maxHigh = Math.Min(BlockSizes.MiHeight(size), _header.MiRows - r);
        int unitWide = Math.Min(maxWide, MaxUnitMi);
        int unitHigh = Math.Min(maxHigh, MaxUnitMi);
        for (int row = 0; row < maxHigh; row += unitHigh)
        {
            for (int col = 0; col < maxWide; col += unitWide)
            {
                for (int p = 0; p < planes; p++)
                {
                    int sx = p == 0 ? 0 : _subX;
                    int sy = p == 0 ? 0 : _subY;
                    TxSize txSize =
                        _header.Lossless[block.SegmentId] ? TxSize.Tx4x4
                        : p == 0 ? block.Mode.TxSize
                        : ModeInfoWriter.ChromaTxSize(size, sx, sy);
                    int stepRows = TxSizes.Height(txSize) >> 2;
                    int stepCols = TxSizes.Width(txSize) >> 2;
                    int rowsEnd = RoundShift(Math.Min(unitHigh + row, maxHigh), sy);
                    int colsEnd = RoundShift(Math.Min(unitWide + col, maxWide), sx);
                    for (int blockRow = row >> sy; blockRow < rowsEnd; blockRow += stepRows)
                    {
                        for (int blockCol = col >> sx; blockCol < colsEnd; blockCol += stepCols)
                            TransformBlock(block, p, blockRow, blockCol, txSize);
                    }
                }
            }
        }
    }

    // av1_read_coeffs_txb (where the block is not skipped) and av1_set_entropy_contexts for the transform block at
    // (blockRow, blockCol) in 4x4 units of the plane block.
    private void TransformBlock(BlockInfo block, int plane, int blockRow, int blockCol, TxSize txSize)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        BlockSize size = block.Mode.Size;
        int sx = plane == 0 ? 0 : _subX;
        int sy = plane == 0 ? 0 : _subY;
        int x = ((c >> sx) + blockCol) * 4;
        int y = ((r >> sy) + blockRow) * 4;
        bool lossless = _header.Lossless[block.SegmentId];
        TxType chromaType =
            plane == 0
                ? TxType.DctDct
                : CoefficientReader.ChromaTxType(block.Mode.UvMode, txSize, lossless, _header.ReducedTxSet);
        Span<int> coefficients = _coefficients.AsSpan(0, TxSizes.CodedArea(txSize));
        if (block.Mode.Skip)
        {
            coefficients.Clear();
            _visitor.TransformBlock(block, plane, x, y, txSize, plane == 0 ? TxType.DctDct : chromaType, coefficients, 0);
            return;
        }

        BlockSize planeSize = PlaneSize(size, plane);
        int txWide = TxSizes.Width(txSize) >> 2;
        int txHigh = TxSizes.Height(txSize) >> 2;
        Span<byte> above = AboveContexts(plane, c)[blockCol..];
        Span<byte> left = LeftContexts(plane, r)[blockRow..];
        bool blockLargerThanTx =
            BlockSizes.Width(planeSize) * BlockSizes.Height(planeSize) > TxSizes.Width(txSize) * TxSizes.Height(txSize);
        (int skipContext, int dcSignContext) = CoefficientWriter.Contexts(plane, txSize, blockLargerThanTx, above, left);
        var contexts = new CoefficientContexts
        {
            Plane = plane,
            SkipContext = skipContext,
            DcSignContext = dcSignContext,
            IntraDirection = block.Mode.Filter is FilterIntraMode filter ? FilterIntra.Direction(filter) : block.Mode.YMode,
            SegmentQIndex = FrameHeaderReader.SegmentQIndex(_header, block.SegmentId),
            ReducedTxSet = _header.ReducedTxSet,
        };
        int eob = CoefficientReader.Read(
            _reader!,
            _fc!,
            txSize,
            chromaType,
            contexts,
            coefficients,
            out TxType txType,
            out byte context
        );
        if (lossless || Math.Max(TxSizes.Width(txSize), TxSizes.Height(txSize)) > 32)
            txType = TxType.DctDct;

        // av1_set_entropy_contexts: a coded transform block reaching past the frame sets the contexts beyond it to 0.
        int miCols = _header.MiCols;
        int miRows = _header.MiRows;
        int toRight = (miCols - BlockSizes.MiWidth(size) - c) * 32;
        int toBottom = (miRows - BlockSizes.MiHeight(size) - r) * 32;
        int aboveCount = txWide;
        if (context != 0 && toRight < 0)
            aboveCount = Math.Clamp(((BlockSizes.Width(planeSize) + (toRight >> (3 + sx))) >> 2) - blockCol, 0, txWide);
        int leftCount = txHigh;
        if (context != 0 && toBottom < 0)
            leftCount = Math.Clamp(((BlockSizes.Height(planeSize) + (toBottom >> (3 + sy))) >> 2) - blockRow, 0, txHigh);
        above[..aboveCount].Fill(context);
        above[aboveCount..txWide].Clear();
        left[..leftCount].Fill(context);
        left[leftCount..txHigh].Clear();

        _visitor.TransformBlock(block, plane, x, y, txSize, txType, coefficients, eob);
    }

    // av1_reset_loop_restoration: set_default_wiener and set_default_sgrproj for every plane.
    private void ResetRestorationReferences()
    {
        for (int p = 0; p < _planes; p++)
        {
            short[] wiener = _wienerReference[p];
            for (int direction = 0; direction < 2; direction++)
            {
                Span<short> taps = wiener.AsSpan(direction * RestorationPlane.WienerTaps, RestorationPlane.WienerTaps);
                taps[0] = taps[6] = WienerTap0Mid;
                taps[1] = taps[5] = WienerTap1Mid;
                taps[2] = taps[4] = WienerTap2Mid;
                taps[3] = -2 * (WienerTap0Mid + WienerTap1Mid + WienerTap2Mid);
                taps[7] = 0;
            }

            _sgrReference[p][0] = (SgrprojMin0 + SgrprojMax0) / 2;
            _sgrReference[p][1] = (SgrprojMin1 + SgrprojMax1) / 2;
        }
    }

    // decode_partition's restoration read for the superblock at (r, c): the units whose top-left corner it holds, in
    // each plane with loop restoration (av1_loop_restoration_corners_in_sb, upscaled columns under superres).
    private void ReadRestorationUnits(int r, int c)
    {
        int superblockMi = BlockSizes.MiWidth(_modeInfo.Superblock);
        bool superres = _header.FrameWidth != _header.UpscaledWidth;
        for (int p = 0; p < _planes; p++)
        {
            RestorationPlane? info = _restoration[p];
            if (info is null)
                continue;
            int sx = p == 0 ? 0 : _subX;
            int sy = p == 0 ? 0 : _subY;
            int size = info.UnitSize;
            int miToNumX = superres ? (4 >> sx) * _header.SuperresDenom : 4 >> sx;
            int miToNumY = 4 >> sy;
            int denomX = superres ? size * SuperresNumerator : size;
            int denomY = size;
            int col0 = (c * miToNumX + denomX - 1) / denomX;
            int row0 = (r * miToNumY + denomY - 1) / denomY;
            int col1 = Math.Min(((c + superblockMi) * miToNumX + denomX - 1) / denomX, info.HorzUnits);
            int row1 = Math.Min(((r + superblockMi) * miToNumY + denomY - 1) / denomY, info.VertUnits);
            for (int row = row0; row < row1; row++)
            {
                for (int col = col0; col < col1; col++)
                    ReadRestorationUnit(p, info, row * info.HorzUnits + col);
            }
        }
    }

    // loop_restoration_read_sb_coeffs.
    private void ReadRestorationUnit(int plane, RestorationPlane info, int unit)
    {
        RangeDecoder reader = _reader!;
        int type = info.FrameType switch
        {
            RestorationType.Switchable => reader.ReadSymbol(_fc!.SwitchableRestoreCdf(), 3),
            RestorationType.Wiener => reader.ReadSymbol(_fc!.WienerRestoreCdf(), 2) != 0
                ? RestorationType.Wiener
                : RestorationType.None,
            _ => reader.ReadSymbol(_fc!.SgrprojRestoreCdf(), 2) != 0 ? RestorationType.Sgrproj : RestorationType.None,
        };
        info.Types[unit] = (byte)type;
        if (type == RestorationType.Wiener)
            ReadWiener(plane, info.Wiener.AsSpan(unit * 2 * RestorationPlane.WienerTaps, 2 * RestorationPlane.WienerTaps));
        else if (type == RestorationType.Sgrproj)
            ReadSgrproj(plane, info, unit);
    }

    // read_wiener_filter: vfilter's then hfilter's outer taps against the plane's reference (the outermost tap is 0 in
    // chroma's 5-tap window), the centre tap their implicit complement; taps holds hfilter then vfilter.
    private void ReadWiener(int plane, Span<short> taps)
    {
        short[] reference = _wienerReference[plane];
        for (int pass = 0; pass < 2; pass++)
        {
            int direction = pass == 0 ? 1 : 0;
            int at = direction * RestorationPlane.WienerTaps;
            Span<short> filter = taps.Slice(at, RestorationPlane.WienerTaps);
            filter.Clear();
            if (plane == 0)
                filter[0] = filter[6] = (short)ReadWienerTap(0, reference[at]);
            filter[1] = filter[5] = (short)ReadWienerTap(1, reference[at + 1]);
            filter[2] = filter[4] = (short)ReadWienerTap(2, reference[at + 2]);
            filter[3] = (short)(-2 * (filter[0] + filter[1] + filter[2]));
        }

        taps.CopyTo(reference);
    }

    // WIENER_FILT_TAPn_MINV, MAXV and SUBEXP_K for tap 0, 1 or 2.
    private int ReadWienerTap(int tap, int reference)
    {
        (int min, int max, int k) = tap switch
        {
            0 => (WienerTap0Mid - 8, WienerTap0Mid + 7, 1),
            1 => (WienerTap1Mid - 16, WienerTap1Mid + 15, 2),
            _ => (WienerTap2Mid - 32, WienerTap2Mid + 31, 3),
        };
        return _reader!.ReadRefSubexpFin(max - min + 1, k, reference - min) + min;
    }

    // read_sgrproj_filter: the parameter set, then the projection coefficients its radii need.
    private void ReadSgrproj(int plane, RestorationPlane info, int unit)
    {
        RangeDecoder reader = _reader!;
        int[] reference = _sgrReference[plane];
        int set = reader.ReadLiteral(SgrprojParamsBits);
        (int r0, int r1) = SgrRadii(set);
        int xqd0;
        int xqd1;
        if (r0 == 0)
        {
            xqd0 = 0;
            xqd1 =
                reader.ReadRefSubexpFin(SgrprojMax1 - SgrprojMin1 + 1, SgrprojSubexpK, reference[1] - SgrprojMin1) + SgrprojMin1;
        }
        else if (r1 == 0)
        {
            xqd0 =
                reader.ReadRefSubexpFin(SgrprojMax0 - SgrprojMin0 + 1, SgrprojSubexpK, reference[0] - SgrprojMin0) + SgrprojMin0;
            xqd1 = Math.Clamp((1 << SgrprojPrjBits) - xqd0, SgrprojMin1, SgrprojMax1);
        }
        else
        {
            xqd0 =
                reader.ReadRefSubexpFin(SgrprojMax0 - SgrprojMin0 + 1, SgrprojSubexpK, reference[0] - SgrprojMin0) + SgrprojMin0;
            xqd1 =
                reader.ReadRefSubexpFin(SgrprojMax1 - SgrprojMin1 + 1, SgrprojSubexpK, reference[1] - SgrprojMin1) + SgrprojMin1;
        }

        info.SgrSets[unit] = (byte)set;
        info.SgrProjections[unit * 2] = (short)xqd0;
        info.SgrProjections[unit * 2 + 1] = (short)xqd1;
        reference[0] = xqd0;
        reference[1] = xqd1;
    }

    // av1_sgr_params' radii: sets 10 to 13 skip the first filter, 14 and 15 the second.
    private static (int R0, int R1) SgrRadii(int set) =>
        set switch
        {
            < 10 => (2, 1),
            < 14 => (0, 1),
            _ => (2, 0),
        };

    private BlockSize PlaneSize(BlockSize size, int plane) => plane == 0 ? size : BlockSizes.PlaneSize(size, _subX, _subY)!.Value;

    // set_entropy_context: the plane's above contexts from the block's column (a sub-8x8 chroma reference at an odd
    // column starts at its 8x8 group's) and its left contexts from its row within the superblock.
    private Span<byte> AboveContexts(int plane, int c) => _aboveEntropy[plane].AsSpan(c >> (plane == 0 ? 0 : _subX));

    private Span<byte> LeftContexts(int plane, int r) =>
        _leftEntropy[plane].AsSpan((r & (MaxMib - 1)) >> (plane == 0 ? 0 : _subY));

    // ROUND_POWER_OF_TWO.
    private static int RoundShift(int value, int n) => (value + ((1 << n) >> 1)) >> n;
}
