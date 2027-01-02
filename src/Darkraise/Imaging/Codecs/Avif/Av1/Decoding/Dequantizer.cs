// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodetxb.c, av1/decoder/decodeframe.c, av1/common/quant_common.c, av1/common/av1_common_int.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// av1_read_coeffs_txb's dequantisation of one frame: each quantized level times its step (seg_dequant_QTX of the
// block's segment at the block's qindex, weighted by the plane's quantizer matrix where the frame uses one), masked
// and shifted by the transform size's scale as libaom does, then clamped to the inverse transform's input range.
internal sealed partial class Dequantizer
{
    // NUM_QM_LEVELS - 1: the flat level, which has no matrix.
    private const int FlatLevel = 15;

    // AOM_QM_BITS.
    private const int QmBits = 5;

    // QM_TOTAL_SIZE: one level's matrices for one plane type.
    private const int MatrixEntries = 3344;

    private const int MaxQ = 255;

    // Each transform size's matrix offset within a level and plane type (av1_qm_init): the sizes
    // av1_get_adjusted_tx_size keeps take consecutive matrices, a 64-sample size reuses its adjusted size's.
    private static readonly int[] s_offsets = Offsets();

    private readonly FrameHeader _header;
    private readonly int _bitDepth;
    private readonly int _maximum;
    private readonly int _minimum;

