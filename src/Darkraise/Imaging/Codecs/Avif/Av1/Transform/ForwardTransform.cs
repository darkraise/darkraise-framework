// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/av1_fwd_txfm2d.c, av1/encoder/av1_fwd_txfm1d.c, av1/encoder/hybrid_fwd_txfm.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Transform;

internal static class ForwardTransform
{
    private const int UnitQuantFactor = 4;

    // av1_fwd_txfm_shift_ls: the shifts before the column pass, after it and after the row pass.
    private static readonly sbyte[][] Shifts =
    [
        [2, 0, 0],
        [2, -1, 0],
        [2, -2, 0],
        [2, -4, 0],
        [0, -2, -2],
        [2, -1, 0],
        [2, -1, 0],
        [2, -2, 0],
        [2, -2, 0],
        [2, -4, 0],
        [2, -4, 0],
        [0, -2, -2],
        [2, -4, -2],
        [2, -1, 0],
        [2, -1, 0],
        [2, -2, 0],
        [2, -2, 0],
        [0, -2, 0],
        [2, -4, 0],
    ];

    // av1_fwd_cos_bit_col and av1_fwd_cos_bit_row, indexed [width index][height index].
    private static readonly byte[][] CosBitColumn =
    [
        [13, 13, 13, 0, 0],
        [13, 13, 13, 12, 0],
        [13, 13, 13, 12, 13],
        [0, 13, 13, 12, 13],
        [0, 0, 13, 12, 13],
    ];

    private static readonly byte[][] CosBitRow =
    [
        [13, 13, 12, 0, 0],
        [13, 13, 13, 12, 0],
        [13, 13, 12, 13, 12],
        [0, 12, 13, 12, 11],
        [0, 0, 12, 11, 10],
    ];

    // av1_fwd_txfm2d_<size>_c: the residual is row by row at the stride, the coefficients column by column at the coded
    // size (a side of 64 keeps its first 32). The forward stage ranges are only range checks, so the depth changes
    // nothing.
    internal static void Apply(
        ReadOnlySpan<short> residual,
        int stride,
        Span<int> coeffs,
        TxSize txSize,
        TxType txType,
        int bitDepth
    )
    {
        _ = bitDepth;
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        ReadOnlySpan<sbyte> shift = Shifts[(int)txSize];
        int cosBitColumn = CosBitColumn[TransformMath.SideIndex(w)][TransformMath.SideIndex(h)];
        int cosBitRow = CosBitRow[TransformMath.SideIndex(w)][TransformMath.SideIndex(h)];
        TxType1D columnType = TxSizes.VerticalType(txType);
        TxType1D rowType = TxSizes.HorizontalType(txType);
        // The flipped ADSTs are in no intra transform set, so this intra-only encoder never codes one; the flips below
        // are libaom's and stay unreached.
        if (columnType == TxType1D.FlipAdst || rowType == TxType1D.FlipAdst)
            throw new NotSupportedException($"{txType} is an inter transform type; the encoder codes intra frames only.");
        bool upDown = columnType == TxType1D.FlipAdst;
        bool leftRight = rowType == TxType1D.FlipAdst;
        bool halfRectangle = TransformMath.IsHalfRectangle(w, h);

        Span<int> buffer = stackalloc int[w * h];
        Span<int> output = stackalloc int[w * h];
        var columns = new Pass(columnType, h, w, cosBitColumn, shift[0], shift[1], upDown, leftRight);
        switch (LaneWidth(w))
        {
            case SimdWidth.V256:
                Columns<Vector256Lane>(residual, stride, buffer, columns);
                break;
            case SimdWidth.V128:
                Columns<Vector128Lane>(residual, stride, buffer, columns);
                break;
            default:
                Columns<ScalarLane>(residual, stride, buffer, columns);
                break;
        }

        var rows = new Pass(rowType, w, h, cosBitRow, 0, shift[2], false, false);
        switch (LaneWidth(h))
        {
            case SimdWidth.V256:
                Rows<Vector256Lane>(buffer, output, rows, halfRectangle);
                break;
            case SimdWidth.V128:
                Rows<Vector128Lane>(buffer, output, rows, halfRectangle);
                break;
            default:
                Rows<ScalarLane>(buffer, output, rows, halfRectangle);
                break;
        }

        int codedWidth = TxSizes.CodedWidth(txSize);
        int codedHeight = TxSizes.CodedHeight(txSize);
        for (int c = 0; c < codedWidth; c++)
            output.Slice(c * h, codedHeight).CopyTo(coeffs.Slice(c * codedHeight, codedHeight));
    }

    // One 1-D pass: Size points per line, Lines lines side by side, one line per lane.
    private readonly record struct Pass(
        TxType1D Type,
        int Size,
        int Lines,
        int CosBit,
        int ShiftIn,
        int ShiftOut,
        bool UpDown,
        bool LeftRight
    );

    // The widest path whose lanes divide the line count.
    internal static SimdWidth LaneWidth(int lines) =>
        Av1Simd.Width switch
        {
            SimdWidth.V256 when lines % Vector256Lane.Count == 0 => SimdWidth.V256,
            SimdWidth.V256 or SimdWidth.V128 when lines % Vector128Lane.Count == 0 => SimdWidth.V128,
            _ => SimdWidth.Scalar,
        };

    private static void Columns<T>(ReadOnlySpan<short> residual, int stride, Span<int> buffer, in Pass pass)
        where T : unmanaged, ITransformLane<T>
    {
        int h = pass.Size;
        int w = pass.Lines;
        Span<T> tempIn = stackalloc T[64];
        Span<T> tempOut = stackalloc T[64];
        Span<int> lanes = stackalloc int[T.Count];
        for (int c = 0; c < w; c += T.Count)
        {
            for (int r = 0; r < h; r++)
            {
                int from = (pass.UpDown ? h - r - 1 : r) * stride + c;
                for (int i = 0; i < lanes.Length; i++)
                    lanes[i] = residual[from + i];
                tempIn[r] = T.Load(lanes);
            }
            TransformLanes.RoundShiftArray(tempIn[..h], -pass.ShiftIn);
            Kernel(pass.Type, h, tempIn[..h], tempOut[..h], pass.CosBit);
            TransformLanes.RoundShiftArray(tempOut[..h], -pass.ShiftOut);
            for (int r = 0; r < h; r++)
            {
                T.Store(tempOut[r], lanes);
                for (int i = 0; i < lanes.Length; i++)
                    buffer[r * w + (pass.LeftRight ? w - (c + i) - 1 : c + i)] = lanes[i];
            }
        }
    }

    private static void Rows<T>(ReadOnlySpan<int> buffer, Span<int> output, in Pass pass, bool halfRectangle)
        where T : unmanaged, ITransformLane<T>
    {
        int w = pass.Size;
        int h = pass.Lines;
        Span<T> tempIn = stackalloc T[64];
        Span<T> tempOut = stackalloc T[64];
        Span<int> lanes = stackalloc int[T.Count];
        for (int r = 0; r < h; r += T.Count)
        {
            for (int c = 0; c < w; c++)
            {
                for (int i = 0; i < lanes.Length; i++)
                    lanes[i] = buffer[(r + i) * w + c];
                tempIn[c] = T.Load(lanes);
            }
            Kernel(pass.Type, w, tempIn[..w], tempOut[..w], pass.CosBit);
            TransformLanes.RoundShiftArray(tempOut[..w], -pass.ShiftOut);
            for (int c = 0; c < w; c++)
            {
                T value = tempOut[c];
                if (halfRectangle)
                    value = T.MulRoundShift(value, TransformMath.NewSqrt2, TransformMath.NewSqrt2Bits);
                T.Store(value, output.Slice(c * h + r, T.Count));
            }
        }
    }

    // av1_fwht4x4_c: the lossless 4x4 Walsh-Hadamard transform.
    internal static void Wht(ReadOnlySpan<short> residual, int stride, Span<int> coeffs)
    {
        for (int i = 0; i < 4; i++)
        {
            long a1 = residual[i];
            long b1 = residual[stride + i];
            long c1 = residual[2 * stride + i];
            long d1 = residual[3 * stride + i];
            a1 += b1;
            d1 -= c1;
            long e1 = (a1 - d1) >> 1;
            b1 = e1 - b1;
            c1 = e1 - c1;
            a1 -= c1;
            d1 += b1;
            coeffs[i * 4] = (int)a1;
            coeffs[i * 4 + 1] = (int)c1;
            coeffs[i * 4 + 2] = (int)d1;
            coeffs[i * 4 + 3] = (int)b1;
        }

        for (int i = 0; i < 4; i++)
        {
            long a1 = coeffs[i];
            long b1 = coeffs[4 + i];
            long c1 = coeffs[8 + i];
            long d1 = coeffs[12 + i];
            a1 += b1;
            d1 -= c1;
            long e1 = (a1 - d1) >> 1;
            b1 = e1 - b1;
            c1 = e1 - c1;
            a1 -= c1;
            d1 += b1;
            coeffs[i] = (int)(a1 * UnitQuantFactor);
            coeffs[4 + i] = (int)(c1 * UnitQuantFactor);
            coeffs[8 + i] = (int)(d1 * UnitQuantFactor);
            coeffs[12 + i] = (int)(b1 * UnitQuantFactor);
        }
    }

