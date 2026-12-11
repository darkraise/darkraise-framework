// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c, av1/encoder/av1_fwd_txfm1d.c, av1/encoder/av1_fwd_txfm2d.c, av1/common/av1_inv_txfm1d.c, av1/common/av1_inv_txfm2d.c, av1/common/av1_txfm.c, av1/common/av1_txfm.h, av1/common/quant_common.c, av1/common/av1_common_int.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// One coded frame: the sequence header OBU, the frame's OBUs and the picture a decoder reconstructs from them.
internal sealed record Av1EncodedFrame(byte[] SequenceHeaderObu, byte[] FrameObus, Av1Picture Reconstruction);

// The AV1 key-frame encoder. Every superblock splits down to 8x8 blocks coded PARTITION_NONE with DC_PRED, one
// DCT_DCT transform per plane block (8x8 luma, 4x4 or 8x8 chroma), a flat quantiser at the base qindex and no loop
// filter; the reconstruction is the decoder's (dequantise, inverse transform, add, clip).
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

    private const int ForwardCosBit = 13;
    private const int InverseCosBit = 12;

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
        _dcQ = DcQLookup[settings.BaseQIndex];
        _acQ = AcQLookup[settings.BaseQIndex];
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
        if (settings.BitDepth != 8 || source.Y.BitDepth != 8)
            throw new NotSupportedException("The AV1 encoder codes 8-bit pictures only for now.");
        if (settings.Layout == Av1ChromaLayout.Y422)
            throw new NotSupportedException("The AV1 encoder does not code 4:2:2 yet.");
        if (settings.Lossless)
            throw new NotSupportedException("The AV1 encoder does not code lossless frames yet.");
        if (settings.BaseQIndex is < 1 or > 255)
            throw new NotSupportedException($"The AV1 encoder codes a base qindex of 1 to 255, not {settings.BaseQIndex}.");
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

        TransformBlock(0, c * 4, r * 4, TxSize.Tx8x8, haveAbove, haveLeft);
        TxSize chroma = _subX == 1 ? TxSize.Tx4x4 : TxSize.Tx8x8;
        for (int p = 1; p < _planes; p++)
            TransformBlock(p, (c * 4) >> _subX, (r * 4) >> _subY, chroma, haveAbove, haveLeft);
    }

    private void TransformBlock(int plane, int x, int y, TxSize txSize, bool haveAbove, bool haveLeft)
    {
        int n = CoefficientWriter.Width(txSize);
        int log2 = System.Numerics.BitOperations.Log2((uint)n);
        Av1Plane source = _source[plane];
        Av1Plane reconstruction = _reconstruction[plane];
        int stride = reconstruction.Width;
        ushort[] recon = reconstruction.Samples;

        int prediction = DcPrediction(recon, stride, x, y, n, log2, haveAbove, haveLeft);
        Span<int> residual = stackalloc int[n * n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
                residual[i * n + j] = source.Samples[(y + i) * stride + x + j] - prediction;
        }

        Span<int> coeffs = stackalloc int[n * n];
        Forward(residual, coeffs, n);
        Span<int> qcoeffs = stackalloc int[n * n];
        ReadOnlySpan<short> scan = CoefficientWriter.Scan(txSize, TxType.DctDct);
        int eob = 0;
        for (int c = 0; c < n * n; c++)
        {
            int pos = scan[c];
            int step = pos == 0 ? _dcQ : _acQ;
            int level = (Math.Abs(coeffs[pos]) + (step >> 1)) / step;
            qcoeffs[pos] = coeffs[pos] < 0 ? -level : level;
            if (level != 0)
                eob = c + 1;
        }

        int sy = plane == 0 ? 0 : _subY;
        int units = n >> 2;
        Span<byte> above = _aboveEntropy[plane].AsSpan(x >> 2, units);
        Span<byte> left = _leftEntropy[plane].AsSpan((y >> 2) & ((SuperblockMi >> sy) - 1), units);
        (int skipContext, int dcSignContext) = CoefficientWriter.Contexts(plane, txSize, false, above, left);
        var contexts = new EntropyContexts
        {
            Plane = plane,
            SkipContext = skipContext,
            DcSignContext = dcSignContext,
            IntraDirection = DcPred,
            BaseQIndex = _settings.BaseQIndex,
        };
        CoefficientWriter.Write(_writer, _fc, txSize, TxType.DctDct, qcoeffs, eob, ref contexts);
        above.Fill(contexts.Context);
        left.Fill(contexts.Context);

        for (int i = 0; i < n; i++)
            recon.AsSpan((y + i) * stride + x, n).Fill((ushort)prediction);
        if (eob == 0)
            return;
        Span<int> dequantized = stackalloc int[n * n];
        int maximum = (1 << (7 + _settings.BitDepth)) - 1;
        int minimum = -(1 << (7 + _settings.BitDepth));
        for (int pos = 0; pos < n * n; pos++)
        {
            int level = Math.Abs(qcoeffs[pos]);
            int value = (int)((long)level * (pos == 0 ? _dcQ : _acQ) & 0xFFFFFF);
            dequantized[pos] = Math.Clamp(qcoeffs[pos] < 0 ? -value : value, minimum, maximum);
        }

        InverseAdd(dequantized, recon.AsSpan(y * stride + x), stride, n, _settings.BitDepth);
    }

    // The DC_PRED of spec section 7.11.2.4 from the reconstructed neighbours, inside the coded frame.
    private int DcPrediction(ushort[] recon, int stride, int x, int y, int n, int log2, bool haveAbove, bool haveLeft)
    {
        int sum = 0;
        if (haveAbove)
        {
            for (int i = 0; i < n; i++)
                sum += recon[(y - 1) * stride + x + i];
        }

        if (haveLeft)
        {
            for (int i = 0; i < n; i++)
                sum += recon[(y + i) * stride + x - 1];
        }

        if (haveAbove && haveLeft)
            return (sum + n) >> (log2 + 1);
        if (haveAbove || haveLeft)
            return (sum + (n >> 1)) >> log2;
        return 1 << (_settings.BitDepth - 1);
    }

    // fwd_txfm2d_c for DCT_DCT at 4x4 and 8x8: columns, then rows, the output column by column.
    private static void Forward(ReadOnlySpan<int> input, Span<int> output, int n)
    {
        int shift1 = n == 4 ? 0 : -1;
        Span<int> buffer = stackalloc int[n * n];
        Span<int> tempIn = stackalloc int[n];
        Span<int> tempOut = stackalloc int[n];
        for (int c = 0; c < n; c++)
        {
            for (int r = 0; r < n; r++)
                tempIn[r] = input[r * n + c];
            RoundShift(tempIn, -2);
            ForwardDct(tempIn, tempOut, n);
            RoundShift(tempOut, -shift1);
            for (int r = 0; r < n; r++)
                buffer[r * n + c] = tempOut[r];
        }

        for (int r = 0; r < n; r++)
        {
            ForwardDct(buffer.Slice(r * n, n), tempOut, n);
            for (int c = 0; c < n; c++)
                output[c * n + r] = tempOut[c];
        }
    }

    // inv_txfm2d_add_c for DCT_DCT at 4x4 and 8x8, adding to the prediction in place with clipping.
    private static void InverseAdd(ReadOnlySpan<int> input, Span<ushort> output, int stride, int n, int bitDepth)
    {
        int shift0 = n == 4 ? 0 : -1;
        const int shift1 = -4;
        const int stageRange = 16;
        Span<int> buffer = stackalloc int[n * n];
        Span<int> tempIn = stackalloc int[n];
        Span<int> tempOut = stackalloc int[n];
        for (int r = 0; r < n; r++)
        {
            for (int c = 0; c < n; c++)
                tempIn[c] = ClampValue(input[c * n + r], bitDepth + 8);
            InverseDct(tempIn, buffer.Slice(r * n, n), n, stageRange);
            RoundShift(buffer.Slice(r * n, n), -shift0);
        }

        int maximum = (1 << bitDepth) - 1;
        for (int c = 0; c < n; c++)
        {
            for (int r = 0; r < n; r++)
                tempIn[r] = ClampValue(buffer[r * n + c], Math.Max(bitDepth + 6, 16));
            InverseDct(tempIn, tempOut, n, stageRange);
            RoundShift(tempOut, -shift1);
            for (int r = 0; r < n; r++)
                output[r * stride + c] = (ushort)Math.Clamp(output[r * stride + c] + tempOut[r], 0, maximum);
        }
    }

    private static void ForwardDct(ReadOnlySpan<int> input, Span<int> output, int n)
    {
        if (n == 4)
            ForwardDct4(input, output);
        else
            ForwardDct8(input, output);
    }

    private static void InverseDct(ReadOnlySpan<int> input, Span<int> output, int n, int stageRange)
    {
        if (n == 4)
            InverseDct4(input, output, stageRange);
        else
            InverseDct8(input, output, stageRange);
    }

    // av1_fdct4.
    private static void ForwardDct4(ReadOnlySpan<int> input, Span<int> output)
    {
        const int bit = ForwardCosBit;
        int s0 = input[0] + input[3];
        int s1 = input[1] + input[2];
        int s2 = -input[2] + input[1];
        int s3 = -input[3] + input[0];
        output[0] = HalfBtf(Cos13[3], s0, Cos13[3], s1, bit);
        output[2] = HalfBtf(-Cos13[3], s1, Cos13[3], s0, bit);
        output[1] = HalfBtf(Cos13[5], s2, Cos13[1], s3, bit);
        output[3] = HalfBtf(Cos13[5], s3, -Cos13[1], s2, bit);
    }

    // av1_fdct8.
    private static void ForwardDct8(ReadOnlySpan<int> input, Span<int> output)
    {
        const int bit = ForwardCosBit;
        Span<int> a = stackalloc int[8];
        Span<int> b = stackalloc int[8];
        a[0] = input[0] + input[7];
        a[1] = input[1] + input[6];
        a[2] = input[2] + input[5];
        a[3] = input[3] + input[4];
        a[4] = -input[4] + input[3];
        a[5] = -input[5] + input[2];
        a[6] = -input[6] + input[1];
        a[7] = -input[7] + input[0];

        b[0] = a[0] + a[3];
        b[1] = a[1] + a[2];
        b[2] = -a[2] + a[1];
        b[3] = -a[3] + a[0];
        b[4] = a[4];
        b[5] = HalfBtf(-Cos13[3], a[5], Cos13[3], a[6], bit);
        b[6] = HalfBtf(Cos13[3], a[6], Cos13[3], a[5], bit);
        b[7] = a[7];

        a[0] = HalfBtf(Cos13[3], b[0], Cos13[3], b[1], bit);
        a[1] = HalfBtf(-Cos13[3], b[1], Cos13[3], b[0], bit);
        a[2] = HalfBtf(Cos13[5], b[2], Cos13[1], b[3], bit);
        a[3] = HalfBtf(Cos13[5], b[3], -Cos13[1], b[2], bit);
        a[4] = b[4] + b[5];
        a[5] = -b[5] + b[4];
        a[6] = -b[6] + b[7];
        a[7] = b[7] + b[6];

        b[0] = a[0];
        b[1] = a[1];
        b[2] = a[2];
        b[3] = a[3];
        b[4] = HalfBtf(Cos13[6], a[4], Cos13[0], a[7], bit);
        b[5] = HalfBtf(Cos13[2], a[5], Cos13[4], a[6], bit);
        b[6] = HalfBtf(Cos13[2], a[6], -Cos13[4], a[5], bit);
        b[7] = HalfBtf(Cos13[6], a[7], -Cos13[0], a[4], bit);

        output[0] = b[0];
        output[1] = b[4];
        output[2] = b[2];
        output[3] = b[6];
        output[4] = b[1];
        output[5] = b[5];
        output[6] = b[3];
        output[7] = b[7];
    }

    // av1_idct4.
    private static void InverseDct4(ReadOnlySpan<int> input, Span<int> output, int range)
    {
        const int bit = InverseCosBit;
        int a0 = input[0];
        int a1 = input[2];
        int a2 = input[1];
        int a3 = input[3];
        int b0 = HalfBtf(Cos12[3], a0, Cos12[3], a1, bit);
        int b1 = HalfBtf(Cos12[3], a0, -Cos12[3], a1, bit);
        int b2 = HalfBtf(Cos12[5], a2, -Cos12[1], a3, bit);
        int b3 = HalfBtf(Cos12[1], a2, Cos12[5], a3, bit);
        output[0] = ClampValue(b0 + b3, range);
        output[1] = ClampValue(b1 + b2, range);
        output[2] = ClampValue(b1 - b2, range);
        output[3] = ClampValue(b0 - b3, range);
    }

    // av1_idct8.
    private static void InverseDct8(ReadOnlySpan<int> input, Span<int> output, int range)
    {
        const int bit = InverseCosBit;
        Span<int> a = [input[0], input[4], input[2], input[6], input[1], input[5], input[3], input[7]];
        Span<int> b = stackalloc int[8];
        b[0] = a[0];
        b[1] = a[1];
        b[2] = a[2];
        b[3] = a[3];
        b[4] = HalfBtf(Cos12[6], a[4], -Cos12[0], a[7], bit);
        b[5] = HalfBtf(Cos12[2], a[5], -Cos12[4], a[6], bit);
        b[6] = HalfBtf(Cos12[4], a[5], Cos12[2], a[6], bit);
        b[7] = HalfBtf(Cos12[0], a[4], Cos12[6], a[7], bit);

        a[0] = HalfBtf(Cos12[3], b[0], Cos12[3], b[1], bit);
        a[1] = HalfBtf(Cos12[3], b[0], -Cos12[3], b[1], bit);
        a[2] = HalfBtf(Cos12[5], b[2], -Cos12[1], b[3], bit);
        a[3] = HalfBtf(Cos12[1], b[2], Cos12[5], b[3], bit);
        a[4] = ClampValue(b[4] + b[5], range);
        a[5] = ClampValue(b[4] - b[5], range);
        a[6] = ClampValue(-b[6] + b[7], range);
        a[7] = ClampValue(b[6] + b[7], range);

        b[0] = ClampValue(a[0] + a[3], range);
        b[1] = ClampValue(a[1] + a[2], range);
        b[2] = ClampValue(a[1] - a[2], range);
        b[3] = ClampValue(a[0] - a[3], range);
        b[4] = a[4];
        b[5] = HalfBtf(-Cos12[3], a[5], Cos12[3], a[6], bit);
        b[6] = HalfBtf(Cos12[3], a[5], Cos12[3], a[6], bit);
        b[7] = a[7];

        output[0] = ClampValue(b[0] + b[7], range);
        output[1] = ClampValue(b[1] + b[6], range);
        output[2] = ClampValue(b[2] + b[5], range);
        output[3] = ClampValue(b[3] + b[4], range);
        output[4] = ClampValue(b[3] - b[4], range);
        output[5] = ClampValue(b[2] - b[5], range);
        output[6] = ClampValue(b[1] - b[6], range);
        output[7] = ClampValue(b[0] - b[7], range);
    }

    // half_btf: the 32-bit products wrap as libaom's do before the 64-bit sum.
    private static int HalfBtf(int w0, int in0, int w1, int in1, int bit)
    {
        long result = (long)unchecked(w0 * in0) + unchecked(w1 * in1);
        return (int)((result + (1L << (bit - 1))) >> bit);
    }

    // av1_round_shift_array: a positive bit rounds right, a negative one scales left within int32.
    private static void RoundShift(Span<int> values, int bit)
    {
        if (bit == 0)
            return;
        for (int i = 0; i < values.Length; i++)
        {
            values[i] =
                bit > 0
                    ? (int)(((long)values[i] + (1L << (bit - 1))) >> bit)
                    : (int)Math.Clamp((long)values[i] << -bit, int.MinValue, int.MaxValue);
        }
    }

    private static int ClampValue(int value, int bit) => Math.Clamp(value, -(1 << (bit - 1)), (1 << (bit - 1)) - 1);

    // cospi[8], [16], [24], [32], [40], [48] and [56] of av1_cospi_arr_data at cos_bit 12 and 13.
    private static ReadOnlySpan<int> Cos12 => [4017, 3784, 3406, 2896, 2276, 1567, 799];

    private static ReadOnlySpan<int> Cos13 => [8035, 7568, 6811, 5793, 4551, 3135, 1598];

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
    // csharpier-ignore-end
}
