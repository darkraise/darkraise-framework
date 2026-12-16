// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodeframe.c, av1/decoder/decodetxb.c, av1/common/blockd.c, av1/common/av1_common_int.h, av1/common/txb_common.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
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
// (CoefficientReader) in decode_token_recon_block's order, handed to the visitor. Intra block copy and loop
// restoration are UnsupportedFormatException.
internal sealed class TileDecoder
{
    // MAX_MIB_SIZE.
    private const int MaxMib = 32;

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
        if (header.UsesLr)
            throw new UnsupportedFormatException("AV1 loop restoration is not decoded.");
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
    }

    internal ModeInfoReader ModeInfo => _modeInfo;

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

    private BlockSize PlaneSize(BlockSize size, int plane) => plane == 0 ? size : BlockSizes.PlaneSize(size, _subX, _subY)!.Value;

    // set_entropy_context: the plane's above contexts from the block's column (a sub-8x8 chroma reference at an odd
    // column starts at its 8x8 group's) and its left contexts from its row within the superblock.
    private Span<byte> AboveContexts(int plane, int c) => _aboveEntropy[plane].AsSpan(c >> (plane == 0 ? 0 : _subX));

    private Span<byte> LeftContexts(int plane, int r) =>
        _leftEntropy[plane].AsSpan((r & (MaxMib - 1)) >> (plane == 0 ? 0 : _subY));

    // ROUND_POWER_OF_TWO.
    private static int RoundShift(int value, int n) => (value + ((1 << n) >> 1)) >> n;
}