    // fwd_txfm_type_to_func over av1_txfm_type_ls: a flipped ADST is the ADST on flipped data.
    private static void Kernel<T>(TxType1D type, int size, ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        switch (type, size)
        {
            case (TxType1D.Dct, 4):
                Dct4(input, output, cosBit);
                break;
            case (TxType1D.Dct, 8):
                Dct8(input, output, cosBit);
                break;
            case (TxType1D.Dct, 16):
                Dct16(input, output, cosBit);
                break;
            case (TxType1D.Dct, 32):
                Dct32(input, output, cosBit);
                break;
            case (TxType1D.Dct, 64):
                Dct64(input, output, cosBit);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 4):
                Adst4(input, output, cosBit);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 8):
                Adst8(input, output, cosBit);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 16):
                Adst16(input, output, cosBit);
                break;
            case (TxType1D.Identity, 4):
                Identity4(input, output);
                break;
            case (TxType1D.Identity, 8):
                Identity8(input, output);
                break;
            case (TxType1D.Identity, 16):
                Identity16(input, output);
                break;
            case (TxType1D.Identity, 32):
                Identity32(input, output);
                break;
            default:
                throw new NotSupportedException($"No {type} transform of {size} points.");
        }
    }

    // av1_fdct4.
    private static void Dct4<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi;
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[4];
        bf1 = output;
        bf1[0] = input[0] + input[3];
        bf1[1] = input[1] + input[2];
        bf1[2] = -input[2] + input[1];
        bf1[3] = -input[3] + input[0];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(-cospi[32], bf0[1], cospi[32], bf0[0], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[48], bf0[3], -cospi[16], bf0[2], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[2];
        bf1[2] = bf0[1];
        bf1[3] = bf0[3];
    }

    // av1_fdct8.
    private static void Dct8<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi;
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[8];
        bf1 = output;
        bf1[0] = input[0] + input[7];
        bf1[1] = input[1] + input[6];
        bf1[2] = input[2] + input[5];
        bf1[3] = input[3] + input[4];
        bf1[4] = -input[4] + input[3];
        bf1[5] = -input[5] + input[2];
        bf1[6] = -input[6] + input[1];
        bf1[7] = -input[7] + input[0];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0] + bf0[3];
        bf1[1] = bf0[1] + bf0[2];
        bf1[2] = -bf0[2] + bf0[1];
        bf1[3] = -bf0[3] + bf0[0];
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[5], cosBit);
        bf1[7] = bf0[7];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(-cospi[32], bf0[1], cospi[32], bf0[0], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[48], bf0[3], -cospi[16], bf0[2], cosBit);
        bf1[4] = bf0[4] + bf0[5];
        bf1[5] = -bf0[5] + bf0[4];
        bf1[6] = -bf0[6] + bf0[7];
        bf1[7] = bf0[7] + bf0[6];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[24], bf0[6], -cospi[40], bf0[5], cosBit);
        bf1[7] = T.HalfBtf(cospi[56], bf0[7], -cospi[8], bf0[4], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[4];
        bf1[2] = bf0[2];
        bf1[3] = bf0[6];
        bf1[4] = bf0[1];
        bf1[5] = bf0[5];
        bf1[6] = bf0[3];
        bf1[7] = bf0[7];
    }

    // av1_fdct16.
    private static void Dct16<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi;
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[16];
        bf1 = output;
        bf1[0] = input[0] + input[15];
        bf1[1] = input[1] + input[14];
        bf1[2] = input[2] + input[13];
        bf1[3] = input[3] + input[12];
        bf1[4] = input[4] + input[11];
        bf1[5] = input[5] + input[10];
        bf1[6] = input[6] + input[9];
        bf1[7] = input[7] + input[8];
        bf1[8] = -input[8] + input[7];
        bf1[9] = -input[9] + input[6];
        bf1[10] = -input[10] + input[5];
        bf1[11] = -input[11] + input[4];
        bf1[12] = -input[12] + input[3];
        bf1[13] = -input[13] + input[2];
        bf1[14] = -input[14] + input[1];
        bf1[15] = -input[15] + input[0];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0] + bf0[7];
        bf1[1] = bf0[1] + bf0[6];
        bf1[2] = bf0[2] + bf0[5];
        bf1[3] = bf0[3] + bf0[4];
        bf1[4] = -bf0[4] + bf0[3];
        bf1[5] = -bf0[5] + bf0[2];
        bf1[6] = -bf0[6] + bf0[1];
        bf1[7] = -bf0[7] + bf0[0];
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[32], bf0[12], cospi[32], bf0[11], cosBit);
        bf1[13] = T.HalfBtf(cospi[32], bf0[13], cospi[32], bf0[10], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[3];
        bf1[1] = bf0[1] + bf0[2];
        bf1[2] = -bf0[2] + bf0[1];
        bf1[3] = -bf0[3] + bf0[0];
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[5], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = bf0[8] + bf0[11];
        bf1[9] = bf0[9] + bf0[10];
        bf1[10] = -bf0[10] + bf0[9];
        bf1[11] = -bf0[11] + bf0[8];
        bf1[12] = -bf0[12] + bf0[15];
        bf1[13] = -bf0[13] + bf0[14];
        bf1[14] = bf0[14] + bf0[13];
        bf1[15] = bf0[15] + bf0[12];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(-cospi[32], bf0[1], cospi[32], bf0[0], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[48], bf0[3], -cospi[16], bf0[2], cosBit);
        bf1[4] = bf0[4] + bf0[5];
        bf1[5] = -bf0[5] + bf0[4];
        bf1[6] = -bf0[6] + bf0[7];
        bf1[7] = bf0[7] + bf0[6];
        bf1[8] = bf0[8];
        bf1[9] = T.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = T.HalfBtf(cospi[48], bf0[13], -cospi[16], bf0[10], cosBit);
        bf1[14] = T.HalfBtf(cospi[16], bf0[14], cospi[48], bf0[9], cosBit);
        bf1[15] = bf0[15];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[24], bf0[6], -cospi[40], bf0[5], cosBit);
        bf1[7] = T.HalfBtf(cospi[56], bf0[7], -cospi[8], bf0[4], cosBit);
        bf1[8] = bf0[8] + bf0[9];
        bf1[9] = -bf0[9] + bf0[8];
        bf1[10] = -bf0[10] + bf0[11];
        bf1[11] = bf0[11] + bf0[10];
        bf1[12] = bf0[12] + bf0[13];
        bf1[13] = -bf0[13] + bf0[12];
        bf1[14] = -bf0[14] + bf0[15];
        bf1[15] = bf0[15] + bf0[14];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = bf0[6];
        bf1[7] = bf0[7];
        bf1[8] = T.HalfBtf(cospi[60], bf0[8], cospi[4], bf0[15], cosBit);
        bf1[9] = T.HalfBtf(cospi[28], bf0[9], cospi[36], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(cospi[44], bf0[10], cospi[20], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(cospi[12], bf0[11], cospi[52], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[12], bf0[12], -cospi[52], bf0[11], cosBit);
        bf1[13] = T.HalfBtf(cospi[44], bf0[13], -cospi[20], bf0[10], cosBit);
        bf1[14] = T.HalfBtf(cospi[28], bf0[14], -cospi[36], bf0[9], cosBit);
        bf1[15] = T.HalfBtf(cospi[60], bf0[15], -cospi[4], bf0[8], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[8];
        bf1[2] = bf0[4];
        bf1[3] = bf0[12];
        bf1[4] = bf0[2];
        bf1[5] = bf0[10];
        bf1[6] = bf0[6];
        bf1[7] = bf0[14];
        bf1[8] = bf0[1];
        bf1[9] = bf0[9];
        bf1[10] = bf0[5];
        bf1[11] = bf0[13];
        bf1[12] = bf0[3];
        bf1[13] = bf0[11];
        bf1[14] = bf0[7];
        bf1[15] = bf0[15];
    }

    // av1_fdct32.
    private static void Dct32<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi;
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[32];
        bf1 = output;
        bf1[0] = input[0] + input[31];
        bf1[1] = input[1] + input[30];
        bf1[2] = input[2] + input[29];
        bf1[3] = input[3] + input[28];
        bf1[4] = input[4] + input[27];
        bf1[5] = input[5] + input[26];
        bf1[6] = input[6] + input[25];
        bf1[7] = input[7] + input[24];
        bf1[8] = input[8] + input[23];
        bf1[9] = input[9] + input[22];
        bf1[10] = input[10] + input[21];
        bf1[11] = input[11] + input[20];
        bf1[12] = input[12] + input[19];
        bf1[13] = input[13] + input[18];
        bf1[14] = input[14] + input[17];
        bf1[15] = input[15] + input[16];
        bf1[16] = -input[16] + input[15];
        bf1[17] = -input[17] + input[14];
        bf1[18] = -input[18] + input[13];
        bf1[19] = -input[19] + input[12];
        bf1[20] = -input[20] + input[11];
        bf1[21] = -input[21] + input[10];
        bf1[22] = -input[22] + input[9];
        bf1[23] = -input[23] + input[8];
        bf1[24] = -input[24] + input[7];
        bf1[25] = -input[25] + input[6];
        bf1[26] = -input[26] + input[5];
        bf1[27] = -input[27] + input[4];
        bf1[28] = -input[28] + input[3];
        bf1[29] = -input[29] + input[2];
        bf1[30] = -input[30] + input[1];
        bf1[31] = -input[31] + input[0];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0] + bf0[15];
        bf1[1] = bf0[1] + bf0[14];
        bf1[2] = bf0[2] + bf0[13];
        bf1[3] = bf0[3] + bf0[12];
        bf1[4] = bf0[4] + bf0[11];
        bf1[5] = bf0[5] + bf0[10];
        bf1[6] = bf0[6] + bf0[9];
        bf1[7] = bf0[7] + bf0[8];
        bf1[8] = -bf0[8] + bf0[7];
        bf1[9] = -bf0[9] + bf0[6];
        bf1[10] = -bf0[10] + bf0[5];
        bf1[11] = -bf0[11] + bf0[4];
        bf1[12] = -bf0[12] + bf0[3];
        bf1[13] = -bf0[13] + bf0[2];
        bf1[14] = -bf0[14] + bf0[1];
        bf1[15] = -bf0[15] + bf0[0];
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = bf0[18];
        bf1[19] = bf0[19];
        bf1[20] = T.HalfBtf(-cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(-cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(-cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[32], bf0[24], cospi[32], bf0[23], cosBit);
        bf1[25] = T.HalfBtf(cospi[32], bf0[25], cospi[32], bf0[22], cosBit);
        bf1[26] = T.HalfBtf(cospi[32], bf0[26], cospi[32], bf0[21], cosBit);
        bf1[27] = T.HalfBtf(cospi[32], bf0[27], cospi[32], bf0[20], cosBit);
        bf1[28] = bf0[28];
        bf1[29] = bf0[29];
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[7];
        bf1[1] = bf0[1] + bf0[6];
        bf1[2] = bf0[2] + bf0[5];
        bf1[3] = bf0[3] + bf0[4];
        bf1[4] = -bf0[4] + bf0[3];
        bf1[5] = -bf0[5] + bf0[2];
        bf1[6] = -bf0[6] + bf0[1];
        bf1[7] = -bf0[7] + bf0[0];
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[32], bf0[12], cospi[32], bf0[11], cosBit);
        bf1[13] = T.HalfBtf(cospi[32], bf0[13], cospi[32], bf0[10], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = bf0[16] + bf0[23];
        bf1[17] = bf0[17] + bf0[22];
        bf1[18] = bf0[18] + bf0[21];
        bf1[19] = bf0[19] + bf0[20];
        bf1[20] = -bf0[20] + bf0[19];
        bf1[21] = -bf0[21] + bf0[18];
        bf1[22] = -bf0[22] + bf0[17];
        bf1[23] = -bf0[23] + bf0[16];
        bf1[24] = -bf0[24] + bf0[31];
        bf1[25] = -bf0[25] + bf0[30];
        bf1[26] = -bf0[26] + bf0[29];
        bf1[27] = -bf0[27] + bf0[28];
        bf1[28] = bf0[28] + bf0[27];
        bf1[29] = bf0[29] + bf0[26];
        bf1[30] = bf0[30] + bf0[25];
        bf1[31] = bf0[31] + bf0[24];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0] + bf0[3];
        bf1[1] = bf0[1] + bf0[2];
        bf1[2] = -bf0[2] + bf0[1];
        bf1[3] = -bf0[3] + bf0[0];
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[5], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = bf0[8] + bf0[11];
        bf1[9] = bf0[9] + bf0[10];
        bf1[10] = -bf0[10] + bf0[9];
        bf1[11] = -bf0[11] + bf0[8];
        bf1[12] = -bf0[12] + bf0[15];
        bf1[13] = -bf0[13] + bf0[14];
        bf1[14] = bf0[14] + bf0[13];
        bf1[15] = bf0[15] + bf0[12];
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = T.HalfBtf(-cospi[16], bf0[18], cospi[48], bf0[29], cosBit);
        bf1[19] = T.HalfBtf(-cospi[16], bf0[19], cospi[48], bf0[28], cosBit);
        bf1[20] = T.HalfBtf(-cospi[48], bf0[20], -cospi[16], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(-cospi[48], bf0[21], -cospi[16], bf0[26], cosBit);
        bf1[22] = bf0[22];
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = bf0[25];
        bf1[26] = T.HalfBtf(cospi[48], bf0[26], -cospi[16], bf0[21], cosBit);
        bf1[27] = T.HalfBtf(cospi[48], bf0[27], -cospi[16], bf0[20], cosBit);
        bf1[28] = T.HalfBtf(cospi[16], bf0[28], cospi[48], bf0[19], cosBit);
        bf1[29] = T.HalfBtf(cospi[16], bf0[29], cospi[48], bf0[18], cosBit);
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(-cospi[32], bf0[1], cospi[32], bf0[0], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[48], bf0[3], -cospi[16], bf0[2], cosBit);
        bf1[4] = bf0[4] + bf0[5];
        bf1[5] = -bf0[5] + bf0[4];
        bf1[6] = -bf0[6] + bf0[7];
        bf1[7] = bf0[7] + bf0[6];
        bf1[8] = bf0[8];
        bf1[9] = T.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = T.HalfBtf(cospi[48], bf0[13], -cospi[16], bf0[10], cosBit);
        bf1[14] = T.HalfBtf(cospi[16], bf0[14], cospi[48], bf0[9], cosBit);
        bf1[15] = bf0[15];
        bf1[16] = bf0[16] + bf0[19];
        bf1[17] = bf0[17] + bf0[18];
        bf1[18] = -bf0[18] + bf0[17];
        bf1[19] = -bf0[19] + bf0[16];
        bf1[20] = -bf0[20] + bf0[23];
        bf1[21] = -bf0[21] + bf0[22];
        bf1[22] = bf0[22] + bf0[21];
        bf1[23] = bf0[23] + bf0[20];
        bf1[24] = bf0[24] + bf0[27];
        bf1[25] = bf0[25] + bf0[26];
        bf1[26] = -bf0[26] + bf0[25];
        bf1[27] = -bf0[27] + bf0[24];
        bf1[28] = -bf0[28] + bf0[31];
        bf1[29] = -bf0[29] + bf0[30];
        bf1[30] = bf0[30] + bf0[29];
        bf1[31] = bf0[31] + bf0[28];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[24], bf0[6], -cospi[40], bf0[5], cosBit);
        bf1[7] = T.HalfBtf(cospi[56], bf0[7], -cospi[8], bf0[4], cosBit);
        bf1[8] = bf0[8] + bf0[9];
        bf1[9] = -bf0[9] + bf0[8];
        bf1[10] = -bf0[10] + bf0[11];
        bf1[11] = bf0[11] + bf0[10];
        bf1[12] = bf0[12] + bf0[13];
        bf1[13] = -bf0[13] + bf0[12];
        bf1[14] = -bf0[14] + bf0[15];
        bf1[15] = bf0[15] + bf0[14];
        bf1[16] = bf0[16];
        bf1[17] = T.HalfBtf(-cospi[8], bf0[17], cospi[56], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(-cospi[56], bf0[18], -cospi[8], bf0[29], cosBit);
        bf1[19] = bf0[19];
        bf1[20] = bf0[20];
        bf1[21] = T.HalfBtf(-cospi[40], bf0[21], cospi[24], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[24], bf0[22], -cospi[40], bf0[25], cosBit);
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = T.HalfBtf(cospi[24], bf0[25], -cospi[40], bf0[22], cosBit);
        bf1[26] = T.HalfBtf(cospi[40], bf0[26], cospi[24], bf0[21], cosBit);
        bf1[27] = bf0[27];
        bf1[28] = bf0[28];
        bf1[29] = T.HalfBtf(cospi[56], bf0[29], -cospi[8], bf0[18], cosBit);
        bf1[30] = T.HalfBtf(cospi[8], bf0[30], cospi[56], bf0[17], cosBit);
        bf1[31] = bf0[31];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = bf0[6];
        bf1[7] = bf0[7];
        bf1[8] = T.HalfBtf(cospi[60], bf0[8], cospi[4], bf0[15], cosBit);
        bf1[9] = T.HalfBtf(cospi[28], bf0[9], cospi[36], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(cospi[44], bf0[10], cospi[20], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(cospi[12], bf0[11], cospi[52], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[12], bf0[12], -cospi[52], bf0[11], cosBit);
        bf1[13] = T.HalfBtf(cospi[44], bf0[13], -cospi[20], bf0[10], cosBit);
        bf1[14] = T.HalfBtf(cospi[28], bf0[14], -cospi[36], bf0[9], cosBit);
        bf1[15] = T.HalfBtf(cospi[60], bf0[15], -cospi[4], bf0[8], cosBit);
        bf1[16] = bf0[16] + bf0[17];
        bf1[17] = -bf0[17] + bf0[16];
        bf1[18] = -bf0[18] + bf0[19];
        bf1[19] = bf0[19] + bf0[18];
        bf1[20] = bf0[20] + bf0[21];
        bf1[21] = -bf0[21] + bf0[20];
        bf1[22] = -bf0[22] + bf0[23];
        bf1[23] = bf0[23] + bf0[22];
        bf1[24] = bf0[24] + bf0[25];
        bf1[25] = -bf0[25] + bf0[24];
        bf1[26] = -bf0[26] + bf0[27];
        bf1[27] = bf0[27] + bf0[26];
        bf1[28] = bf0[28] + bf0[29];
        bf1[29] = -bf0[29] + bf0[28];
        bf1[30] = -bf0[30] + bf0[31];
        bf1[31] = bf0[31] + bf0[30];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = bf0[6];
        bf1[7] = bf0[7];
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = bf0[10];
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = bf0[13];
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = T.HalfBtf(cospi[62], bf0[16], cospi[2], bf0[31], cosBit);
        bf1[17] = T.HalfBtf(cospi[30], bf0[17], cospi[34], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(cospi[46], bf0[18], cospi[18], bf0[29], cosBit);
        bf1[19] = T.HalfBtf(cospi[14], bf0[19], cospi[50], bf0[28], cosBit);
        bf1[20] = T.HalfBtf(cospi[54], bf0[20], cospi[10], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(cospi[22], bf0[21], cospi[42], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(cospi[38], bf0[22], cospi[26], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(cospi[6], bf0[23], cospi[58], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[6], bf0[24], -cospi[58], bf0[23], cosBit);
        bf1[25] = T.HalfBtf(cospi[38], bf0[25], -cospi[26], bf0[22], cosBit);
        bf1[26] = T.HalfBtf(cospi[22], bf0[26], -cospi[42], bf0[21], cosBit);
        bf1[27] = T.HalfBtf(cospi[54], bf0[27], -cospi[10], bf0[20], cosBit);
        bf1[28] = T.HalfBtf(cospi[14], bf0[28], -cospi[50], bf0[19], cosBit);
        bf1[29] = T.HalfBtf(cospi[46], bf0[29], -cospi[18], bf0[18], cosBit);
        bf1[30] = T.HalfBtf(cospi[30], bf0[30], -cospi[34], bf0[17], cosBit);
        bf1[31] = T.HalfBtf(cospi[62], bf0[31], -cospi[2], bf0[16], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[16];
        bf1[2] = bf0[8];
        bf1[3] = bf0[24];
        bf1[4] = bf0[4];
        bf1[5] = bf0[20];
        bf1[6] = bf0[12];
        bf1[7] = bf0[28];
        bf1[8] = bf0[2];
        bf1[9] = bf0[18];
        bf1[10] = bf0[10];
        bf1[11] = bf0[26];
        bf1[12] = bf0[6];
        bf1[13] = bf0[22];
        bf1[14] = bf0[14];
        bf1[15] = bf0[30];
        bf1[16] = bf0[1];
        bf1[17] = bf0[17];
        bf1[18] = bf0[9];
        bf1[19] = bf0[25];
        bf1[20] = bf0[5];
        bf1[21] = bf0[21];
        bf1[22] = bf0[13];
        bf1[23] = bf0[29];
        bf1[24] = bf0[3];
        bf1[25] = bf0[19];
        bf1[26] = bf0[11];
        bf1[27] = bf0[27];
        bf1[28] = bf0[7];
        bf1[29] = bf0[23];
        bf1[30] = bf0[15];
        bf1[31] = bf0[31];
    }

    // av1_fadst4.
    private static void Adst4<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        int bit = cosBit;
        ReadOnlySpan<int> sinpi = TransformMath.SinPi(bit);
        T x0 = input[0];
        T x1 = input[1];
        T x2 = input[2];
        T x3 = input[3];
        T s0 = sinpi[1] * x0;
        T s1 = sinpi[4] * x0;
        T s2 = sinpi[2] * x1;
        T s3 = sinpi[1] * x1;
        T s4 = sinpi[3] * x2;
        T s5 = sinpi[4] * x3;
        T s6 = sinpi[2] * x3;
        T s7 = x0 + x1;
        s7 = s7 - x3;
        x0 = s0 + s2;
        x1 = sinpi[3] * s7;
        x2 = s1 - s3;
        x3 = s4;
        x0 = x0 + s5;
        x2 = x2 + s6;
        s0 = x0 + x3;
        s1 = x1;
        s2 = x2 - x3;
        s3 = x2 - x0;
        s3 = s3 + x3;
        output[0] = T.RoundShift(s0, bit);
        output[1] = T.RoundShift(s1, bit);
        output[2] = T.RoundShift(s2, bit);
        output[3] = T.RoundShift(s3, bit);
    }

    // av1_fadst8.
    private static void Adst8<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi;
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[8];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = -input[7];
        bf1[2] = -input[3];
        bf1[3] = input[4];
        bf1[4] = -input[1];
        bf1[5] = input[6];
        bf1[6] = input[2];
        bf1[7] = -input[5];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = T.HalfBtf(cospi[32], bf0[2], cospi[32], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[32], bf0[2], -cospi[32], bf0[3], cosBit);
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[32], bf0[6], -cospi[32], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[2];
        bf1[1] = bf0[1] + bf0[3];
        bf1[2] = bf0[0] - bf0[2];
        bf1[3] = bf0[1] - bf0[3];
        bf1[4] = bf0[4] + bf0[6];
        bf1[5] = bf0[5] + bf0[7];
        bf1[6] = bf0[4] - bf0[6];
        bf1[7] = bf0[5] - bf0[7];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[16], bf0[4], cospi[48], bf0[5], cosBit);
        bf1[5] = T.HalfBtf(cospi[48], bf0[4], -cospi[16], bf0[5], cosBit);
        bf1[6] = T.HalfBtf(-cospi[48], bf0[6], cospi[16], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[16], bf0[6], cospi[48], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[4];
        bf1[1] = bf0[1] + bf0[5];
        bf1[2] = bf0[2] + bf0[6];
        bf1[3] = bf0[3] + bf0[7];
        bf1[4] = bf0[0] - bf0[4];
        bf1[5] = bf0[1] - bf0[5];
        bf1[6] = bf0[2] - bf0[6];
        bf1[7] = bf0[3] - bf0[7];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[4], bf0[0], cospi[60], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(cospi[60], bf0[0], -cospi[4], bf0[1], cosBit);
        bf1[2] = T.HalfBtf(cospi[20], bf0[2], cospi[44], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[44], bf0[2], -cospi[20], bf0[3], cosBit);
        bf1[4] = T.HalfBtf(cospi[36], bf0[4], cospi[28], bf0[5], cosBit);
        bf1[5] = T.HalfBtf(cospi[28], bf0[4], -cospi[36], bf0[5], cosBit);
        bf1[6] = T.HalfBtf(cospi[52], bf0[6], cospi[12], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[12], bf0[6], -cospi[52], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[1];
        bf1[1] = bf0[6];
        bf1[2] = bf0[3];
        bf1[3] = bf0[4];
        bf1[4] = bf0[5];
        bf1[5] = bf0[2];
        bf1[6] = bf0[7];
        bf1[7] = bf0[0];
    }

    // av1_fadst16.
    private static void Adst16<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi;
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[16];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = -input[15];
        bf1[2] = -input[7];
        bf1[3] = input[8];
        bf1[4] = -input[3];
        bf1[5] = input[12];
        bf1[6] = input[4];
        bf1[7] = -input[11];
        bf1[8] = -input[1];
        bf1[9] = input[14];
        bf1[10] = input[6];
        bf1[11] = -input[9];
        bf1[12] = input[2];
        bf1[13] = -input[13];
        bf1[14] = -input[5];
        bf1[15] = input[10];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = T.HalfBtf(cospi[32], bf0[2], cospi[32], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[32], bf0[2], -cospi[32], bf0[3], cosBit);
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[32], bf0[6], -cospi[32], bf0[7], cosBit);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[11], cosBit);
        bf1[11] = T.HalfBtf(cospi[32], bf0[10], -cospi[32], bf0[11], cosBit);
        bf1[12] = bf0[12];
        bf1[13] = bf0[13];
        bf1[14] = T.HalfBtf(cospi[32], bf0[14], cospi[32], bf0[15], cosBit);
        bf1[15] = T.HalfBtf(cospi[32], bf0[14], -cospi[32], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[2];
        bf1[1] = bf0[1] + bf0[3];
        bf1[2] = bf0[0] - bf0[2];
        bf1[3] = bf0[1] - bf0[3];
        bf1[4] = bf0[4] + bf0[6];
        bf1[5] = bf0[5] + bf0[7];
        bf1[6] = bf0[4] - bf0[6];
        bf1[7] = bf0[5] - bf0[7];
        bf1[8] = bf0[8] + bf0[10];
        bf1[9] = bf0[9] + bf0[11];
        bf1[10] = bf0[8] - bf0[10];
        bf1[11] = bf0[9] - bf0[11];
        bf1[12] = bf0[12] + bf0[14];
        bf1[13] = bf0[13] + bf0[15];
        bf1[14] = bf0[12] - bf0[14];
        bf1[15] = bf0[13] - bf0[15];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[16], bf0[4], cospi[48], bf0[5], cosBit);
        bf1[5] = T.HalfBtf(cospi[48], bf0[4], -cospi[16], bf0[5], cosBit);
        bf1[6] = T.HalfBtf(-cospi[48], bf0[6], cospi[16], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[16], bf0[6], cospi[48], bf0[7], cosBit);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = bf0[10];
        bf1[11] = bf0[11];
        bf1[12] = T.HalfBtf(cospi[16], bf0[12], cospi[48], bf0[13], cosBit);
        bf1[13] = T.HalfBtf(cospi[48], bf0[12], -cospi[16], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(-cospi[48], bf0[14], cospi[16], bf0[15], cosBit);
        bf1[15] = T.HalfBtf(cospi[16], bf0[14], cospi[48], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[4];
        bf1[1] = bf0[1] + bf0[5];
        bf1[2] = bf0[2] + bf0[6];
        bf1[3] = bf0[3] + bf0[7];
        bf1[4] = bf0[0] - bf0[4];
        bf1[5] = bf0[1] - bf0[5];
        bf1[6] = bf0[2] - bf0[6];
        bf1[7] = bf0[3] - bf0[7];
        bf1[8] = bf0[8] + bf0[12];
        bf1[9] = bf0[9] + bf0[13];
        bf1[10] = bf0[10] + bf0[14];
        bf1[11] = bf0[11] + bf0[15];
        bf1[12] = bf0[8] - bf0[12];
        bf1[13] = bf0[9] - bf0[13];
        bf1[14] = bf0[10] - bf0[14];
        bf1[15] = bf0[11] - bf0[15];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = bf0[6];
        bf1[7] = bf0[7];
        bf1[8] = T.HalfBtf(cospi[8], bf0[8], cospi[56], bf0[9], cosBit);
        bf1[9] = T.HalfBtf(cospi[56], bf0[8], -cospi[8], bf0[9], cosBit);
        bf1[10] = T.HalfBtf(cospi[40], bf0[10], cospi[24], bf0[11], cosBit);
        bf1[11] = T.HalfBtf(cospi[24], bf0[10], -cospi[40], bf0[11], cosBit);
        bf1[12] = T.HalfBtf(-cospi[56], bf0[12], cospi[8], bf0[13], cosBit);
        bf1[13] = T.HalfBtf(cospi[8], bf0[12], cospi[56], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(-cospi[24], bf0[14], cospi[40], bf0[15], cosBit);
        bf1[15] = T.HalfBtf(cospi[40], bf0[14], cospi[24], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[8];
        bf1[1] = bf0[1] + bf0[9];
        bf1[2] = bf0[2] + bf0[10];
        bf1[3] = bf0[3] + bf0[11];
        bf1[4] = bf0[4] + bf0[12];
        bf1[5] = bf0[5] + bf0[13];
        bf1[6] = bf0[6] + bf0[14];
        bf1[7] = bf0[7] + bf0[15];
        bf1[8] = bf0[0] - bf0[8];
        bf1[9] = bf0[1] - bf0[9];
        bf1[10] = bf0[2] - bf0[10];
        bf1[11] = bf0[3] - bf0[11];
        bf1[12] = bf0[4] - bf0[12];
        bf1[13] = bf0[5] - bf0[13];
        bf1[14] = bf0[6] - bf0[14];
        bf1[15] = bf0[7] - bf0[15];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[2], bf0[0], cospi[62], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(cospi[62], bf0[0], -cospi[2], bf0[1], cosBit);
        bf1[2] = T.HalfBtf(cospi[10], bf0[2], cospi[54], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[54], bf0[2], -cospi[10], bf0[3], cosBit);
        bf1[4] = T.HalfBtf(cospi[18], bf0[4], cospi[46], bf0[5], cosBit);
        bf1[5] = T.HalfBtf(cospi[46], bf0[4], -cospi[18], bf0[5], cosBit);
        bf1[6] = T.HalfBtf(cospi[26], bf0[6], cospi[38], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[38], bf0[6], -cospi[26], bf0[7], cosBit);
        bf1[8] = T.HalfBtf(cospi[34], bf0[8], cospi[30], bf0[9], cosBit);
        bf1[9] = T.HalfBtf(cospi[30], bf0[8], -cospi[34], bf0[9], cosBit);
        bf1[10] = T.HalfBtf(cospi[42], bf0[10], cospi[22], bf0[11], cosBit);
        bf1[11] = T.HalfBtf(cospi[22], bf0[10], -cospi[42], bf0[11], cosBit);
        bf1[12] = T.HalfBtf(cospi[50], bf0[12], cospi[14], bf0[13], cosBit);
        bf1[13] = T.HalfBtf(cospi[14], bf0[12], -cospi[50], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(cospi[58], bf0[14], cospi[6], bf0[15], cosBit);
        bf1[15] = T.HalfBtf(cospi[6], bf0[14], -cospi[58], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[1];
        bf1[1] = bf0[14];
        bf1[2] = bf0[3];
        bf1[3] = bf0[12];
        bf1[4] = bf0[5];
        bf1[5] = bf0[10];
        bf1[6] = bf0[7];
        bf1[7] = bf0[8];
        bf1[8] = bf0[9];
        bf1[9] = bf0[6];
        bf1[10] = bf0[11];
        bf1[11] = bf0[4];
        bf1[12] = bf0[13];
        bf1[13] = bf0[2];
        bf1[14] = bf0[15];
        bf1[15] = bf0[0];
    }

    // av1_fidentity4_c.
    private static void Identity4<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 4; ++i)
            output[i] = T.MulRoundShift(input[i], TransformMath.NewSqrt2, TransformMath.NewSqrt2Bits);
    }

    // av1_fidentity8_c.
    private static void Identity8<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 8; ++i)
            output[i] = input[i] * 2;
    }

    // av1_fidentity16_c.
    private static void Identity16<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 16; ++i)
            output[i] = T.MulRoundShift(input[i], 2L * TransformMath.NewSqrt2, TransformMath.NewSqrt2Bits);
    }

    // av1_fidentity32_c.
    private static void Identity32<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 32; ++i)
            output[i] = input[i] * 4;
    }

    // av1_fdct64.
    private static void Dct64<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi;
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[64];
        bf1 = output;
        bf1[0] = input[0] + input[63];
        bf1[1] = input[1] + input[62];
        bf1[2] = input[2] + input[61];
        bf1[3] = input[3] + input[60];
        bf1[4] = input[4] + input[59];
        bf1[5] = input[5] + input[58];
        bf1[6] = input[6] + input[57];
        bf1[7] = input[7] + input[56];
        bf1[8] = input[8] + input[55];
        bf1[9] = input[9] + input[54];
        bf1[10] = input[10] + input[53];
        bf1[11] = input[11] + input[52];
        bf1[12] = input[12] + input[51];
        bf1[13] = input[13] + input[50];
        bf1[14] = input[14] + input[49];
        bf1[15] = input[15] + input[48];
        bf1[16] = input[16] + input[47];
        bf1[17] = input[17] + input[46];
        bf1[18] = input[18] + input[45];
        bf1[19] = input[19] + input[44];
        bf1[20] = input[20] + input[43];
        bf1[21] = input[21] + input[42];
        bf1[22] = input[22] + input[41];
        bf1[23] = input[23] + input[40];
        bf1[24] = input[24] + input[39];
        bf1[25] = input[25] + input[38];
        bf1[26] = input[26] + input[37];
        bf1[27] = input[27] + input[36];
        bf1[28] = input[28] + input[35];
        bf1[29] = input[29] + input[34];
        bf1[30] = input[30] + input[33];
        bf1[31] = input[31] + input[32];
        bf1[32] = -input[32] + input[31];
        bf1[33] = -input[33] + input[30];
        bf1[34] = -input[34] + input[29];
        bf1[35] = -input[35] + input[28];
        bf1[36] = -input[36] + input[27];
        bf1[37] = -input[37] + input[26];
        bf1[38] = -input[38] + input[25];
        bf1[39] = -input[39] + input[24];
        bf1[40] = -input[40] + input[23];
        bf1[41] = -input[41] + input[22];
        bf1[42] = -input[42] + input[21];
        bf1[43] = -input[43] + input[20];
        bf1[44] = -input[44] + input[19];
        bf1[45] = -input[45] + input[18];
        bf1[46] = -input[46] + input[17];
        bf1[47] = -input[47] + input[16];
        bf1[48] = -input[48] + input[15];
        bf1[49] = -input[49] + input[14];
        bf1[50] = -input[50] + input[13];
        bf1[51] = -input[51] + input[12];
        bf1[52] = -input[52] + input[11];
        bf1[53] = -input[53] + input[10];
        bf1[54] = -input[54] + input[9];
        bf1[55] = -input[55] + input[8];
        bf1[56] = -input[56] + input[7];
        bf1[57] = -input[57] + input[6];
        bf1[58] = -input[58] + input[5];
        bf1[59] = -input[59] + input[4];
        bf1[60] = -input[60] + input[3];
        bf1[61] = -input[61] + input[2];
        bf1[62] = -input[62] + input[1];
        bf1[63] = -input[63] + input[0];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0] + bf0[31];
        bf1[1] = bf0[1] + bf0[30];
        bf1[2] = bf0[2] + bf0[29];
        bf1[3] = bf0[3] + bf0[28];
        bf1[4] = bf0[4] + bf0[27];
        bf1[5] = bf0[5] + bf0[26];
        bf1[6] = bf0[6] + bf0[25];
        bf1[7] = bf0[7] + bf0[24];
        bf1[8] = bf0[8] + bf0[23];
        bf1[9] = bf0[9] + bf0[22];
        bf1[10] = bf0[10] + bf0[21];
        bf1[11] = bf0[11] + bf0[20];
        bf1[12] = bf0[12] + bf0[19];
        bf1[13] = bf0[13] + bf0[18];
        bf1[14] = bf0[14] + bf0[17];
        bf1[15] = bf0[15] + bf0[16];
        bf1[16] = -bf0[16] + bf0[15];
        bf1[17] = -bf0[17] + bf0[14];
        bf1[18] = -bf0[18] + bf0[13];
        bf1[19] = -bf0[19] + bf0[12];
        bf1[20] = -bf0[20] + bf0[11];
        bf1[21] = -bf0[21] + bf0[10];
        bf1[22] = -bf0[22] + bf0[9];
        bf1[23] = -bf0[23] + bf0[8];
        bf1[24] = -bf0[24] + bf0[7];
        bf1[25] = -bf0[25] + bf0[6];
        bf1[26] = -bf0[26] + bf0[5];
        bf1[27] = -bf0[27] + bf0[4];
        bf1[28] = -bf0[28] + bf0[3];
        bf1[29] = -bf0[29] + bf0[2];
        bf1[30] = -bf0[30] + bf0[1];
        bf1[31] = -bf0[31] + bf0[0];
        bf1[32] = bf0[32];
        bf1[33] = bf0[33];
        bf1[34] = bf0[34];
        bf1[35] = bf0[35];
        bf1[36] = bf0[36];
        bf1[37] = bf0[37];
        bf1[38] = bf0[38];
        bf1[39] = bf0[39];
        bf1[40] = T.HalfBtf(-cospi[32], bf0[40], cospi[32], bf0[55], cosBit);
        bf1[41] = T.HalfBtf(-cospi[32], bf0[41], cospi[32], bf0[54], cosBit);
        bf1[42] = T.HalfBtf(-cospi[32], bf0[42], cospi[32], bf0[53], cosBit);
        bf1[43] = T.HalfBtf(-cospi[32], bf0[43], cospi[32], bf0[52], cosBit);
        bf1[44] = T.HalfBtf(-cospi[32], bf0[44], cospi[32], bf0[51], cosBit);
        bf1[45] = T.HalfBtf(-cospi[32], bf0[45], cospi[32], bf0[50], cosBit);
        bf1[46] = T.HalfBtf(-cospi[32], bf0[46], cospi[32], bf0[49], cosBit);
        bf1[47] = T.HalfBtf(-cospi[32], bf0[47], cospi[32], bf0[48], cosBit);
        bf1[48] = T.HalfBtf(cospi[32], bf0[48], cospi[32], bf0[47], cosBit);
        bf1[49] = T.HalfBtf(cospi[32], bf0[49], cospi[32], bf0[46], cosBit);
        bf1[50] = T.HalfBtf(cospi[32], bf0[50], cospi[32], bf0[45], cosBit);
        bf1[51] = T.HalfBtf(cospi[32], bf0[51], cospi[32], bf0[44], cosBit);
        bf1[52] = T.HalfBtf(cospi[32], bf0[52], cospi[32], bf0[43], cosBit);
        bf1[53] = T.HalfBtf(cospi[32], bf0[53], cospi[32], bf0[42], cosBit);
        bf1[54] = T.HalfBtf(cospi[32], bf0[54], cospi[32], bf0[41], cosBit);
        bf1[55] = T.HalfBtf(cospi[32], bf0[55], cospi[32], bf0[40], cosBit);
        bf1[56] = bf0[56];
        bf1[57] = bf0[57];
        bf1[58] = bf0[58];
        bf1[59] = bf0[59];
        bf1[60] = bf0[60];
        bf1[61] = bf0[61];
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[15];
        bf1[1] = bf0[1] + bf0[14];
        bf1[2] = bf0[2] + bf0[13];
        bf1[3] = bf0[3] + bf0[12];
        bf1[4] = bf0[4] + bf0[11];
        bf1[5] = bf0[5] + bf0[10];
        bf1[6] = bf0[6] + bf0[9];
        bf1[7] = bf0[7] + bf0[8];
        bf1[8] = -bf0[8] + bf0[7];
        bf1[9] = -bf0[9] + bf0[6];
        bf1[10] = -bf0[10] + bf0[5];
        bf1[11] = -bf0[11] + bf0[4];
        bf1[12] = -bf0[12] + bf0[3];
        bf1[13] = -bf0[13] + bf0[2];
        bf1[14] = -bf0[14] + bf0[1];
        bf1[15] = -bf0[15] + bf0[0];
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = bf0[18];
        bf1[19] = bf0[19];
        bf1[20] = T.HalfBtf(-cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(-cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(-cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[32], bf0[24], cospi[32], bf0[23], cosBit);
        bf1[25] = T.HalfBtf(cospi[32], bf0[25], cospi[32], bf0[22], cosBit);
        bf1[26] = T.HalfBtf(cospi[32], bf0[26], cospi[32], bf0[21], cosBit);
        bf1[27] = T.HalfBtf(cospi[32], bf0[27], cospi[32], bf0[20], cosBit);
        bf1[28] = bf0[28];
        bf1[29] = bf0[29];
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf1[32] = bf0[32] + bf0[47];
        bf1[33] = bf0[33] + bf0[46];
        bf1[34] = bf0[34] + bf0[45];
        bf1[35] = bf0[35] + bf0[44];
        bf1[36] = bf0[36] + bf0[43];
        bf1[37] = bf0[37] + bf0[42];
        bf1[38] = bf0[38] + bf0[41];
        bf1[39] = bf0[39] + bf0[40];
        bf1[40] = -bf0[40] + bf0[39];
        bf1[41] = -bf0[41] + bf0[38];
        bf1[42] = -bf0[42] + bf0[37];
        bf1[43] = -bf0[43] + bf0[36];
        bf1[44] = -bf0[44] + bf0[35];
        bf1[45] = -bf0[45] + bf0[34];
        bf1[46] = -bf0[46] + bf0[33];
        bf1[47] = -bf0[47] + bf0[32];
        bf1[48] = -bf0[48] + bf0[63];
        bf1[49] = -bf0[49] + bf0[62];
        bf1[50] = -bf0[50] + bf0[61];
        bf1[51] = -bf0[51] + bf0[60];
        bf1[52] = -bf0[52] + bf0[59];
        bf1[53] = -bf0[53] + bf0[58];
        bf1[54] = -bf0[54] + bf0[57];
        bf1[55] = -bf0[55] + bf0[56];
        bf1[56] = bf0[56] + bf0[55];
        bf1[57] = bf0[57] + bf0[54];
        bf1[58] = bf0[58] + bf0[53];
        bf1[59] = bf0[59] + bf0[52];
        bf1[60] = bf0[60] + bf0[51];
        bf1[61] = bf0[61] + bf0[50];
        bf1[62] = bf0[62] + bf0[49];
        bf1[63] = bf0[63] + bf0[48];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0] + bf0[7];
        bf1[1] = bf0[1] + bf0[6];
        bf1[2] = bf0[2] + bf0[5];
        bf1[3] = bf0[3] + bf0[4];
        bf1[4] = -bf0[4] + bf0[3];
        bf1[5] = -bf0[5] + bf0[2];
        bf1[6] = -bf0[6] + bf0[1];
        bf1[7] = -bf0[7] + bf0[0];
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[32], bf0[12], cospi[32], bf0[11], cosBit);
        bf1[13] = T.HalfBtf(cospi[32], bf0[13], cospi[32], bf0[10], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = bf0[16] + bf0[23];
        bf1[17] = bf0[17] + bf0[22];
        bf1[18] = bf0[18] + bf0[21];
        bf1[19] = bf0[19] + bf0[20];
        bf1[20] = -bf0[20] + bf0[19];
        bf1[21] = -bf0[21] + bf0[18];
        bf1[22] = -bf0[22] + bf0[17];
        bf1[23] = -bf0[23] + bf0[16];
        bf1[24] = -bf0[24] + bf0[31];
        bf1[25] = -bf0[25] + bf0[30];
        bf1[26] = -bf0[26] + bf0[29];
        bf1[27] = -bf0[27] + bf0[28];
        bf1[28] = bf0[28] + bf0[27];
        bf1[29] = bf0[29] + bf0[26];
        bf1[30] = bf0[30] + bf0[25];
        bf1[31] = bf0[31] + bf0[24];
        bf1[32] = bf0[32];
        bf1[33] = bf0[33];
        bf1[34] = bf0[34];
        bf1[35] = bf0[35];
        bf1[36] = T.HalfBtf(-cospi[16], bf0[36], cospi[48], bf0[59], cosBit);
        bf1[37] = T.HalfBtf(-cospi[16], bf0[37], cospi[48], bf0[58], cosBit);
        bf1[38] = T.HalfBtf(-cospi[16], bf0[38], cospi[48], bf0[57], cosBit);
        bf1[39] = T.HalfBtf(-cospi[16], bf0[39], cospi[48], bf0[56], cosBit);
        bf1[40] = T.HalfBtf(-cospi[48], bf0[40], -cospi[16], bf0[55], cosBit);
        bf1[41] = T.HalfBtf(-cospi[48], bf0[41], -cospi[16], bf0[54], cosBit);
        bf1[42] = T.HalfBtf(-cospi[48], bf0[42], -cospi[16], bf0[53], cosBit);
        bf1[43] = T.HalfBtf(-cospi[48], bf0[43], -cospi[16], bf0[52], cosBit);
        bf1[44] = bf0[44];
        bf1[45] = bf0[45];
        bf1[46] = bf0[46];
        bf1[47] = bf0[47];
        bf1[48] = bf0[48];
        bf1[49] = bf0[49];
        bf1[50] = bf0[50];
        bf1[51] = bf0[51];
        bf1[52] = T.HalfBtf(cospi[48], bf0[52], -cospi[16], bf0[43], cosBit);
        bf1[53] = T.HalfBtf(cospi[48], bf0[53], -cospi[16], bf0[42], cosBit);
        bf1[54] = T.HalfBtf(cospi[48], bf0[54], -cospi[16], bf0[41], cosBit);
        bf1[55] = T.HalfBtf(cospi[48], bf0[55], -cospi[16], bf0[40], cosBit);
        bf1[56] = T.HalfBtf(cospi[16], bf0[56], cospi[48], bf0[39], cosBit);
        bf1[57] = T.HalfBtf(cospi[16], bf0[57], cospi[48], bf0[38], cosBit);
        bf1[58] = T.HalfBtf(cospi[16], bf0[58], cospi[48], bf0[37], cosBit);
        bf1[59] = T.HalfBtf(cospi[16], bf0[59], cospi[48], bf0[36], cosBit);
        bf1[60] = bf0[60];
        bf1[61] = bf0[61];
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0] + bf0[3];
        bf1[1] = bf0[1] + bf0[2];
        bf1[2] = -bf0[2] + bf0[1];
        bf1[3] = -bf0[3] + bf0[0];
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[5], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = bf0[8] + bf0[11];
        bf1[9] = bf0[9] + bf0[10];
        bf1[10] = -bf0[10] + bf0[9];
        bf1[11] = -bf0[11] + bf0[8];
        bf1[12] = -bf0[12] + bf0[15];
        bf1[13] = -bf0[13] + bf0[14];
        bf1[14] = bf0[14] + bf0[13];
        bf1[15] = bf0[15] + bf0[12];
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = T.HalfBtf(-cospi[16], bf0[18], cospi[48], bf0[29], cosBit);
        bf1[19] = T.HalfBtf(-cospi[16], bf0[19], cospi[48], bf0[28], cosBit);
        bf1[20] = T.HalfBtf(-cospi[48], bf0[20], -cospi[16], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(-cospi[48], bf0[21], -cospi[16], bf0[26], cosBit);
        bf1[22] = bf0[22];
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = bf0[25];
        bf1[26] = T.HalfBtf(cospi[48], bf0[26], -cospi[16], bf0[21], cosBit);
        bf1[27] = T.HalfBtf(cospi[48], bf0[27], -cospi[16], bf0[20], cosBit);
        bf1[28] = T.HalfBtf(cospi[16], bf0[28], cospi[48], bf0[19], cosBit);
        bf1[29] = T.HalfBtf(cospi[16], bf0[29], cospi[48], bf0[18], cosBit);
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf1[32] = bf0[32] + bf0[39];
        bf1[33] = bf0[33] + bf0[38];
        bf1[34] = bf0[34] + bf0[37];
        bf1[35] = bf0[35] + bf0[36];
        bf1[36] = -bf0[36] + bf0[35];
        bf1[37] = -bf0[37] + bf0[34];
        bf1[38] = -bf0[38] + bf0[33];
        bf1[39] = -bf0[39] + bf0[32];
        bf1[40] = -bf0[40] + bf0[47];
        bf1[41] = -bf0[41] + bf0[46];
        bf1[42] = -bf0[42] + bf0[45];
        bf1[43] = -bf0[43] + bf0[44];
        bf1[44] = bf0[44] + bf0[43];
        bf1[45] = bf0[45] + bf0[42];
        bf1[46] = bf0[46] + bf0[41];
        bf1[47] = bf0[47] + bf0[40];
        bf1[48] = bf0[48] + bf0[55];
        bf1[49] = bf0[49] + bf0[54];
        bf1[50] = bf0[50] + bf0[53];
        bf1[51] = bf0[51] + bf0[52];
        bf1[52] = -bf0[52] + bf0[51];
        bf1[53] = -bf0[53] + bf0[50];
        bf1[54] = -bf0[54] + bf0[49];
        bf1[55] = -bf0[55] + bf0[48];
        bf1[56] = -bf0[56] + bf0[63];
        bf1[57] = -bf0[57] + bf0[62];
        bf1[58] = -bf0[58] + bf0[61];
        bf1[59] = -bf0[59] + bf0[60];
        bf1[60] = bf0[60] + bf0[59];
        bf1[61] = bf0[61] + bf0[58];
        bf1[62] = bf0[62] + bf0[57];
        bf1[63] = bf0[63] + bf0[56];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(-cospi[32], bf0[1], cospi[32], bf0[0], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[48], bf0[3], -cospi[16], bf0[2], cosBit);
        bf1[4] = bf0[4] + bf0[5];
        bf1[5] = -bf0[5] + bf0[4];
        bf1[6] = -bf0[6] + bf0[7];
        bf1[7] = bf0[7] + bf0[6];
        bf1[8] = bf0[8];
        bf1[9] = T.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = T.HalfBtf(cospi[48], bf0[13], -cospi[16], bf0[10], cosBit);
        bf1[14] = T.HalfBtf(cospi[16], bf0[14], cospi[48], bf0[9], cosBit);
        bf1[15] = bf0[15];
        bf1[16] = bf0[16] + bf0[19];
        bf1[17] = bf0[17] + bf0[18];
        bf1[18] = -bf0[18] + bf0[17];
        bf1[19] = -bf0[19] + bf0[16];
        bf1[20] = -bf0[20] + bf0[23];
        bf1[21] = -bf0[21] + bf0[22];
        bf1[22] = bf0[22] + bf0[21];
        bf1[23] = bf0[23] + bf0[20];
        bf1[24] = bf0[24] + bf0[27];
        bf1[25] = bf0[25] + bf0[26];
        bf1[26] = -bf0[26] + bf0[25];
        bf1[27] = -bf0[27] + bf0[24];
        bf1[28] = -bf0[28] + bf0[31];
        bf1[29] = -bf0[29] + bf0[30];
        bf1[30] = bf0[30] + bf0[29];
        bf1[31] = bf0[31] + bf0[28];
        bf1[32] = bf0[32];
        bf1[33] = bf0[33];
        bf1[34] = T.HalfBtf(-cospi[8], bf0[34], cospi[56], bf0[61], cosBit);
        bf1[35] = T.HalfBtf(-cospi[8], bf0[35], cospi[56], bf0[60], cosBit);
        bf1[36] = T.HalfBtf(-cospi[56], bf0[36], -cospi[8], bf0[59], cosBit);
        bf1[37] = T.HalfBtf(-cospi[56], bf0[37], -cospi[8], bf0[58], cosBit);
        bf1[38] = bf0[38];
        bf1[39] = bf0[39];
        bf1[40] = bf0[40];
        bf1[41] = bf0[41];
        bf1[42] = T.HalfBtf(-cospi[40], bf0[42], cospi[24], bf0[53], cosBit);
        bf1[43] = T.HalfBtf(-cospi[40], bf0[43], cospi[24], bf0[52], cosBit);
        bf1[44] = T.HalfBtf(-cospi[24], bf0[44], -cospi[40], bf0[51], cosBit);
        bf1[45] = T.HalfBtf(-cospi[24], bf0[45], -cospi[40], bf0[50], cosBit);
        bf1[46] = bf0[46];
        bf1[47] = bf0[47];
        bf1[48] = bf0[48];
        bf1[49] = bf0[49];
        bf1[50] = T.HalfBtf(cospi[24], bf0[50], -cospi[40], bf0[45], cosBit);
        bf1[51] = T.HalfBtf(cospi[24], bf0[51], -cospi[40], bf0[44], cosBit);
        bf1[52] = T.HalfBtf(cospi[40], bf0[52], cospi[24], bf0[43], cosBit);
        bf1[53] = T.HalfBtf(cospi[40], bf0[53], cospi[24], bf0[42], cosBit);
        bf1[54] = bf0[54];
        bf1[55] = bf0[55];
        bf1[56] = bf0[56];
        bf1[57] = bf0[57];
        bf1[58] = T.HalfBtf(cospi[56], bf0[58], -cospi[8], bf0[37], cosBit);
        bf1[59] = T.HalfBtf(cospi[56], bf0[59], -cospi[8], bf0[36], cosBit);
        bf1[60] = T.HalfBtf(cospi[8], bf0[60], cospi[56], bf0[35], cosBit);
        bf1[61] = T.HalfBtf(cospi[8], bf0[61], cospi[56], bf0[34], cosBit);
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[24], bf0[6], -cospi[40], bf0[5], cosBit);
        bf1[7] = T.HalfBtf(cospi[56], bf0[7], -cospi[8], bf0[4], cosBit);
        bf1[8] = bf0[8] + bf0[9];
        bf1[9] = -bf0[9] + bf0[8];
        bf1[10] = -bf0[10] + bf0[11];
        bf1[11] = bf0[11] + bf0[10];
        bf1[12] = bf0[12] + bf0[13];
        bf1[13] = -bf0[13] + bf0[12];
        bf1[14] = -bf0[14] + bf0[15];
        bf1[15] = bf0[15] + bf0[14];
        bf1[16] = bf0[16];
        bf1[17] = T.HalfBtf(-cospi[8], bf0[17], cospi[56], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(-cospi[56], bf0[18], -cospi[8], bf0[29], cosBit);
        bf1[19] = bf0[19];
        bf1[20] = bf0[20];
        bf1[21] = T.HalfBtf(-cospi[40], bf0[21], cospi[24], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[24], bf0[22], -cospi[40], bf0[25], cosBit);
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = T.HalfBtf(cospi[24], bf0[25], -cospi[40], bf0[22], cosBit);
        bf1[26] = T.HalfBtf(cospi[40], bf0[26], cospi[24], bf0[21], cosBit);
        bf1[27] = bf0[27];
        bf1[28] = bf0[28];
        bf1[29] = T.HalfBtf(cospi[56], bf0[29], -cospi[8], bf0[18], cosBit);
        bf1[30] = T.HalfBtf(cospi[8], bf0[30], cospi[56], bf0[17], cosBit);
        bf1[31] = bf0[31];
        bf1[32] = bf0[32] + bf0[35];
        bf1[33] = bf0[33] + bf0[34];
        bf1[34] = -bf0[34] + bf0[33];
        bf1[35] = -bf0[35] + bf0[32];
        bf1[36] = -bf0[36] + bf0[39];
        bf1[37] = -bf0[37] + bf0[38];
        bf1[38] = bf0[38] + bf0[37];
        bf1[39] = bf0[39] + bf0[36];
        bf1[40] = bf0[40] + bf0[43];
        bf1[41] = bf0[41] + bf0[42];
        bf1[42] = -bf0[42] + bf0[41];
        bf1[43] = -bf0[43] + bf0[40];
        bf1[44] = -bf0[44] + bf0[47];
        bf1[45] = -bf0[45] + bf0[46];
        bf1[46] = bf0[46] + bf0[45];
        bf1[47] = bf0[47] + bf0[44];
        bf1[48] = bf0[48] + bf0[51];
        bf1[49] = bf0[49] + bf0[50];
        bf1[50] = -bf0[50] + bf0[49];
        bf1[51] = -bf0[51] + bf0[48];
        bf1[52] = -bf0[52] + bf0[55];
        bf1[53] = -bf0[53] + bf0[54];
        bf1[54] = bf0[54] + bf0[53];
        bf1[55] = bf0[55] + bf0[52];
        bf1[56] = bf0[56] + bf0[59];
        bf1[57] = bf0[57] + bf0[58];
        bf1[58] = -bf0[58] + bf0[57];
        bf1[59] = -bf0[59] + bf0[56];
        bf1[60] = -bf0[60] + bf0[63];
        bf1[61] = -bf0[61] + bf0[62];
        bf1[62] = bf0[62] + bf0[61];
        bf1[63] = bf0[63] + bf0[60];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = bf0[6];
        bf1[7] = bf0[7];
        bf1[8] = T.HalfBtf(cospi[60], bf0[8], cospi[4], bf0[15], cosBit);
        bf1[9] = T.HalfBtf(cospi[28], bf0[9], cospi[36], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(cospi[44], bf0[10], cospi[20], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(cospi[12], bf0[11], cospi[52], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[12], bf0[12], -cospi[52], bf0[11], cosBit);
        bf1[13] = T.HalfBtf(cospi[44], bf0[13], -cospi[20], bf0[10], cosBit);
        bf1[14] = T.HalfBtf(cospi[28], bf0[14], -cospi[36], bf0[9], cosBit);
        bf1[15] = T.HalfBtf(cospi[60], bf0[15], -cospi[4], bf0[8], cosBit);
        bf1[16] = bf0[16] + bf0[17];
        bf1[17] = -bf0[17] + bf0[16];
        bf1[18] = -bf0[18] + bf0[19];
        bf1[19] = bf0[19] + bf0[18];
        bf1[20] = bf0[20] + bf0[21];
        bf1[21] = -bf0[21] + bf0[20];
        bf1[22] = -bf0[22] + bf0[23];
        bf1[23] = bf0[23] + bf0[22];
        bf1[24] = bf0[24] + bf0[25];
        bf1[25] = -bf0[25] + bf0[24];
        bf1[26] = -bf0[26] + bf0[27];
        bf1[27] = bf0[27] + bf0[26];
        bf1[28] = bf0[28] + bf0[29];
        bf1[29] = -bf0[29] + bf0[28];
        bf1[30] = -bf0[30] + bf0[31];
        bf1[31] = bf0[31] + bf0[30];
        bf1[32] = bf0[32];
        bf1[33] = T.HalfBtf(-cospi[4], bf0[33], cospi[60], bf0[62], cosBit);
        bf1[34] = T.HalfBtf(-cospi[60], bf0[34], -cospi[4], bf0[61], cosBit);
        bf1[35] = bf0[35];
        bf1[36] = bf0[36];
        bf1[37] = T.HalfBtf(-cospi[36], bf0[37], cospi[28], bf0[58], cosBit);
        bf1[38] = T.HalfBtf(-cospi[28], bf0[38], -cospi[36], bf0[57], cosBit);
        bf1[39] = bf0[39];
        bf1[40] = bf0[40];
        bf1[41] = T.HalfBtf(-cospi[20], bf0[41], cospi[44], bf0[54], cosBit);
        bf1[42] = T.HalfBtf(-cospi[44], bf0[42], -cospi[20], bf0[53], cosBit);
        bf1[43] = bf0[43];
        bf1[44] = bf0[44];
        bf1[45] = T.HalfBtf(-cospi[52], bf0[45], cospi[12], bf0[50], cosBit);
        bf1[46] = T.HalfBtf(-cospi[12], bf0[46], -cospi[52], bf0[49], cosBit);
        bf1[47] = bf0[47];
        bf1[48] = bf0[48];
        bf1[49] = T.HalfBtf(cospi[12], bf0[49], -cospi[52], bf0[46], cosBit);
        bf1[50] = T.HalfBtf(cospi[52], bf0[50], cospi[12], bf0[45], cosBit);
        bf1[51] = bf0[51];
        bf1[52] = bf0[52];
        bf1[53] = T.HalfBtf(cospi[44], bf0[53], -cospi[20], bf0[42], cosBit);
        bf1[54] = T.HalfBtf(cospi[20], bf0[54], cospi[44], bf0[41], cosBit);
        bf1[55] = bf0[55];
        bf1[56] = bf0[56];
        bf1[57] = T.HalfBtf(cospi[28], bf0[57], -cospi[36], bf0[38], cosBit);
        bf1[58] = T.HalfBtf(cospi[36], bf0[58], cospi[28], bf0[37], cosBit);
        bf1[59] = bf0[59];
        bf1[60] = bf0[60];
        bf1[61] = T.HalfBtf(cospi[60], bf0[61], -cospi[4], bf0[34], cosBit);
        bf1[62] = T.HalfBtf(cospi[4], bf0[62], cospi[60], bf0[33], cosBit);
        bf1[63] = bf0[63];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = bf0[6];
        bf1[7] = bf0[7];
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = bf0[10];
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = bf0[13];
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = T.HalfBtf(cospi[62], bf0[16], cospi[2], bf0[31], cosBit);
        bf1[17] = T.HalfBtf(cospi[30], bf0[17], cospi[34], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(cospi[46], bf0[18], cospi[18], bf0[29], cosBit);
        bf1[19] = T.HalfBtf(cospi[14], bf0[19], cospi[50], bf0[28], cosBit);
        bf1[20] = T.HalfBtf(cospi[54], bf0[20], cospi[10], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(cospi[22], bf0[21], cospi[42], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(cospi[38], bf0[22], cospi[26], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(cospi[6], bf0[23], cospi[58], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[6], bf0[24], -cospi[58], bf0[23], cosBit);
        bf1[25] = T.HalfBtf(cospi[38], bf0[25], -cospi[26], bf0[22], cosBit);
        bf1[26] = T.HalfBtf(cospi[22], bf0[26], -cospi[42], bf0[21], cosBit);
        bf1[27] = T.HalfBtf(cospi[54], bf0[27], -cospi[10], bf0[20], cosBit);
        bf1[28] = T.HalfBtf(cospi[14], bf0[28], -cospi[50], bf0[19], cosBit);
        bf1[29] = T.HalfBtf(cospi[46], bf0[29], -cospi[18], bf0[18], cosBit);
        bf1[30] = T.HalfBtf(cospi[30], bf0[30], -cospi[34], bf0[17], cosBit);
        bf1[31] = T.HalfBtf(cospi[62], bf0[31], -cospi[2], bf0[16], cosBit);
        bf1[32] = bf0[32] + bf0[33];
        bf1[33] = -bf0[33] + bf0[32];
        bf1[34] = -bf0[34] + bf0[35];
        bf1[35] = bf0[35] + bf0[34];
        bf1[36] = bf0[36] + bf0[37];
        bf1[37] = -bf0[37] + bf0[36];
        bf1[38] = -bf0[38] + bf0[39];
        bf1[39] = bf0[39] + bf0[38];
        bf1[40] = bf0[40] + bf0[41];
        bf1[41] = -bf0[41] + bf0[40];
        bf1[42] = -bf0[42] + bf0[43];
        bf1[43] = bf0[43] + bf0[42];
        bf1[44] = bf0[44] + bf0[45];
        bf1[45] = -bf0[45] + bf0[44];
        bf1[46] = -bf0[46] + bf0[47];
        bf1[47] = bf0[47] + bf0[46];
        bf1[48] = bf0[48] + bf0[49];
        bf1[49] = -bf0[49] + bf0[48];
        bf1[50] = -bf0[50] + bf0[51];
        bf1[51] = bf0[51] + bf0[50];
        bf1[52] = bf0[52] + bf0[53];
        bf1[53] = -bf0[53] + bf0[52];
        bf1[54] = -bf0[54] + bf0[55];
        bf1[55] = bf0[55] + bf0[54];
        bf1[56] = bf0[56] + bf0[57];
        bf1[57] = -bf0[57] + bf0[56];
        bf1[58] = -bf0[58] + bf0[59];
        bf1[59] = bf0[59] + bf0[58];
        bf1[60] = bf0[60] + bf0[61];
        bf1[61] = -bf0[61] + bf0[60];
        bf1[62] = -bf0[62] + bf0[63];
        bf1[63] = bf0[63] + bf0[62];
        cospi = TransformMath.CosPi(cosBit);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = bf0[6];
        bf1[7] = bf0[7];
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = bf0[10];
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = bf0[13];
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = bf0[18];
        bf1[19] = bf0[19];
        bf1[20] = bf0[20];
        bf1[21] = bf0[21];
        bf1[22] = bf0[22];
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = bf0[25];
        bf1[26] = bf0[26];
        bf1[27] = bf0[27];
        bf1[28] = bf0[28];
        bf1[29] = bf0[29];
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf1[32] = T.HalfBtf(cospi[63], bf0[32], cospi[1], bf0[63], cosBit);
        bf1[33] = T.HalfBtf(cospi[31], bf0[33], cospi[33], bf0[62], cosBit);
        bf1[34] = T.HalfBtf(cospi[47], bf0[34], cospi[17], bf0[61], cosBit);
        bf1[35] = T.HalfBtf(cospi[15], bf0[35], cospi[49], bf0[60], cosBit);
        bf1[36] = T.HalfBtf(cospi[55], bf0[36], cospi[9], bf0[59], cosBit);
        bf1[37] = T.HalfBtf(cospi[23], bf0[37], cospi[41], bf0[58], cosBit);
        bf1[38] = T.HalfBtf(cospi[39], bf0[38], cospi[25], bf0[57], cosBit);
        bf1[39] = T.HalfBtf(cospi[7], bf0[39], cospi[57], bf0[56], cosBit);
        bf1[40] = T.HalfBtf(cospi[59], bf0[40], cospi[5], bf0[55], cosBit);
        bf1[41] = T.HalfBtf(cospi[27], bf0[41], cospi[37], bf0[54], cosBit);
        bf1[42] = T.HalfBtf(cospi[43], bf0[42], cospi[21], bf0[53], cosBit);
        bf1[43] = T.HalfBtf(cospi[11], bf0[43], cospi[53], bf0[52], cosBit);
        bf1[44] = T.HalfBtf(cospi[51], bf0[44], cospi[13], bf0[51], cosBit);
        bf1[45] = T.HalfBtf(cospi[19], bf0[45], cospi[45], bf0[50], cosBit);
        bf1[46] = T.HalfBtf(cospi[35], bf0[46], cospi[29], bf0[49], cosBit);
        bf1[47] = T.HalfBtf(cospi[3], bf0[47], cospi[61], bf0[48], cosBit);
        bf1[48] = T.HalfBtf(cospi[3], bf0[48], -cospi[61], bf0[47], cosBit);
        bf1[49] = T.HalfBtf(cospi[35], bf0[49], -cospi[29], bf0[46], cosBit);
        bf1[50] = T.HalfBtf(cospi[19], bf0[50], -cospi[45], bf0[45], cosBit);
        bf1[51] = T.HalfBtf(cospi[51], bf0[51], -cospi[13], bf0[44], cosBit);
        bf1[52] = T.HalfBtf(cospi[11], bf0[52], -cospi[53], bf0[43], cosBit);
        bf1[53] = T.HalfBtf(cospi[43], bf0[53], -cospi[21], bf0[42], cosBit);
        bf1[54] = T.HalfBtf(cospi[27], bf0[54], -cospi[37], bf0[41], cosBit);
        bf1[55] = T.HalfBtf(cospi[59], bf0[55], -cospi[5], bf0[40], cosBit);
        bf1[56] = T.HalfBtf(cospi[7], bf0[56], -cospi[57], bf0[39], cosBit);
        bf1[57] = T.HalfBtf(cospi[39], bf0[57], -cospi[25], bf0[38], cosBit);
        bf1[58] = T.HalfBtf(cospi[23], bf0[58], -cospi[41], bf0[37], cosBit);
        bf1[59] = T.HalfBtf(cospi[55], bf0[59], -cospi[9], bf0[36], cosBit);
        bf1[60] = T.HalfBtf(cospi[15], bf0[60], -cospi[49], bf0[35], cosBit);
        bf1[61] = T.HalfBtf(cospi[47], bf0[61], -cospi[17], bf0[34], cosBit);
        bf1[62] = T.HalfBtf(cospi[31], bf0[62], -cospi[33], bf0[33], cosBit);
        bf1[63] = T.HalfBtf(cospi[63], bf0[63], -cospi[1], bf0[32], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[32];
        bf1[2] = bf0[16];
        bf1[3] = bf0[48];
        bf1[4] = bf0[8];
        bf1[5] = bf0[40];
        bf1[6] = bf0[24];
        bf1[7] = bf0[56];
        bf1[8] = bf0[4];
        bf1[9] = bf0[36];
        bf1[10] = bf0[20];
        bf1[11] = bf0[52];
        bf1[12] = bf0[12];
        bf1[13] = bf0[44];
        bf1[14] = bf0[28];
        bf1[15] = bf0[60];
        bf1[16] = bf0[2];
        bf1[17] = bf0[34];
        bf1[18] = bf0[18];
        bf1[19] = bf0[50];
        bf1[20] = bf0[10];
        bf1[21] = bf0[42];
        bf1[22] = bf0[26];
        bf1[23] = bf0[58];
        bf1[24] = bf0[6];
        bf1[25] = bf0[38];
        bf1[26] = bf0[22];
        bf1[27] = bf0[54];
        bf1[28] = bf0[14];
        bf1[29] = bf0[46];
        bf1[30] = bf0[30];
        bf1[31] = bf0[62];
        bf1[32] = bf0[1];
        bf1[33] = bf0[33];
        bf1[34] = bf0[17];
        bf1[35] = bf0[49];
        bf1[36] = bf0[9];
        bf1[37] = bf0[41];
        bf1[38] = bf0[25];
        bf1[39] = bf0[57];
        bf1[40] = bf0[5];
        bf1[41] = bf0[37];
        bf1[42] = bf0[21];
        bf1[43] = bf0[53];
        bf1[44] = bf0[13];
        bf1[45] = bf0[45];
        bf1[46] = bf0[29];
        bf1[47] = bf0[61];
        bf1[48] = bf0[3];
        bf1[49] = bf0[35];
        bf1[50] = bf0[19];
        bf1[51] = bf0[51];
        bf1[52] = bf0[11];
        bf1[53] = bf0[43];
        bf1[54] = bf0[27];
        bf1[55] = bf0[59];
        bf1[56] = bf0[7];
        bf1[57] = bf0[39];
        bf1[58] = bf0[23];
        bf1[59] = bf0[55];
        bf1[60] = bf0[15];
        bf1[61] = bf0[47];
        bf1[62] = bf0[31];
        bf1[63] = bf0[63];
    }
}
