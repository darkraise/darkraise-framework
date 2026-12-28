// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/av1_fwd_txfm2d.c, av1/encoder/av1_fwd_txfm1d.c, av1/encoder/hybrid_fwd_txfm.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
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
    private static void Kernel<T>(TxType1D type, int size, Span<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        switch (type, size)
        {
            case (TxType1D.Dct, 4):
                Dct4(input, output, 1, cosBit);
                break;
            case (TxType1D.Dct, 8):
                Dct8(input, output, 1, cosBit);
                break;
            case (TxType1D.Dct, 16):
                Dct16(input, output, 1, cosBit);
                break;
            case (TxType1D.Dct, 32):
                Dct32(input, output, 1, cosBit);
                break;
            case (TxType1D.Dct, 64):
                Dct64(input, output, 1, cosBit);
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

    // av1_fdct4 to every step-th number.
    private static void Dct4<T>(Span<T> input, Span<T> output, int step, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        Fold(input[..4]);
        output[0] = T.HalfBtf(cospi[32], input[0], cospi[32], input[1], cosBit);
        output[2 * step] = T.HalfBtf(cospi[32], input[0], -cospi[32], input[1], cosBit);
        output[step] = T.HalfBtf(cospi[48], input[2], cospi[16], input[3], cosBit);
        output[3 * step] = T.HalfBtf(cospi[48], input[3], -cospi[16], input[2], cosBit);
    }

    // av1_fdct8: the transform of half its size makes every other number of the sums, and the differences the rest.
    private static void Dct8<T>(Span<T> input, Span<T> output, int step, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        Fold(input[..8]);
        Dct4(input[..4], output, 2 * step, cosBit);
        Span<T> v = input.Slice(4, 4);
        Dct8Odd(v, cosBit);
        output[1 * step] = v[0];
        output[5 * step] = v[1];
        output[3 * step] = v[2];
        output[7 * step] = v[3];
    }

    private static void Dct8Odd<T>(Span<T> v, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        v = v[..4];
        Mirror(ref v[1], ref v[2], -cospi[32], cospi[32], cosBit);

        Cross(ref v[0], ref v[1]);
        Cross(ref v[3], ref v[2]);

        Turn(ref v[0], ref v[3], cospi[56], cospi[8], cosBit);
        Turn(ref v[1], ref v[2], cospi[24], cospi[40], cosBit);
    }

    // av1_fdct16: the transform of half its size makes every other number of the sums, and the differences the rest.
    private static void Dct16<T>(Span<T> input, Span<T> output, int step, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        Fold(input[..16]);
        Dct8(input[..8], output, 2 * step, cosBit);
        Span<T> v = input.Slice(8, 8);
        Dct16Odd(v, cosBit);
        output[1 * step] = v[0];
        output[9 * step] = v[1];
        output[5 * step] = v[2];
        output[13 * step] = v[3];
        output[3 * step] = v[4];
        output[11 * step] = v[5];
        output[7 * step] = v[6];
        output[15 * step] = v[7];
    }

    private static void Dct16Odd<T>(Span<T> v, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        v = v[..8];
        Mirror(ref v[2], ref v[5], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[3], ref v[4], -cospi[32], cospi[32], cosBit);

        Cross(ref v[0], ref v[3]);
        Cross(ref v[1], ref v[2]);
        Cross(ref v[7], ref v[4]);
        Cross(ref v[6], ref v[5]);

        Mirror(ref v[1], ref v[6], -cospi[16], cospi[48], cosBit);
        Mirror(ref v[2], ref v[5], -cospi[48], -cospi[16], cosBit);

        Cross(ref v[0], ref v[1]);
        Cross(ref v[3], ref v[2]);
        Cross(ref v[4], ref v[5]);
        Cross(ref v[7], ref v[6]);

        Turn(ref v[0], ref v[7], cospi[60], cospi[4], cosBit);
        Turn(ref v[1], ref v[6], cospi[28], cospi[36], cosBit);
        Turn(ref v[2], ref v[5], cospi[44], cospi[20], cosBit);
        Turn(ref v[3], ref v[4], cospi[12], cospi[52], cosBit);
    }

    // av1_fdct32: the transform of half its size makes every other number of the sums, and the differences the rest.
    private static void Dct32<T>(Span<T> input, Span<T> output, int step, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        Fold(input[..32]);
        Dct16(input[..16], output, 2 * step, cosBit);
        Span<T> v = input.Slice(16, 16);
        Dct32Odd(v, cosBit);
        output[1 * step] = v[0];
        output[17 * step] = v[1];
        output[9 * step] = v[2];
        output[25 * step] = v[3];
        output[5 * step] = v[4];
        output[21 * step] = v[5];
        output[13 * step] = v[6];
        output[29 * step] = v[7];
        output[3 * step] = v[8];
        output[19 * step] = v[9];
        output[11 * step] = v[10];
        output[27 * step] = v[11];
        output[7 * step] = v[12];
        output[23 * step] = v[13];
        output[15 * step] = v[14];
        output[31 * step] = v[15];
    }

    private static void Dct32Odd<T>(Span<T> v, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        v = v[..16];
        Mirror(ref v[4], ref v[11], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[5], ref v[10], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[6], ref v[9], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[7], ref v[8], -cospi[32], cospi[32], cosBit);

        Cross(ref v[0], ref v[7]);
        Cross(ref v[1], ref v[6]);
        Cross(ref v[2], ref v[5]);
        Cross(ref v[3], ref v[4]);
        Cross(ref v[15], ref v[8]);
        Cross(ref v[14], ref v[9]);
        Cross(ref v[13], ref v[10]);
        Cross(ref v[12], ref v[11]);

        Mirror(ref v[2], ref v[13], -cospi[16], cospi[48], cosBit);
        Mirror(ref v[3], ref v[12], -cospi[16], cospi[48], cosBit);
        Mirror(ref v[4], ref v[11], -cospi[48], -cospi[16], cosBit);
        Mirror(ref v[5], ref v[10], -cospi[48], -cospi[16], cosBit);

        Cross(ref v[0], ref v[3]);
        Cross(ref v[1], ref v[2]);
        Cross(ref v[7], ref v[4]);
        Cross(ref v[6], ref v[5]);
        Cross(ref v[8], ref v[11]);
        Cross(ref v[9], ref v[10]);
        Cross(ref v[15], ref v[12]);
        Cross(ref v[14], ref v[13]);

        Mirror(ref v[1], ref v[14], -cospi[8], cospi[56], cosBit);
        Mirror(ref v[2], ref v[13], -cospi[56], -cospi[8], cosBit);
        Mirror(ref v[5], ref v[10], -cospi[40], cospi[24], cosBit);
        Mirror(ref v[6], ref v[9], -cospi[24], -cospi[40], cosBit);

        Cross(ref v[0], ref v[1]);
        Cross(ref v[3], ref v[2]);
        Cross(ref v[4], ref v[5]);
        Cross(ref v[7], ref v[6]);
        Cross(ref v[8], ref v[9]);
        Cross(ref v[11], ref v[10]);
        Cross(ref v[12], ref v[13]);
        Cross(ref v[15], ref v[14]);

        Turn(ref v[0], ref v[15], cospi[62], cospi[2], cosBit);
        Turn(ref v[1], ref v[14], cospi[30], cospi[34], cosBit);
        Turn(ref v[2], ref v[13], cospi[46], cospi[18], cosBit);
        Turn(ref v[3], ref v[12], cospi[14], cospi[50], cosBit);
        Turn(ref v[4], ref v[11], cospi[54], cospi[10], cosBit);
        Turn(ref v[5], ref v[10], cospi[22], cospi[42], cosBit);
        Turn(ref v[6], ref v[9], cospi[38], cospi[26], cosBit);
        Turn(ref v[7], ref v[8], cospi[6], cospi[58], cosBit);
    }

    // av1_fdct64: the transform of half its size makes every other number of the sums, and the differences the rest.
    private static void Dct64<T>(Span<T> input, Span<T> output, int step, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        Fold(input[..64]);
        Dct32(input[..32], output, 2 * step, cosBit);
        Span<T> v = input.Slice(32, 32);
        Dct64OddBegin(v, cosBit);
        Dct64OddEnd(v, cosBit);
        output[1 * step] = v[0];
        output[33 * step] = v[1];
        output[17 * step] = v[2];
        output[49 * step] = v[3];
        output[9 * step] = v[4];
        output[41 * step] = v[5];
        output[25 * step] = v[6];
        output[57 * step] = v[7];
        output[5 * step] = v[8];
        output[37 * step] = v[9];
        output[21 * step] = v[10];
        output[53 * step] = v[11];
        output[13 * step] = v[12];
        output[45 * step] = v[13];
        output[29 * step] = v[14];
        output[61 * step] = v[15];
        output[3 * step] = v[16];
        output[35 * step] = v[17];
        output[19 * step] = v[18];
        output[51 * step] = v[19];
        output[11 * step] = v[20];
        output[43 * step] = v[21];
        output[27 * step] = v[22];
        output[59 * step] = v[23];
        output[7 * step] = v[24];
        output[39 * step] = v[25];
        output[23 * step] = v[26];
        output[55 * step] = v[27];
        output[15 * step] = v[28];
        output[47 * step] = v[29];
        output[31 * step] = v[30];
        output[63 * step] = v[31];
    }

    private static void Dct64OddBegin<T>(Span<T> v, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        v = v[..32];
        Mirror(ref v[8], ref v[23], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[9], ref v[22], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[10], ref v[21], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[11], ref v[20], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[12], ref v[19], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[13], ref v[18], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[14], ref v[17], -cospi[32], cospi[32], cosBit);
        Mirror(ref v[15], ref v[16], -cospi[32], cospi[32], cosBit);

        Cross(ref v[0], ref v[15]);
        Cross(ref v[1], ref v[14]);
        Cross(ref v[2], ref v[13]);
        Cross(ref v[3], ref v[12]);
        Cross(ref v[4], ref v[11]);
        Cross(ref v[5], ref v[10]);
        Cross(ref v[6], ref v[9]);
        Cross(ref v[7], ref v[8]);
        Cross(ref v[31], ref v[16]);
        Cross(ref v[30], ref v[17]);
        Cross(ref v[29], ref v[18]);
        Cross(ref v[28], ref v[19]);
        Cross(ref v[27], ref v[20]);
        Cross(ref v[26], ref v[21]);
        Cross(ref v[25], ref v[22]);
        Cross(ref v[24], ref v[23]);

        Mirror(ref v[4], ref v[27], -cospi[16], cospi[48], cosBit);
        Mirror(ref v[5], ref v[26], -cospi[16], cospi[48], cosBit);
        Mirror(ref v[6], ref v[25], -cospi[16], cospi[48], cosBit);
        Mirror(ref v[7], ref v[24], -cospi[16], cospi[48], cosBit);
        Mirror(ref v[8], ref v[23], -cospi[48], -cospi[16], cosBit);
        Mirror(ref v[9], ref v[22], -cospi[48], -cospi[16], cosBit);
        Mirror(ref v[10], ref v[21], -cospi[48], -cospi[16], cosBit);
        Mirror(ref v[11], ref v[20], -cospi[48], -cospi[16], cosBit);

        Cross(ref v[0], ref v[7]);
        Cross(ref v[1], ref v[6]);
        Cross(ref v[2], ref v[5]);
        Cross(ref v[3], ref v[4]);
        Cross(ref v[15], ref v[8]);
        Cross(ref v[14], ref v[9]);
        Cross(ref v[13], ref v[10]);
        Cross(ref v[12], ref v[11]);
        Cross(ref v[16], ref v[23]);
        Cross(ref v[17], ref v[22]);
        Cross(ref v[18], ref v[21]);
        Cross(ref v[19], ref v[20]);
        Cross(ref v[31], ref v[24]);
        Cross(ref v[30], ref v[25]);
        Cross(ref v[29], ref v[26]);
        Cross(ref v[28], ref v[27]);
    }

    private static void Dct64OddEnd<T>(Span<T> v, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        v = v[..32];
        Mirror(ref v[2], ref v[29], -cospi[8], cospi[56], cosBit);
        Mirror(ref v[3], ref v[28], -cospi[8], cospi[56], cosBit);
        Mirror(ref v[4], ref v[27], -cospi[56], -cospi[8], cosBit);
        Mirror(ref v[5], ref v[26], -cospi[56], -cospi[8], cosBit);
        Mirror(ref v[10], ref v[21], -cospi[40], cospi[24], cosBit);
        Mirror(ref v[11], ref v[20], -cospi[40], cospi[24], cosBit);
        Mirror(ref v[12], ref v[19], -cospi[24], -cospi[40], cosBit);
        Mirror(ref v[13], ref v[18], -cospi[24], -cospi[40], cosBit);

        Cross(ref v[0], ref v[3]);
        Cross(ref v[1], ref v[2]);
        Cross(ref v[7], ref v[4]);
        Cross(ref v[6], ref v[5]);
        Cross(ref v[8], ref v[11]);
        Cross(ref v[9], ref v[10]);
        Cross(ref v[15], ref v[12]);
        Cross(ref v[14], ref v[13]);
        Cross(ref v[16], ref v[19]);
        Cross(ref v[17], ref v[18]);
        Cross(ref v[23], ref v[20]);
        Cross(ref v[22], ref v[21]);
        Cross(ref v[24], ref v[27]);
        Cross(ref v[25], ref v[26]);
        Cross(ref v[31], ref v[28]);
        Cross(ref v[30], ref v[29]);

        Mirror(ref v[1], ref v[30], -cospi[4], cospi[60], cosBit);
        Mirror(ref v[2], ref v[29], -cospi[60], -cospi[4], cosBit);
        Mirror(ref v[5], ref v[26], -cospi[36], cospi[28], cosBit);
        Mirror(ref v[6], ref v[25], -cospi[28], -cospi[36], cosBit);
        Mirror(ref v[9], ref v[22], -cospi[20], cospi[44], cosBit);
        Mirror(ref v[10], ref v[21], -cospi[44], -cospi[20], cosBit);
        Mirror(ref v[13], ref v[18], -cospi[52], cospi[12], cosBit);
        Mirror(ref v[14], ref v[17], -cospi[12], -cospi[52], cosBit);

        Cross(ref v[0], ref v[1]);
        Cross(ref v[3], ref v[2]);
        Cross(ref v[4], ref v[5]);
        Cross(ref v[7], ref v[6]);
        Cross(ref v[8], ref v[9]);
        Cross(ref v[11], ref v[10]);
        Cross(ref v[12], ref v[13]);
        Cross(ref v[15], ref v[14]);
        Cross(ref v[16], ref v[17]);
        Cross(ref v[19], ref v[18]);
        Cross(ref v[20], ref v[21]);
        Cross(ref v[23], ref v[22]);
        Cross(ref v[24], ref v[25]);
        Cross(ref v[27], ref v[26]);
        Cross(ref v[28], ref v[29]);
        Cross(ref v[31], ref v[30]);

        Turn(ref v[0], ref v[31], cospi[63], cospi[1], cosBit);
        Turn(ref v[1], ref v[30], cospi[31], cospi[33], cosBit);
        Turn(ref v[2], ref v[29], cospi[47], cospi[17], cosBit);
        Turn(ref v[3], ref v[28], cospi[15], cospi[49], cosBit);
        Turn(ref v[4], ref v[27], cospi[55], cospi[9], cosBit);
        Turn(ref v[5], ref v[26], cospi[23], cospi[41], cosBit);
        Turn(ref v[6], ref v[25], cospi[39], cospi[25], cosBit);
        Turn(ref v[7], ref v[24], cospi[7], cospi[57], cosBit);
        Turn(ref v[8], ref v[23], cospi[59], cospi[5], cosBit);
        Turn(ref v[9], ref v[22], cospi[27], cospi[37], cosBit);
        Turn(ref v[10], ref v[21], cospi[43], cospi[21], cosBit);
        Turn(ref v[11], ref v[20], cospi[11], cospi[53], cosBit);
        Turn(ref v[12], ref v[19], cospi[51], cospi[13], cosBit);
        Turn(ref v[13], ref v[18], cospi[19], cospi[45], cosBit);
        Turn(ref v[14], ref v[17], cospi[35], cospi[29], cosBit);
        Turn(ref v[15], ref v[16], cospi[3], cospi[61], cosBit);
    }

    // Two numbers turned: the first one's share of itself and of the other.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Turn<T>(ref T a, ref T b, int own, int other, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        T first = a;
        a = T.HalfBtf(own, first, other, b, cosBit);
        b = T.HalfBtf(-other, first, own, b, cosBit);
    }

    // Two numbers turned and the second one mirrored.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mirror<T>(ref T a, ref T b, int own, int other, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        T first = a;
        a = T.HalfBtf(own, first, other, b, cosBit);
        b = T.HalfBtf(other, first, -own, b, cosBit);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Cross<T>(ref T a, ref T b)
        where T : unmanaged, ITransformLane<T>
    {
        T first = a;
        a = first + b;
        b = first - b;
    }

    // The first step of each transform: the sums and the differences of the first half and the second turned round.
    private static void Fold<T>(Span<T> values)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0, j = values.Length - 1; i < j; i++, j--)
            Cross(ref values[i], ref values[j]);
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
}
