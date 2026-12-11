// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c, av1/common/quant_common.c, av1/common/av1_common_int.h, av1/common/common_data.h, av1/decoder/decodetxb.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// One coded frame: the sequence header OBU, the frame's OBUs and the picture a decoder reconstructs from them.
internal sealed record Av1EncodedFrame(byte[] SequenceHeaderObu, byte[] FrameObus, Av1Picture Reconstruction);

// The AV1 key-frame encoder. Every superblock splits down to 8x8 blocks coded PARTITION_NONE with DC_PRED (or the
// forced mode of the test seam, UV_DC_PRED for chroma) through the ported intra predictors, one
// DCT_DCT transform per plane block (8x8 luma; 4x4, 4x8 or 8x8 chroma for 4:2:0, 4:2:2 or 4:4:4), quantised by
// quantize_b at the base qindex, and no loop filter, at 8, 10 or 12 bits; base qindex 0 codes a lossless frame, whose
// blocks take 4x4 Walsh-Hadamard transforms. The reconstruction is the decoder's (dequantise, inverse transform, add,
// clip).
internal sealed class Av1FrameEncoder
{
    private const int PartitionNone = 0;
    private const int PartitionHorz = 1;
    private const int PartitionVert = 2;
    private const int PartitionSplit = 3;
    private const int PartitionHorzA = 4;
    private const int PartitionHorzB = 5;
    private const int PartitionVertA = 6;
    private const int PartitionVertB = 7;
    private const int PartitionHorz4 = 8;
    private const int PartitionVert4 = 9;
    private const int UvDcPred = 0;
    private const int Block8x8 = 3;
    private const int SuperblockMi = 16;

    // partition_context_lookup[BLOCK_8X8]: the above and left partition context a coded 8x8 block leaves.
    private const byte PartitionContext8x8 = 30;

    // partition_context_lookup's rule: the above context of a block is 32 less its width in 4x4 units, the left one 32
    // less its height.
    private const int PartitionContextBase = 32;

    private readonly Av1EncodeSettings _settings;
    private readonly CancellationToken _cancellationToken;
    private readonly int _miCols;
    private readonly int _miRows;
    private readonly int _planes;
    private readonly int _subX;
    private readonly int _subY;
    private readonly bool _lossless;
    private readonly Quantizer _quantizer;
    private readonly Av1Plane[] _source;
    private readonly Av1Plane[] _reconstruction;
    private readonly byte[] _abovePartition;
    private readonly byte[] _leftPartition = new byte[SuperblockMi];
    private readonly PredictionMode[] _aboveMode;
    private readonly PredictionMode[] _leftMode = new PredictionMode[SuperblockMi];
    private readonly byte[][] _aboveEntropy;
    private readonly byte[][] _leftEntropy;
    private readonly FrameContext _fc;
    private readonly RangeEncoder _writer = new();

    private Av1FrameEncoder(Av1Picture source, Av1EncodeSettings settings, CancellationToken cancellationToken)
    {
        _settings = settings;
        _cancellationToken = cancellationToken;
        _miCols = FrameHeaderWriter.MiUnits(source.Y.Width);
        _miRows = FrameHeaderWriter.MiUnits(source.Y.Height);
        _planes = source.Layout == Av1ChromaLayout.Mono ? 1 : 3;
        (_subX, _subY) = Av1SequenceHeader.Subsampling(source.Layout);
        _lossless = settings.BaseQIndex == 0;
        _quantizer = Quantizer.For(settings.BaseQIndex, settings.BitDepth);
        _fc = DefaultCdfs.Create(settings.BaseQIndex);

        Av1Plane?[] planes = [source.Y, source.U, source.V];
        _source = new Av1Plane[_planes];
        _reconstruction = new Av1Plane[_planes];
        _aboveEntropy = new byte[_planes][];
        _leftEntropy = new byte[_planes][];
        for (int p = 0; p < _planes; p++)
        {
            int sx = p == 0 ? 0 : _subX;
            int sy = p == 0 ? 0 : _subY;
            _source[p] = Padded(planes[p]!, (_miCols * 4) >> sx, (_miRows * 4) >> sy);
            _reconstruction[p] = new Av1Plane(_source[p].Width, _source[p].Height, settings.BitDepth);
            _aboveEntropy[p] = AllocationHook.Allocate<byte>(_miCols >> sx);
            _leftEntropy[p] = new byte[SuperblockMi >> sy];
        }

        _abovePartition = AllocationHook.Allocate<byte>(_miCols);
        _aboveMode = AllocationHook.Allocate<PredictionMode>(_miCols);
    }