    internal Dequantizer(SequenceHeader sequence, FrameHeader header)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(header);
        _header = header;
        _bitDepth = sequence.BitDepth;
        _maximum = (1 << (7 + _bitDepth)) - 1;
        _minimum = -(1 << (7 + _bitDepth));
    }

    // seg_dequant_QTX[segment_id] of the plane for the block: av1_dc_quant_QTX and av1_ac_quant_QTX at
    // av1_get_qindex(segment, current_qindex), with the plane's DC and AC deltas.
    internal (int Dc, int Ac) Steps(BlockInfo block, int plane)
    {
        ArgumentNullException.ThrowIfNull(block);
        int qindex = SegmentQIndex(block.SegmentId, block.QIndex);
        (int dcDelta, int acDelta) = plane switch
        {
            0 => (_header.DeltaQYDc, 0),
            1 => (_header.DeltaQUDc, _header.DeltaQUAc),
            _ => (_header.DeltaQVDc, _header.DeltaQVAc),
        };
        return (
            Quantizer.DcStep(Math.Clamp(qindex + dcDelta, 0, MaxQ), _bitDepth),
            Quantizer.AcStep(Math.Clamp(qindex + acDelta, 0, MaxQ), _bitDepth)
        );
    }

    // av1_get_iqmatrix: the plane's matrix for a two-dimensional transform of the block's segment, empty (flat) where
    // the frame uses no matrices, the segment is lossless, the level is 15 or the transform is an identity or 1D one.
    internal ReadOnlySpan<byte> Matrix(int segmentId, int plane, TxSize txSize, TxType txType)
    {
        if (!_header.UsingQmatrix || _header.Lossless[segmentId] || txType >= TxType.Idtx)
            return [];
        int level = plane switch
        {
            0 => _header.QmY,
            1 => _header.QmU,
            _ => _header.QmV,
        };
        return level == FlatLevel ? [] : InverseMatrix(level, plane, txSize);
    }

    // iwt_matrix_ref[level][plane > 0] at the transform size's matrix: TxSizes.Adjusted's width times height entries,
    // in the coefficient layout of the coded area.
    internal static ReadOnlySpan<byte> InverseMatrix(int level, int plane, TxSize txSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(level, FlatLevel);
        TxSize adjusted = TxSizes.Adjusted(txSize);
        int start = (level * 2 + (plane > 0 ? 1 : 0)) * MatrixEntries + s_offsets[(int)txSize];
        return InverseWeights.Slice(start, TxSizes.Width(adjusted) * TxSizes.Height(adjusted));
    }

    // The transform block's dequantised coefficients in output (the coded area, cleared first) from its quantized
    // levels: for each of the first eob scan positions, level & 0xFFFFF times get_dqv's step, & 0xFFFFFF, shifted
    // right by av1_get_tx_scale, the level's sign, clamped to [-(1 << (7 + bd)), (1 << (7 + bd)) - 1].
    internal void Dequantize(
        BlockInfo block,
        int plane,
        TxSize txSize,
        TxType txType,
        ReadOnlySpan<int> levels,
        int eob,
        Span<int> output
    )
    {
        ArgumentNullException.ThrowIfNull(block);
        int area = TxSizes.CodedArea(txSize);
        Span<int> dequantized = output[..area];
        dequantized.Clear();
        if (eob == 0)
            return;
        (int dc, int ac) = Steps(block, plane);
        ReadOnlySpan<byte> matrix = Matrix(block.SegmentId, plane, txSize, txType);
        ReadOnlySpan<short> scan = TxSizes.Scan(txSize, txType);
        int shift = TxSizes.Scale(txSize);
        // A block with many levels is scaled whole, four at a time, one with few along its scan.
        if (matrix.IsEmpty && eob * 8 > area)
        {
            Scale(levels[..area], dequantized, ac, shift, _minimum, _maximum);
            dequantized[0] = Scaled(levels[0], dc, shift, _minimum, _maximum);
            return;
        }

        for (int c = 0; c < eob; c++)
        {
            int pos = scan[c];
            int signed = levels[pos];
            if (signed == 0)
                continue;
            int step = pos == 0 ? dc : ac;
            if (!matrix.IsEmpty)
                step = (matrix[pos] * step + (1 << (QmBits - 1))) >> QmBits;
            dequantized[pos] = Scaled(signed, step, shift, _minimum, _maximum);
        }
    }

    private static int Scaled(int signed, int step, int shift, int minimum, int maximum)
    {
        int level = Math.Abs(signed) & 0xFFFFF;
        int value = (int)((long)level * step & 0xFFFFFF) >> shift;
        return Math.Clamp(signed < 0 ? -value : value, minimum, maximum);
    }

    // Scaled of every level at one step. A coded area is a multiple of 16.
    internal static void Scale(ReadOnlySpan<int> levels, Span<int> output, int step, int shift, int minimum, int maximum)
    {
        if (Av1Simd.Width != SimdWidth.Scalar)
        {
            ScaleV128(levels, output, step, shift, minimum, maximum);
            return;
        }

        for (int i = 0; i < levels.Length; i++)
            output[i] = Scaled(levels[i], step, shift, minimum, maximum);
    }

    // The low 32 bits of a product hold the 24 that are kept.
    private static void ScaleV128(ReadOnlySpan<int> levels, Span<int> output, int step, int shift, int minimum, int maximum)
    {
        Vector128<int> steps = Vector128.Create(step);
        Vector128<int> low = Vector128.Create(minimum);
        Vector128<int> high = Vector128.Create(maximum);
        for (int i = 0; i < levels.Length; i += 4)
        {
            Vector128<int> signed = Vector128.Create(levels.Slice(i, 4));
            Vector128<int> sign = signed >> 31;
            Vector128<int> level = ((signed ^ sign) - sign) & Vector128.Create(0xFFFFF);
            Vector128<int> value = ((level * steps) & Vector128.Create(0xFFFFFF)) >> shift;
            Vector128.Min(Vector128.Max((value ^ sign) - sign, low), high).CopyTo(output.Slice(i, 4));
        }
    }

    // av1_get_qindex.
    private int SegmentQIndex(int segmentId, int qindex) =>
        _header.SegmentationEnabled && _header.FeatureEnabled[segmentId, 0]
            ? Math.Clamp(qindex + _header.FeatureData[segmentId, 0], 0, MaxQ)
            : qindex;

    private static int[] Offsets()
    {
        int count = Enum.GetValues<TxSize>().Length;
        var offsets = new int[count];
        int current = 0;
        for (int t = 0; t < count; t++)
        {
            var txSize = (TxSize)t;
            TxSize adjusted = TxSizes.Adjusted(txSize);
            if (adjusted != txSize)
            {
                offsets[t] = offsets[(int)adjusted];
                continue;
            }

            offsets[t] = current;
            current += TxSizes.Width(txSize) * TxSizes.Height(txSize);
        }

        return current == MatrixEntries
            ? offsets
            : throw new InvalidOperationException("The quantizer matrix sizes do not add up to QM_TOTAL_SIZE.");
    }
}
