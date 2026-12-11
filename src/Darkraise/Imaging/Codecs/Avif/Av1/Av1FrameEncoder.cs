// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c, av1/common/quant_common.c, av1/common/av1_common_int.h, av1/common/common_data.h, av1/decoder/decodetxb.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// One coded frame: the sequence header OBU, the frame's OBUs and the picture a decoder reconstructs from them.
internal sealed record Av1EncodedFrame(byte[] SequenceHeaderObu, byte[] FrameObus, Av1Picture Reconstruction);

// The AV1 key-frame encoder. Every superblock splits down to 8x8 blocks coded PARTITION_NONE with DC_PRED, one
// DCT_DCT transform per plane block (8x8 luma; 4x4, 4x8 or 8x8 chroma for 4:2:0, 4:2:2 or 4:4:4), a flat quantiser at
// the base qindex and no loop filter, at 8, 10 or 12 bits; the reconstruction is the decoder's (dequantise, inverse
// transform, add, clip).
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
    private const int DcPred = 0;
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
    private readonly int _dcQ;
    private readonly int _acQ;
    private readonly Av1Plane[] _source;
    private readonly Av1Plane[] _reconstruction;
    private readonly byte[] _abovePartition;
    private readonly byte[] _leftPartition = new byte[SuperblockMi];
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
        (_dcQ, _acQ) = settings.BitDepth switch
        {
            8 => (DcQLookup[settings.BaseQIndex], AcQLookup[settings.BaseQIndex]),
            10 => (DcQLookup10[settings.BaseQIndex], AcQLookup10[settings.BaseQIndex]),
            _ => (DcQLookup12[settings.BaseQIndex], AcQLookup12[settings.BaseQIndex]),
        };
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

        if (settings.Lossless)
            throw new NotSupportedException("The AV1 encoder does not code lossless frames yet.");
        if (settings.BaseQIndex is < 1 or > 255)
            throw new NotSupportedException($"The AV1 encoder codes a base qindex of 1 to 255, not {settings.BaseQIndex}.");
        if (settings.ForcedTransform is (TxSize size, TxType type))
        {
            if (source.Layout != Av1ChromaLayout.Mono || source.Y.Width % 64 != 0 || source.Y.Height % 64 != 0)
                throw new ArgumentException(
                    "A forced transform codes Mono pictures of whole 64x64 superblocks.",
                    nameof(settings)
                );
            if (!TxSizes.Allows(TxSizes.IntraSet(size), type))
                throw new ArgumentException($"An intra {size} block cannot use {type}.", nameof(settings));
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
        _writer.WriteSymbol(DcPred, _fc.KfYCdf(0, 0), 13);
        if (TxSizes.Width(size) <= 32 && TxSizes.Height(size) <= 32)
            _writer.WriteSymbol(0, _fc.FilterIntraCdfs(BlockSizeOf(size)), 2);
        TransformBlock(0, c * 4, r * 4, size, type, r > 0, c > 0);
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
    // is 0; DC_PRED everywhere makes the y mode contexts 0; CfL is allowed for an 8x8 block.
    private void EncodeBlock(int r, int c)
    {
        bool haveAbove = r > 0;
        bool haveLeft = c > 0;
        _writer.WriteSymbol(0, _fc.SkipTxfmCdfs(0), 2);
        _writer.WriteSymbol(DcPred, _fc.KfYCdf(0, 0), 13);
        if (_planes > 1)
            _writer.WriteSymbol(UvDcPred, _fc.UvModeCdf(1, DcPred), 14);
        _writer.WriteSymbol(0, _fc.FilterIntraCdfs(Block8x8), 2);

        TransformBlock(0, c * 4, r * 4, TxSize.Tx8x8, TxType.DctDct, haveAbove, haveLeft);
        TxSize chroma =
            _subX == 0 ? TxSize.Tx8x8
            : _subY == 0 ? TxSize.Tx4x8
            : TxSize.Tx4x4;
        for (int p = 1; p < _planes; p++)
            TransformBlock(p, (c * 4) >> _subX, (r * 4) >> _subY, chroma, TxType.DctDct, haveAbove, haveLeft);
    }

    // One transform block: DC prediction, the forward transform, a rounding quantiser, the coefficients, then the
    // decoder's reconstruction (decodetxb.c's dequantisation with the size's scale shift, the inverse transform).
    private void TransformBlock(int plane, int x, int y, TxSize txSize, TxType txType, bool haveAbove, bool haveLeft)
    {
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        int area = TxSizes.CodedArea(txSize);
        int scale = TxSizes.Scale(txSize);
        Av1Plane source = _source[plane];
        Av1Plane reconstruction = _reconstruction[plane];
        int stride = reconstruction.Width;
        ushort[] recon = reconstruction.Samples;

        int prediction = DcPrediction(recon, stride, x, y, w, h, haveAbove, haveLeft);
        Span<short> residual = stackalloc short[w * h];
        for (int i = 0; i < h; i++)
        {
            for (int j = 0; j < w; j++)
                residual[i * w + j] = (short)(source.Samples[(y + i) * stride + x + j] - prediction);
        }

        Span<int> coeffs = stackalloc int[area];
        ForwardTransform.Apply(residual, w, coeffs, txSize, txType, _settings.BitDepth);
        Span<int> qcoeffs = stackalloc int[area];
        ReadOnlySpan<short> scan = TxSizes.Scan(txSize, txType);
        int eob = 0;
        for (int c = 0; c < area; c++)
        {
            int pos = scan[c];
            int step = pos == 0 ? _dcQ : _acQ;
            int level = ((Math.Abs(coeffs[pos]) << scale) + (step >> 1)) / step;
            qcoeffs[pos] = coeffs[pos] < 0 ? -level : level;
            if (level != 0)
                eob = c + 1;
        }

        int sy = plane == 0 ? 0 : _subY;
        Span<byte> above = _aboveEntropy[plane].AsSpan(x >> 2, w >> 2);
        Span<byte> left = _leftEntropy[plane].AsSpan((y >> 2) & ((SuperblockMi >> sy) - 1), h >> 2);
        (int skipContext, int dcSignContext) = CoefficientWriter.Contexts(plane, txSize, false, above, left);
        var contexts = new EntropyContexts
        {
            Plane = plane,
            SkipContext = skipContext,
            DcSignContext = dcSignContext,
            IntraDirection = DcPred,
            BaseQIndex = _settings.BaseQIndex,
        };
        CoefficientWriter.Write(_writer, _fc, txSize, txType, qcoeffs, eob, ref contexts);
        above.Fill(contexts.Context);
        left.Fill(contexts.Context);

        for (int i = 0; i < h; i++)
            recon.AsSpan((y + i) * stride + x, w).Fill((ushort)prediction);
        if (eob == 0)
            return;
        Span<int> dequantized = stackalloc int[area];
        int maximum = (1 << (7 + _settings.BitDepth)) - 1;
        int minimum = -(1 << (7 + _settings.BitDepth));
        for (int pos = 0; pos < area; pos++)
        {
            int level = Math.Abs(qcoeffs[pos]) & 0xFFFFF;
            int value = (int)((long)level * (pos == 0 ? _dcQ : _acQ) & 0xFFFFFF) >> scale;
            dequantized[pos] = Math.Clamp(qcoeffs[pos] < 0 ? -value : value, minimum, maximum);
        }

        InverseTransform.AddTo(dequantized, recon.AsSpan(y * stride + x), stride, txSize, txType, _settings.BitDepth, eob);
    }

    // The DC_PRED of spec section 7.11.2.4 from the reconstructed neighbours, inside the coded frame.
    private int DcPrediction(ushort[] recon, int stride, int x, int y, int w, int h, bool haveAbove, bool haveLeft)
    {
        int sum = 0;
        if (haveAbove)
        {
            for (int i = 0; i < w; i++)
                sum += recon[(y - 1) * stride + x + i];
        }

        if (haveLeft)
        {
            for (int i = 0; i < h; i++)
                sum += recon[(y + i) * stride + x - 1];
        }

        if (haveAbove && haveLeft)
            return (sum + ((w + h) >> 1)) / (w + h);
        if (haveAbove)
            return (sum + (w >> 1)) >> System.Numerics.BitOperations.Log2((uint)w);
        if (haveLeft)
            return (sum + (h >> 1)) >> System.Numerics.BitOperations.Log2((uint)h);
        return 1 << (_settings.BitDepth - 1);
    }

    // dc_qlookup_QTX and ac_qlookup_QTX: the 8-bit quantiser steps by qindex.
    // csharpier-ignore-start
    private static ReadOnlySpan<short> DcQLookup =>
    [
        4, 8, 8, 9, 10, 11, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19,
        20, 21, 22, 23, 24, 25, 26, 26, 27, 28, 29, 30, 31, 32, 32, 33,
        34, 35, 36, 37, 38, 38, 39, 40, 41, 42, 43, 43, 44, 45, 46, 47,
        48, 48, 49, 50, 51, 52, 53, 53, 54, 55, 56, 57, 57, 58, 59, 60,
        61, 62, 62, 63, 64, 65, 66, 66, 67, 68, 69, 70, 70, 71, 72, 73,
        74, 74, 75, 76, 77, 78, 78, 79, 80, 81, 81, 82, 83, 84, 85, 85,
        87, 88, 90, 92, 93, 95, 96, 98, 99, 101, 102, 104, 105, 107, 108, 110,
        111, 113, 114, 116, 117, 118, 120, 121, 123, 125, 127, 129, 131, 134, 136, 138,
        140, 142, 144, 146, 148, 150, 152, 154, 156, 158, 161, 164, 166, 169, 172, 174,
        177, 180, 182, 185, 187, 190, 192, 195, 199, 202, 205, 208, 211, 214, 217, 220,
        223, 226, 230, 233, 237, 240, 243, 247, 250, 253, 257, 261, 265, 269, 272, 276,
        280, 284, 288, 292, 296, 300, 304, 309, 313, 317, 322, 326, 330, 335, 340, 344,
        349, 354, 359, 364, 369, 374, 379, 384, 389, 395, 400, 406, 411, 417, 423, 429,
        435, 441, 447, 454, 461, 467, 475, 482, 489, 497, 505, 513, 522, 530, 539, 549,
        559, 569, 579, 590, 602, 614, 626, 640, 654, 668, 684, 700, 717, 736, 755, 775,
        796, 819, 843, 869, 896, 925, 955, 988, 1022, 1058, 1098, 1139, 1184, 1232, 1282, 1336,
    ];

    private static ReadOnlySpan<short> AcQLookup =>
    [
        4, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22,
        23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38,
        39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54,
        55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70,
        71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86,
        87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102,
        104, 106, 108, 110, 112, 114, 116, 118, 120, 122, 124, 126, 128, 130, 132, 134,
        136, 138, 140, 142, 144, 146, 148, 150, 152, 155, 158, 161, 164, 167, 170, 173,
        176, 179, 182, 185, 188, 191, 194, 197, 200, 203, 207, 211, 215, 219, 223, 227,
        231, 235, 239, 243, 247, 251, 255, 260, 265, 270, 275, 280, 285, 290, 295, 300,
        305, 311, 317, 323, 329, 335, 341, 347, 353, 359, 366, 373, 380, 387, 394, 401,
        408, 416, 424, 432, 440, 448, 456, 465, 474, 483, 492, 501, 510, 520, 530, 540,
        550, 560, 571, 582, 593, 604, 615, 627, 639, 651, 663, 676, 689, 702, 715, 729,
        743, 757, 771, 786, 801, 816, 832, 848, 864, 881, 898, 915, 933, 951, 969, 988,
        1007, 1026, 1046, 1066, 1087, 1108, 1129, 1151, 1173, 1196, 1219, 1243, 1267, 1292, 1317, 1343,
        1369, 1396, 1423, 1451, 1479, 1508, 1537, 1567, 1597, 1628, 1660, 1692, 1725, 1759, 1793, 1828,
    ];

    // dc_qlookup_10_QTX, ac_qlookup_10_QTX, dc_qlookup_12_QTX and ac_qlookup_12_QTX: the 10-bit and 12-bit steps.
    private static ReadOnlySpan<short> DcQLookup10 =>
    [
        4, 9, 10, 13, 15, 17, 20, 22, 25, 28, 31, 34, 37, 40, 43, 47,
        50, 53, 57, 60, 64, 68, 71, 75, 78, 82, 86, 90, 93, 97, 101, 105,
        109, 113, 116, 120, 124, 128, 132, 136, 140, 143, 147, 151, 155, 159, 163, 166,
        170, 174, 178, 182, 185, 189, 193, 197, 200, 204, 208, 212, 215, 219, 223, 226,
        230, 233, 237, 241, 244, 248, 251, 255, 259, 262, 266, 269, 273, 276, 280, 283,
        287, 290, 293, 297, 300, 304, 307, 310, 314, 317, 321, 324, 327, 331, 334, 337,
        343, 350, 356, 362, 369, 375, 381, 387, 394, 400, 406, 412, 418, 424, 430, 436,
        442, 448, 454, 460, 466, 472, 478, 484, 490, 499, 507, 516, 525, 533, 542, 550,
        559, 567, 576, 584, 592, 601, 609, 617, 625, 634, 644, 655, 666, 676, 687, 698,
        708, 718, 729, 739, 749, 759, 770, 782, 795, 807, 819, 831, 844, 856, 868, 880,
        891, 906, 920, 933, 947, 961, 975, 988, 1001, 1015, 1030, 1045, 1061, 1076, 1090, 1105,
        1120, 1137, 1153, 1170, 1186, 1202, 1218, 1236, 1253, 1271, 1288, 1306, 1323, 1342, 1361, 1379,
        1398, 1416, 1436, 1456, 1476, 1496, 1516, 1537, 1559, 1580, 1601, 1624, 1647, 1670, 1692, 1717,
        1741, 1766, 1791, 1817, 1844, 1871, 1900, 1929, 1958, 1990, 2021, 2054, 2088, 2123, 2159, 2197,
        2236, 2276, 2319, 2363, 2410, 2458, 2508, 2561, 2616, 2675, 2737, 2802, 2871, 2944, 3020, 3102,
        3188, 3280, 3375, 3478, 3586, 3702, 3823, 3953, 4089, 4236, 4394, 4559, 4737, 4929, 5130, 5347,
    ];

    private static ReadOnlySpan<short> AcQLookup10 =>
    [
        4, 9, 11, 13, 16, 18, 21, 24, 27, 30, 33, 37, 40, 44, 48, 51,
        55, 59, 63, 67, 71, 75, 79, 83, 88, 92, 96, 100, 105, 109, 114, 118,
        122, 127, 131, 136, 140, 145, 149, 154, 158, 163, 168, 172, 177, 181, 186, 190,
        195, 199, 204, 208, 213, 217, 222, 226, 231, 235, 240, 244, 249, 253, 258, 262,
        267, 271, 275, 280, 284, 289, 293, 297, 302, 306, 311, 315, 319, 324, 328, 332,
        337, 341, 345, 349, 354, 358, 362, 367, 371, 375, 379, 384, 388, 392, 396, 401,
        409, 417, 425, 433, 441, 449, 458, 466, 474, 482, 490, 498, 506, 514, 523, 531,
        539, 547, 555, 563, 571, 579, 588, 596, 604, 616, 628, 640, 652, 664, 676, 688,
        700, 713, 725, 737, 749, 761, 773, 785, 797, 809, 825, 841, 857, 873, 889, 905,
        922, 938, 954, 970, 986, 1002, 1018, 1038, 1058, 1078, 1098, 1118, 1138, 1158, 1178, 1198,
        1218, 1242, 1266, 1290, 1314, 1338, 1362, 1386, 1411, 1435, 1463, 1491, 1519, 1547, 1575, 1603,
        1631, 1663, 1695, 1727, 1759, 1791, 1823, 1859, 1895, 1931, 1967, 2003, 2039, 2079, 2119, 2159,
        2199, 2239, 2283, 2327, 2371, 2415, 2459, 2507, 2555, 2603, 2651, 2703, 2755, 2807, 2859, 2915,
        2971, 3027, 3083, 3143, 3203, 3263, 3327, 3391, 3455, 3523, 3591, 3659, 3731, 3803, 3876, 3952,
        4028, 4104, 4184, 4264, 4348, 4432, 4516, 4604, 4692, 4784, 4876, 4972, 5068, 5168, 5268, 5372,
        5476, 5584, 5692, 5804, 5916, 6032, 6148, 6268, 6388, 6512, 6640, 6768, 6900, 7036, 7172, 7312,
    ];

    private static ReadOnlySpan<short> DcQLookup12 =>
    [
        4, 12, 18, 25, 33, 41, 50, 60, 70, 80, 91, 103, 115, 127, 140, 153,
        166, 180, 194, 208, 222, 237, 251, 266, 281, 296, 312, 327, 343, 358, 374, 390,
        405, 421, 437, 453, 469, 484, 500, 516, 532, 548, 564, 580, 596, 611, 627, 643,
        659, 674, 690, 706, 721, 737, 752, 768, 783, 798, 814, 829, 844, 859, 874, 889,
        904, 919, 934, 949, 964, 978, 993, 1008, 1022, 1037, 1051, 1065, 1080, 1094, 1108, 1122,
        1136, 1151, 1165, 1179, 1192, 1206, 1220, 1234, 1248, 1261, 1275, 1288, 1302, 1315, 1329, 1342,
        1368, 1393, 1419, 1444, 1469, 1494, 1519, 1544, 1569, 1594, 1618, 1643, 1668, 1692, 1717, 1741,
        1765, 1789, 1814, 1838, 1862, 1885, 1909, 1933, 1957, 1992, 2027, 2061, 2096, 2130, 2165, 2199,
        2233, 2267, 2300, 2334, 2367, 2400, 2434, 2467, 2499, 2532, 2575, 2618, 2661, 2704, 2746, 2788,
        2830, 2872, 2913, 2954, 2995, 3036, 3076, 3127, 3177, 3226, 3275, 3324, 3373, 3421, 3469, 3517,
        3565, 3621, 3677, 3733, 3788, 3843, 3897, 3951, 4005, 4058, 4119, 4181, 4241, 4301, 4361, 4420,
        4479, 4546, 4612, 4677, 4742, 4807, 4871, 4942, 5013, 5083, 5153, 5222, 5291, 5367, 5442, 5517,
        5591, 5665, 5745, 5825, 5905, 5984, 6063, 6149, 6234, 6319, 6404, 6495, 6587, 6678, 6769, 6867,
        6966, 7064, 7163, 7269, 7376, 7483, 7599, 7715, 7832, 7958, 8085, 8214, 8352, 8492, 8635, 8788,
        8945, 9104, 9275, 9450, 9639, 9832, 10031, 10245, 10465, 10702, 10946, 11210, 11482, 11776, 12081, 12409,
        12750, 13118, 13501, 13913, 14343, 14807, 15290, 15812, 16356, 16943, 17575, 18237, 18949, 19718, 20521, 21387,
    ];

    private static ReadOnlySpan<short> AcQLookup12 =>
    [
        4, 13, 19, 27, 35, 44, 54, 64, 75, 87, 99, 112, 126, 139, 154, 168,
        183, 199, 214, 230, 247, 263, 280, 297, 314, 331, 349, 366, 384, 402, 420, 438,
        456, 475, 493, 511, 530, 548, 567, 586, 604, 623, 642, 660, 679, 698, 716, 735,
        753, 772, 791, 809, 828, 846, 865, 884, 902, 920, 939, 957, 976, 994, 1012, 1030,
        1049, 1067, 1085, 1103, 1121, 1139, 1157, 1175, 1193, 1211, 1229, 1246, 1264, 1282, 1299, 1317,
        1335, 1352, 1370, 1387, 1405, 1422, 1440, 1457, 1474, 1491, 1509, 1526, 1543, 1560, 1577, 1595,
        1627, 1660, 1693, 1725, 1758, 1791, 1824, 1856, 1889, 1922, 1954, 1987, 2020, 2052, 2085, 2118,
        2150, 2183, 2216, 2248, 2281, 2313, 2346, 2378, 2411, 2459, 2508, 2556, 2605, 2653, 2701, 2750,
        2798, 2847, 2895, 2943, 2992, 3040, 3088, 3137, 3185, 3234, 3298, 3362, 3426, 3491, 3555, 3619,
        3684, 3748, 3812, 3876, 3941, 4005, 4069, 4149, 4230, 4310, 4390, 4470, 4550, 4631, 4711, 4791,
        4871, 4967, 5064, 5160, 5256, 5352, 5448, 5544, 5641, 5737, 5849, 5961, 6073, 6185, 6297, 6410,
        6522, 6650, 6778, 6906, 7034, 7162, 7290, 7435, 7579, 7723, 7867, 8011, 8155, 8315, 8475, 8635,
        8795, 8956, 9132, 9308, 9484, 9660, 9836, 10028, 10220, 10412, 10604, 10812, 11020, 11228, 11437, 11661,
        11885, 12109, 12333, 12573, 12813, 13053, 13309, 13565, 13821, 14093, 14365, 14637, 14925, 15213, 15502, 15806,
        16110, 16414, 16734, 17054, 17390, 17726, 18062, 18414, 18766, 19134, 19502, 19886, 20270, 20670, 21070, 21486,
        21902, 22334, 22766, 23214, 23662, 24126, 24590, 25070, 25551, 26047, 26559, 27071, 27599, 28143, 28687, 29247,
    ];
    // csharpier-ignore-end
}