    // Codes source as one shown key frame. The encoder runs on the calling thread and checks the token once per
    // superblock.
    internal static Av1EncodedFrame Encode(Av1Picture source, Av1EncodeSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        Check(source, settings);
        cancellationToken.ThrowIfCancellationRequested();
        var size = new SizeI(source.Y.Width, source.Y.Height);
        byte[] sequenceHeader = Av1SequenceHeader.Write(settings, size);
        var encoder = new Av1FrameEncoder(source, settings, cancellationToken);
        byte[] tile = encoder.EncodeTile();
        byte[] frame = FrameHeaderWriter.WriteFrameObu(settings, size, settings.BaseQIndex, tile);
        return new Av1EncodedFrame(sequenceHeader, frame, encoder.Reconstruction(source));
    }

    private static void Check(Av1Picture source, Av1EncodeSettings settings)
    {
        if (source.Layout != settings.Layout)
            throw new ArgumentException(
                $"The picture is {source.Layout} but the settings code {settings.Layout}.",
                nameof(source)
            );
        if ((source.Layout == Av1ChromaLayout.Mono) != (source.U is null || source.V is null))
            throw new ArgumentException("A Mono picture has only a Y plane; any other has U and V.", nameof(source));
        if (settings.BitDepth is not (8 or 10 or 12))
            throw new ArgumentException($"AV1 codes 8, 10 or 12 bits, not {settings.BitDepth}.", nameof(settings));
        foreach (Av1Plane? plane in new[] { source.Y, source.U, source.V })
        {
            if (plane is not null && plane.BitDepth != settings.BitDepth)
                throw new ArgumentException(
                    $"A {plane.BitDepth}-bit plane cannot be coded at {settings.BitDepth} bits.",
                    nameof(source)
                );
        }

        if (settings.BaseQIndex is < 0 or > 255)
            throw new ArgumentException($"AV1 codes a base qindex of 0 to 255, not {settings.BaseQIndex}.", nameof(settings));
        if (settings.Lossless != (settings.BaseQIndex == 0))
            throw new ArgumentException("A lossless frame is the frame of base qindex 0.", nameof(settings));
        if (settings.ForcedTransform is (TxSize size, TxType type))
        {
            if (settings.Lossless)
                throw new ArgumentException("A lossless frame codes 4x4 Walsh-Hadamard transforms only.", nameof(settings));
            if (source.Layout != Av1ChromaLayout.Mono || source.Y.Width % 64 != 0 || source.Y.Height % 64 != 0)
                throw new ArgumentException(
                    "A forced transform codes Mono pictures of whole 64x64 superblocks.",
                    nameof(settings)
                );
            if (!TxSizes.Allows(TxSizes.IntraSet(size), type))
                throw new ArgumentException($"An intra {size} block cannot use {type}.", nameof(settings));
        }

        if (settings.ForcedMode is var (mode, angleDelta, filter))
        {
            if (settings.ForcedTransform is not null)
                throw new ArgumentException("A forced mode codes no forced transform.", nameof(settings));
            if (angleDelta is < -IntraPredictor.MaxAngleDelta or > IntraPredictor.MaxAngleDelta)
                throw new ArgumentException($"An angle delta is -3 to 3, not {angleDelta}.", nameof(settings));
            if (angleDelta != 0 && !IntraPredictor.IsDirectional(mode))
                throw new ArgumentException($"{mode} takes no angle delta.", nameof(settings));
            if (filter is not null && mode != PredictionMode.Dc)
                throw new ArgumentException("Filter intra applies to DC_PRED blocks only.", nameof(settings));
        }
    }

    // The plane extended to the coded size (MiCols and MiRows in 4x4 units) by repeating its last column and row.
    private static Av1Plane Padded(Av1Plane plane, int width, int height)
    {
        var padded = new Av1Plane(width, height, plane.BitDepth);
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> row = plane.Samples.AsSpan(Math.Min(y, plane.Height - 1) * plane.Width, plane.Width);
            Span<ushort> target = padded.Samples.AsSpan(y * width, width);
            row.CopyTo(target);
            target[plane.Width..].Fill(row[^1]);
        }

        return padded;
    }

    private Av1Picture Reconstruction(Av1Picture source)
    {
        Av1Plane Crop(int p, Av1Plane like)
        {
            var plane = new Av1Plane(like.Width, like.Height, like.BitDepth);
            for (int y = 0; y < like.Height; y++)
            {
                _reconstruction[p]
                    .Samples.AsSpan(y * _reconstruction[p].Width, like.Width)
                    .CopyTo(plane.Samples.AsSpan(y * like.Width, like.Width));
            }

            return plane;
        }

        return _planes == 1
            ? new Av1Picture(Crop(0, source.Y), null, null, source.Layout)
            : new Av1Picture(Crop(0, source.Y), Crop(1, source.U!), Crop(2, source.V!), source.Layout);
    }

    private byte[] EncodeTile()
    {
        for (int sbRow = 0; sbRow < _miRows; sbRow += SuperblockMi)
        {
            Array.Clear(_leftPartition);
            Array.Clear(_leftMode);
            foreach (byte[] left in _leftEntropy)
                Array.Clear(left);
            for (int sbCol = 0; sbCol < _miCols; sbCol += SuperblockMi)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                if (_settings.ForcedTransform is (TxSize size, TxType type))
                    ForcedPartition(sbRow, sbCol, SuperblockMi, size, type);
                else
                    Partition(sbRow, sbCol, SuperblockMi);
            }
        }

        return _writer.Finish();
    }

    // write_modes_sb and write_partition: split down to 8x8, where every block is PARTITION_NONE. MiRows and MiCols
    // are even, so an 8x8 block inside the frame always has its rows and columns.
    private void Partition(int r, int c, int n4)
    {
        if (r >= _miRows || c >= _miCols)
            return;
        int bsl = System.Numerics.BitOperations.Log2((uint)n4) - 1;
        int above = (_abovePartition[c] >> bsl) & 1;
        int left = (_leftPartition[r & (SuperblockMi - 1)] >> bsl) & 1;
        Span<ushort> cdf = _fc.PartitionCdf(left * 2 + above + bsl * 4);
        if (n4 == 2)
        {
            _writer.WriteSymbol(PartitionNone, cdf, 4);
            EncodeBlock(r, c);
            _abovePartition.AsSpan(c, 2).Fill(PartitionContext8x8);
            _leftPartition.AsSpan(r & (SuperblockMi - 1), 2).Fill(PartitionContext8x8);
            return;
        }

        int half = n4 / 2;
        bool hasRows = r + half < _miRows;
        bool hasCols = c + half < _miCols;
        if (hasRows && hasCols)
            _writer.WriteSymbol(PartitionSplit, cdf, 10);
        else if (hasCols)
            WriteSplitOrNot(cdf, [PartitionVert, PartitionSplit, PartitionHorzA, PartitionVertA, PartitionVertB, PartitionVert4]);
        else if (hasRows)
            WriteSplitOrNot(cdf, [PartitionHorz, PartitionSplit, PartitionHorzA, PartitionHorzB, PartitionVertA, PartitionHorz4]);

        Partition(r, c, half);
        Partition(r, c + half, half);
        Partition(r + half, c, half);
        Partition(r + half, c + half, half);
    }

    // write_modes_sb under TX_MODE_LARGEST for a test that forces one transform: every block takes the shape whose
    // largest transform is that size (PARTITION_SPLIT down to it, PARTITION_HORZ or _VERT for 2:1, PARTITION_HORZ_4 or
    // _VERT_4 for 4:1, PARTITION_SPLIT of an 8x8 block for 4x4), then update_ext_partition_context.
    private void ForcedPartition(int r, int c, int n4, TxSize size, TxType type)
    {
        int bw4 = TxSizes.Width(size) >> 2;
        int bh4 = TxSizes.Height(size) >> 2;
        int bsl = System.Numerics.BitOperations.Log2((uint)n4) - 1;
        int above = (_abovePartition[c] >> bsl) & 1;
        int left = (_leftPartition[r & (SuperblockMi - 1)] >> bsl) & 1;
        Span<ushort> cdf = _fc.PartitionCdf(left * 2 + above + bsl * 4);
        int symbols = n4 == 2 ? 4 : 10;
        int longSide = Math.Max(bw4, bh4);
        int quarter = n4 / 4;
        int half = n4 / 2;
        if (longSide < n4 && n4 > 2)
        {
            _writer.WriteSymbol(PartitionSplit, cdf, symbols);
            ForcedPartition(r, c, half, size, type);
            ForcedPartition(r, c + half, half, size, type);
            ForcedPartition(r + half, c, half, size, type);
            ForcedPartition(r + half, c + half, half, size, type);
            return;
        }

        if (bw4 == 1 && bh4 == 1)
        {
            _writer.WriteSymbol(PartitionSplit, cdf, symbols);
            for (int i = 0; i < 4; i++)
                EncodeForcedBlock(r + (i >> 1), c + (i & 1), size, type);
        }
        else if (bw4 == bh4)
        {
            _writer.WriteSymbol(PartitionNone, cdf, symbols);
            EncodeForcedBlock(r, c, size, type);
        }
        else if (bw4 == 2 * bh4 || bh4 == 2 * bw4)
        {
            _writer.WriteSymbol(bw4 > bh4 ? PartitionHorz : PartitionVert, cdf, symbols);
            EncodeForcedBlock(r, c, size, type);
            EncodeForcedBlock(bw4 > bh4 ? r + half : r, bw4 > bh4 ? c : c + half, size, type);
        }
        else
        {
            _writer.WriteSymbol(bw4 > bh4 ? PartitionHorz4 : PartitionVert4, cdf, symbols);
            for (int i = 0; i < 4; i++)
                EncodeForcedBlock(bw4 > bh4 ? r + i * quarter : r, bw4 > bh4 ? c : c + i * quarter, size, type);
        }

        _abovePartition.AsSpan(c, n4).Fill((byte)(PartitionContextBase - bw4));
        _leftPartition.AsSpan(r & (SuperblockMi - 1), n4).Fill((byte)(PartitionContextBase - bh4));
    }

    // write_intra_frame_mode_info of a Mono block whose transform covers it: skip_txfm 0, DC_PRED, use_filter_intra 0
    // where av1_filter_intra_allowed_bsize allows it (both sides at most 32).
    private void EncodeForcedBlock(int r, int c, TxSize size, TxType type)
    {
        _writer.WriteSymbol(0, _fc.SkipTxfmCdfs(0), 2);
        _writer.WriteSymbol((int)PredictionMode.Dc, _fc.KfYCdf(0, 0), 13);
        if (TxSizes.Width(size) <= 32 && TxSizes.Height(size) <= 32)
            _writer.WriteSymbol(0, _fc.FilterIntraCdfs(BlockSizeOf(size)), 2);
        IntraBlock block = Geometry(0, r, c, (BlockSize)BlockSizeOf(size), 0);
        TransformBlock(0, c * 4, r * 4, size, type, false, block, 0, 0, PredictionMode.Dc, 0, null);
    }

    // The BLOCK_SIZE of a block whose sides are the transform's, in libaom's order.
    private static int BlockSizeOf(TxSize size) =>
        size switch
        {
            TxSize.Tx4x4 => 0,
            TxSize.Tx4x8 => 1,
            TxSize.Tx8x4 => 2,
            TxSize.Tx8x8 => 3,
            TxSize.Tx8x16 => 4,
            TxSize.Tx16x8 => 5,
            TxSize.Tx16x16 => 6,
            TxSize.Tx16x32 => 7,
            TxSize.Tx32x16 => 8,
            TxSize.Tx32x32 => 9,
            TxSize.Tx32x64 => 10,
            TxSize.Tx64x32 => 11,
            TxSize.Tx64x64 => 12,
            TxSize.Tx4x16 => 16,
            TxSize.Tx16x4 => 17,
            TxSize.Tx8x32 => 18,
            TxSize.Tx32x8 => 19,
            TxSize.Tx16x64 => 20,
            _ => 21,
        };

    // partition_gather_vert_alike and partition_gather_horz_alike, then aom_write_cdf of PARTITION_SPLIT: the
    // gathered two-symbol CDF does not adapt.
    private void WriteSplitOrNot(ReadOnlySpan<ushort> cdf, ReadOnlySpan<int> gathered)
    {
        int probability = Cdf.ProbabilityTop;
        foreach (int element in gathered)
            probability -= (element > 0 ? cdf[element - 1] : Cdf.ProbabilityTop) - cdf[element];
        Span<ushort> split = [(ushort)(Cdf.ProbabilityTop - probability), 0, 0];
        _writer.WriteSymbol(1, split, 2);
    }

    // write_intra_frame_mode_info and the block's coefficients. Every block codes skip_txfm 0, so the skip context
    // is 0; the y mode contexts come from the above and left blocks' modes (intra_mode_context, DC_PRED where a
    // neighbour is outside the frame). CfL is allowed for an 8x8 block, and in a lossless frame only where the chroma
    // block is 4x4 (is_cfl_allowed). A lossless block codes each plane as 4x4 transforms in raster order (TX_MODE
    // ONLY_4X4).
    private void EncodeBlock(int r, int c)
    {
        (PredictionMode mode, int angleDelta, FilterIntraMode? filter) = _settings.ForcedMode ?? (PredictionMode.Dc, 0, null);
        PredictionMode aboveMode = r > 0 ? _aboveMode[c] : PredictionMode.Dc;
        PredictionMode leftMode = c > 0 ? _leftMode[r & (SuperblockMi - 1)] : PredictionMode.Dc;
        _writer.WriteSymbol(0, _fc.SkipTxfmCdfs(0), 2);
        _writer.WriteSymbol((int)mode, _fc.KfYCdf(ModeContext[(int)aboveMode], ModeContext[(int)leftMode]), 13);
        if (IntraPredictor.IsDirectional(mode))
            _writer.WriteSymbol(angleDelta + IntraPredictor.MaxAngleDelta, _fc.AngleDeltaCdf(mode - PredictionMode.V), 7);
        if (_planes > 1)
        {
            bool cflAllowed = !_lossless || (_subX == 1 && _subY == 1);
            _writer.WriteSymbol(UvDcPred, _fc.UvModeCdf(cflAllowed ? 1 : 0, (int)mode), cflAllowed ? 14 : 13);
        }

        if (mode == PredictionMode.Dc)
        {
            _writer.WriteSymbol(filter is null ? 0 : 1, _fc.FilterIntraCdfs(Block8x8), 2);
            if (filter is FilterIntraMode filterMode)
                _writer.WriteSymbol((int)filterMode, _fc.FilterIntraModeCdf(), 5);
        }

        _aboveMode.AsSpan(c, 2).Fill(mode);
        _leftMode.AsSpan(r & (SuperblockMi - 1), 2).Fill(mode);
        int edgeType = (r > 0 && IsSmooth(aboveMode)) || (c > 0 && IsSmooth(leftMode)) ? 1 : 0;

        for (int p = 0; p < _planes; p++)
        {
            int blockWidth = p == 0 ? 8 : 8 >> _subX;
            int blockHeight = p == 0 ? 8 : 8 >> _subY;
            int x = p == 0 ? c * 4 : (c * 4) >> _subX;
            int y = p == 0 ? r * 4 : (r * 4) >> _subY;
            TxSize txSize = _lossless ? TxSize.Tx4x4 : BlockTransform(blockWidth, blockHeight);
            int txWidth = TxSizes.Width(txSize);
            int txHeight = TxSizes.Height(txSize);
            bool blockLargerThanTx = blockWidth * blockHeight > txWidth * txHeight;
            IntraBlock block = Geometry(p, r, c, BlockSize.Block8x8, p == 0 ? edgeType : 0);
            for (int ty = 0; ty < blockHeight; ty += txHeight)
            {
                for (int tx = 0; tx < blockWidth; tx += txWidth)
                {
                    if (p == 0)
                        TransformBlock(
                            p,
                            x + tx,
                            y + ty,
                            txSize,
                            TxType.DctDct,
                            blockLargerThanTx,
                            block,
                            ty >> 2,
                            tx >> 2,
                            mode,
                            angleDelta,
                            filter
                        );
                    else
                        TransformBlock(
                            p,
                            x + tx,
                            y + ty,
                            txSize,
                            TxType.DctDct,
                            blockLargerThanTx,
                            block,
                            ty >> 2,
                            tx >> 2,
                            PredictionMode.Dc,
                            0,
                            null
                        );
                }
            }
        }
    }

    // intra_mode_context, by PREDICTION_MODE.
    private static ReadOnlySpan<byte> ModeContext => [0, 1, 2, 3, 4, 4, 4, 4, 3, 0, 1, 2, 0];

    private static bool IsSmooth(PredictionMode mode) =>
        mode is PredictionMode.Smooth or PredictionMode.SmoothV or PredictionMode.SmoothH;

    // The MACROBLOCKD state av1_predict_intra_block reads for one plane of the block at (r, c) in 4x4 units. Every
    // block is at least 8x8, so chroma_up_available and chroma_left_available are up_available and left_available.
    private IntraBlock Geometry(int plane, int r, int c, BlockSize size, int edgeFilterType)
    {
        int sx = plane == 0 ? 0 : _subX;
        int sy = plane == 0 ? 0 : _subY;
        return new IntraBlock
        {
            SuperblockSize = BlockSize.Block64x64,
            Size = size,
            Partition = PartitionType.None,
            MiRow = r,
            MiCol = c,
            MiRows = _miRows,
            MiCols = _miCols,
            SubX = sx,
            SubY = sy,
            HaveTop = r > 0,
            HaveLeft = c > 0,
            PlaneWidth = Math.Max(BlockSizes.Width(size) >> sx, 4),
            PlaneHeight = Math.Max(BlockSizes.Height(size) >> sy, 4),
            EnableEdgeFilter = Av1SequenceHeader.EnableIntraEdgeFilter,
            EdgeFilterType = edgeFilterType,
        };
    }

    // The largest transform of an 8x8 block's plane block: 8x8, 4x8 or 4x4.
    private static TxSize BlockTransform(int width, int height) =>
        (width, height) switch
        {
            (8, 8) => TxSize.Tx8x8,
            (4, 8) => TxSize.Tx4x8,
            _ => TxSize.Tx4x4,
        };

    // One transform block: the intra prediction at (rowOff, colOff) of its plane block, the forward transform (the 4x4
    // Walsh-Hadamard in a lossless frame), quantize_b, the coefficients, then the decoder's reconstruction
    // (decodetxb.c's dequantisation with the size's scale shift, the inverse transform). blockLargerThanTx is the
    // plane block holding more pixels than the transform, which the coefficient contexts read.
    private void TransformBlock(
        int plane,
        int x,
        int y,
        TxSize txSize,
        TxType txType,
        bool blockLargerThanTx,
        in IntraBlock block,
        int rowOff,
        int colOff,
        PredictionMode mode,
        int angleDelta,
        FilterIntraMode? filter
    )
    {
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        int area = TxSizes.CodedArea(txSize);
        int scale = TxSizes.Scale(txSize);
        Av1Plane source = _source[plane];
        Av1Plane reconstruction = _reconstruction[plane];
        int stride = reconstruction.Width;
        ushort[] recon = reconstruction.Samples;

        IntraEdges edges = IntraEdge.Availability(block, txSize, rowOff, colOff, mode, angleDelta, filter is not null);
        IntraPredictor.Predict(mode, angleDelta, filter, txSize, edges, recon, y * stride + x, stride, _settings.BitDepth);
        Span<short> residual = stackalloc short[w * h];
        for (int i = 0; i < h; i++)
        {
            for (int j = 0; j < w; j++)
                residual[i * w + j] = (short)(source.Samples[(y + i) * stride + x + j] - recon[(y + i) * stride + x + j]);
        }

        Span<int> coeffs = stackalloc int[area];
        if (_lossless)
            ForwardTransform.Wht(residual, w, coeffs);
        else
            ForwardTransform.Apply(residual, w, coeffs, txSize, txType, _settings.BitDepth);
        Span<int> qcoeffs = stackalloc int[area];
        Span<int> dqcoeffs = stackalloc int[area];
        int eob = _quantizer.Quantize(coeffs, qcoeffs, dqcoeffs, txSize, txType, QuantizerKind.B);

        int sy = plane == 0 ? 0 : _subY;
        Span<byte> above = _aboveEntropy[plane].AsSpan(x >> 2, w >> 2);
        Span<byte> left = _leftEntropy[plane].AsSpan((y >> 2) & ((SuperblockMi >> sy) - 1), h >> 2);
        (int skipContext, int dcSignContext) = CoefficientWriter.Contexts(plane, txSize, blockLargerThanTx, above, left);
        var contexts = new EntropyContexts
        {
            Plane = plane,
            SkipContext = skipContext,
            DcSignContext = dcSignContext,
            IntraDirection = (int)(filter is FilterIntraMode filterMode ? FilterIntra.Direction(filterMode) : mode),
            BaseQIndex = _settings.BaseQIndex,
        };
        CoefficientWriter.Write(_writer, _fc, txSize, txType, qcoeffs, eob, ref contexts);
        above.Fill(contexts.Context);
        left.Fill(contexts.Context);

        if (eob == 0)
            return;
        Span<int> dequantized = dqcoeffs;
        int maximum = (1 << (7 + _settings.BitDepth)) - 1;
        int minimum = -(1 << (7 + _settings.BitDepth));
        for (int pos = 0; pos < area; pos++)
        {
            int level = Math.Abs(qcoeffs[pos]) & 0xFFFFF;
            int value = (int)((long)level * (pos == 0 ? _quantizer.DcDequant : _quantizer.AcDequant) & 0xFFFFFF) >> scale;
            dequantized[pos] = Math.Clamp(qcoeffs[pos] < 0 ? -value : value, minimum, maximum);
        }

        if (_lossless)
            InverseTransform.WhtAddTo(dequantized, recon.AsSpan(y * stride + x), stride, _settings.BitDepth, eob);
        else
            InverseTransform.AddTo(dequantized, recon.AsSpan(y * stride + x), stride, txSize, txType, _settings.BitDepth, eob);
    }
}
