// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/av1_inv_txfm2d.c, av1/common/av1_inv_txfm1d.c, av1/common/idct.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Transform;

internal static class InverseTransform
{
    private const int CosBit = 12;
    private const int UnitQuantShift = 2;

    // av1_inv_txfm_shift_ls: the shifts after the row pass and after the column pass.
    private static readonly sbyte[][] Shifts =
    [
        [0, -4],
        [-1, -4],
        [-2, -4],
        [-2, -4],
        [-2, -4],
        [0, -4],
        [0, -4],
        [-1, -4],
        [-1, -4],
        [-1, -4],
        [-1, -4],
        [-1, -4],
        [-1, -4],
        [-1, -4],
        [-1, -4],
        [-2, -4],
        [-2, -4],
        [-2, -4],
        [-2, -4],
    ];

    // av1_inv_txfm2d_add_<size>_c: the dequantised coefficients are column by column at the coded size, the result is
    // added to the prediction in dest. A block with no coded coefficient is left as predicted.
    internal static void AddTo(
        ReadOnlySpan<int> dqcoeffs,
        Span<ushort> dest,
        int stride,
        TxSize txSize,
        TxType txType,
        int bitDepth,
        int eob
    )
    {
        if (eob == 0)
            return;
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        ReadOnlySpan<sbyte> shift = Shifts[(int)txSize];
        // av1_gen_inv_stage_range: every stage of a pass clamps to one range per depth.
        int rowRange =
            bitDepth == 8 ? 16
            : bitDepth == 10 ? 18
            : 20;
        int columnRange = bitDepth == 12 ? 18 : 16;
        TxType1D columnType = TxSizes.VerticalType(txType);
        TxType1D rowType = TxSizes.HorizontalType(txType);
        bool upDown = columnType == TxType1D.FlipAdst;
        bool leftRight = rowType == TxType1D.FlipAdst;
        bool halfRectangle = TransformMath.IsHalfRectangle(w, h);
        int codedWidth = TxSizes.CodedWidth(txSize);
        int codedHeight = TxSizes.CodedHeight(txSize);
        int max = (1 << bitDepth) - 1;

        Span<int> buffer = stackalloc int[w * h];
        Span<int> tempIn = stackalloc int[64];
        Span<int> tempOut = stackalloc int[64];

        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                int value = c < codedWidth && r < codedHeight ? dqcoeffs[c * codedHeight + r] : 0;
                if (halfRectangle)
                    value = TransformMath.RoundShift((long)value * TransformMath.NewInvSqrt2, TransformMath.NewSqrt2Bits);
                tempIn[c] = value;
            }

            TransformMath.ClampBuffer(tempIn[..w], bitDepth + 8);
            Span<int> row = buffer.Slice(r * w, w);
            Kernel(rowType, w, tempIn[..w], row, rowRange);
            TransformMath.RoundShiftArray(row, -shift[0]);
        }

        for (int c = 0; c < w; c++)
        {
            int column = leftRight ? w - c - 1 : c;
            for (int r = 0; r < h; r++)
                tempIn[r] = buffer[r * w + column];
            TransformMath.ClampBuffer(tempIn[..h], Math.Max(bitDepth + 6, 16));
            Kernel(columnType, h, tempIn[..h], tempOut[..h], columnRange);
            TransformMath.RoundShiftArray(tempOut[..h], -shift[1]);
            for (int r = 0; r < h; r++)
            {
                int at = r * stride + c;
                dest[at] = (ushort)Math.Clamp(dest[at] + tempOut[upDown ? h - r - 1 : r], 0, max);
            }
        }
    }

    // av1_highbd_iwht4x4_add: the lossless 4x4 inverse Walsh-Hadamard transform, DC only when eob is 1.
    internal static void WhtAddTo(ReadOnlySpan<int> dqcoeffs, Span<ushort> dest, int stride, int bitDepth, int eob)
    {
        if (eob == 0)
            return;
        int max = (1 << bitDepth) - 1;
        Span<int> output = stackalloc int[16];
        if (eob > 1)
        {
            for (int i = 0; i < 4; i++)
            {
                int a1 = dqcoeffs[i] >> UnitQuantShift;
                int c1 = dqcoeffs[4 + i] >> UnitQuantShift;
                int d1 = dqcoeffs[8 + i] >> UnitQuantShift;
                int b1 = dqcoeffs[12 + i] >> UnitQuantShift;
                Butterfly(ref a1, ref b1, ref c1, ref d1);
                output[i] = a1;
                output[4 + i] = b1;
                output[8 + i] = c1;
                output[12 + i] = d1;
            }

            for (int i = 0; i < 4; i++)
            {
                int a1 = output[i * 4];
                int c1 = output[i * 4 + 1];
                int d1 = output[i * 4 + 2];
                int b1 = output[i * 4 + 3];
                Butterfly(ref a1, ref b1, ref c1, ref d1);
                dest[i] = (ushort)Math.Clamp(dest[i] + a1, 0, max);
                dest[stride + i] = (ushort)Math.Clamp(dest[stride + i] + b1, 0, max);
                dest[2 * stride + i] = (ushort)Math.Clamp(dest[2 * stride + i] + c1, 0, max);
                dest[3 * stride + i] = (ushort)Math.Clamp(dest[3 * stride + i] + d1, 0, max);
            }

            return;
        }

        int a = dqcoeffs[0] >> UnitQuantShift;
        int e = a >> 1;
        a -= e;
        Span<int> top = [a, e, e, e];
        for (int i = 0; i < 4; i++)
        {
            int e1 = top[i] >> 1;
            int a1 = top[i] - e1;
            dest[i] = (ushort)Math.Clamp(dest[i] + a1, 0, max);
            dest[stride + i] = (ushort)Math.Clamp(dest[stride + i] + e1, 0, max);
            dest[2 * stride + i] = (ushort)Math.Clamp(dest[2 * stride + i] + e1, 0, max);
            dest[3 * stride + i] = (ushort)Math.Clamp(dest[3 * stride + i] + e1, 0, max);
        }
    }

    private static void Butterfly(ref int a1, ref int b1, ref int c1, ref int d1)
    {
        a1 += c1;
        d1 -= b1;
        int e1 = (a1 - d1) >> 1;
        b1 = e1 - b1;
        c1 = e1 - c1;
        a1 -= b1;
        d1 += c1;
    }

    // inv_txfm_type_to_func over av1_txfm_type_ls: a flipped ADST is the ADST with flipped data.
    private static void Kernel(TxType1D type, int size, ReadOnlySpan<int> input, Span<int> output, int range)
    {
        switch (type, size)
        {
            case (TxType1D.Dct, 4):
                Dct4(input, output, CosBit, range);
                break;
            case (TxType1D.Dct, 8):
                Dct8(input, output, CosBit, range);
                break;
            case (TxType1D.Dct, 16):
                Dct16(input, output, CosBit, range);
                break;
            case (TxType1D.Dct, 32):
                Dct32(input, output, CosBit, range);
                break;
            case (TxType1D.Dct, 64):
                Dct64(input, output, CosBit, range);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 4):
                Adst4(input, output, CosBit);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 8):
                Adst8(input, output, CosBit, range);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 16):
                Adst16(input, output, CosBit, range);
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

    // av1_idct4.
    private static void Dct4(ReadOnlySpan<int> input, Span<int> output, int cosBit, int range)
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<int> bf0,
            bf1;
        Span<int> step = stackalloc int[4];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = input[2];
        bf1[2] = input[1];
        bf1[3] = input[3];
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = TransformMath.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = TransformMath.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[3], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[2], range);
        bf1[2] = TransformMath.ClampValue(bf0[1] - bf0[2], range);
        bf1[3] = TransformMath.ClampValue(bf0[0] - bf0[3], range);
    }

    // av1_idct8.
    private static void Dct8(ReadOnlySpan<int> input, Span<int> output, int cosBit, int range)
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<int> bf0,
            bf1;
        Span<int> step = stackalloc int[8];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = input[4];
        bf1[2] = input[2];
        bf1[3] = input[6];
        bf1[4] = input[1];
        bf1[5] = input[5];
        bf1[6] = input[3];
        bf1[7] = input[7];
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = TransformMath.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = TransformMath.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = TransformMath.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[5], range);
        bf1[5] = TransformMath.ClampValue(bf0[4] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(-bf0[6] + bf0[7], range);
        bf1[7] = TransformMath.ClampValue(bf0[6] + bf0[7], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[3], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[2], range);
        bf1[2] = TransformMath.ClampValue(bf0[1] - bf0[2], range);
        bf1[3] = TransformMath.ClampValue(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = TransformMath.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[7], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[6], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[5], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[4], range);
        bf1[4] = TransformMath.ClampValue(bf0[3] - bf0[4], range);
        bf1[5] = TransformMath.ClampValue(bf0[2] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(bf0[1] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[0] - bf0[7], range);
    }

    // av1_idct16.
    private static void Dct16(ReadOnlySpan<int> input, Span<int> output, int cosBit, int range)
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<int> bf0,
            bf1;
        Span<int> step = stackalloc int[16];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = input[8];
        bf1[2] = input[4];
        bf1[3] = input[12];
        bf1[4] = input[2];
        bf1[5] = input[10];
        bf1[6] = input[6];
        bf1[7] = input[14];
        bf1[8] = input[1];
        bf1[9] = input[9];
        bf1[10] = input[5];
        bf1[11] = input[13];
        bf1[12] = input[3];
        bf1[13] = input[11];
        bf1[14] = input[7];
        bf1[15] = input[15];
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
        bf1[8] = TransformMath.HalfBtf(cospi[60], bf0[8], -cospi[4], bf0[15], cosBit);
        bf1[9] = TransformMath.HalfBtf(cospi[28], bf0[9], -cospi[36], bf0[14], cosBit);
        bf1[10] = TransformMath.HalfBtf(cospi[44], bf0[10], -cospi[20], bf0[13], cosBit);
        bf1[11] = TransformMath.HalfBtf(cospi[12], bf0[11], -cospi[52], bf0[12], cosBit);
        bf1[12] = TransformMath.HalfBtf(cospi[52], bf0[11], cospi[12], bf0[12], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[20], bf0[10], cospi[44], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(cospi[36], bf0[9], cospi[28], bf0[14], cosBit);
        bf1[15] = TransformMath.HalfBtf(cospi[4], bf0[8], cospi[60], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = TransformMath.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[9], range);
        bf1[9] = TransformMath.ClampValue(bf0[8] - bf0[9], range);
        bf1[10] = TransformMath.ClampValue(-bf0[10] + bf0[11], range);
        bf1[11] = TransformMath.ClampValue(bf0[10] + bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[12] + bf0[13], range);
        bf1[13] = TransformMath.ClampValue(bf0[12] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(-bf0[14] + bf0[15], range);
        bf1[15] = TransformMath.ClampValue(bf0[14] + bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = TransformMath.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = TransformMath.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[5], range);
        bf1[5] = TransformMath.ClampValue(bf0[4] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(-bf0[6] + bf0[7], range);
        bf1[7] = TransformMath.ClampValue(bf0[6] + bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = TransformMath.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = TransformMath.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = TransformMath.HalfBtf(-cospi[16], bf0[10], cospi[48], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(cospi[48], bf0[9], cospi[16], bf0[14], cosBit);
        bf1[15] = bf0[15];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[3], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[2], range);
        bf1[2] = TransformMath.ClampValue(bf0[1] - bf0[2], range);
        bf1[3] = TransformMath.ClampValue(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = TransformMath.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[11], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[10], range);
        bf1[10] = TransformMath.ClampValue(bf0[9] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[8] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(-bf0[12] + bf0[15], range);
        bf1[13] = TransformMath.ClampValue(-bf0[13] + bf0[14], range);
        bf1[14] = TransformMath.ClampValue(bf0[13] + bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[12] + bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[7], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[6], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[5], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[4], range);
        bf1[4] = TransformMath.ClampValue(bf0[3] - bf0[4], range);
        bf1[5] = TransformMath.ClampValue(bf0[2] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(bf0[1] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[0] - bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = TransformMath.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = TransformMath.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = TransformMath.HalfBtf(cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[15], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[14], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[13], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[12], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[11], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[10], range);
        bf1[6] = TransformMath.ClampValue(bf0[6] + bf0[9], range);
        bf1[7] = TransformMath.ClampValue(bf0[7] + bf0[8], range);
        bf1[8] = TransformMath.ClampValue(bf0[7] - bf0[8], range);
        bf1[9] = TransformMath.ClampValue(bf0[6] - bf0[9], range);
        bf1[10] = TransformMath.ClampValue(bf0[5] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[4] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[3] - bf0[12], range);
        bf1[13] = TransformMath.ClampValue(bf0[2] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(bf0[1] - bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[0] - bf0[15], range);
    }

    // av1_idct32.
    private static void Dct32(ReadOnlySpan<int> input, Span<int> output, int cosBit, int range)
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<int> bf0,
            bf1;
        Span<int> step = stackalloc int[32];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = input[16];
        bf1[2] = input[8];
        bf1[3] = input[24];
        bf1[4] = input[4];
        bf1[5] = input[20];
        bf1[6] = input[12];
        bf1[7] = input[28];
        bf1[8] = input[2];
        bf1[9] = input[18];
        bf1[10] = input[10];
        bf1[11] = input[26];
        bf1[12] = input[6];
        bf1[13] = input[22];
        bf1[14] = input[14];
        bf1[15] = input[30];
        bf1[16] = input[1];
        bf1[17] = input[17];
        bf1[18] = input[9];
        bf1[19] = input[25];
        bf1[20] = input[5];
        bf1[21] = input[21];
        bf1[22] = input[13];
        bf1[23] = input[29];
        bf1[24] = input[3];
        bf1[25] = input[19];
        bf1[26] = input[11];
        bf1[27] = input[27];
        bf1[28] = input[7];
        bf1[29] = input[23];
        bf1[30] = input[15];
        bf1[31] = input[31];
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
        bf1[16] = TransformMath.HalfBtf(cospi[62], bf0[16], -cospi[2], bf0[31], cosBit);
        bf1[17] = TransformMath.HalfBtf(cospi[30], bf0[17], -cospi[34], bf0[30], cosBit);
        bf1[18] = TransformMath.HalfBtf(cospi[46], bf0[18], -cospi[18], bf0[29], cosBit);
        bf1[19] = TransformMath.HalfBtf(cospi[14], bf0[19], -cospi[50], bf0[28], cosBit);
        bf1[20] = TransformMath.HalfBtf(cospi[54], bf0[20], -cospi[10], bf0[27], cosBit);
        bf1[21] = TransformMath.HalfBtf(cospi[22], bf0[21], -cospi[42], bf0[26], cosBit);
        bf1[22] = TransformMath.HalfBtf(cospi[38], bf0[22], -cospi[26], bf0[25], cosBit);
        bf1[23] = TransformMath.HalfBtf(cospi[6], bf0[23], -cospi[58], bf0[24], cosBit);
        bf1[24] = TransformMath.HalfBtf(cospi[58], bf0[23], cospi[6], bf0[24], cosBit);
        bf1[25] = TransformMath.HalfBtf(cospi[26], bf0[22], cospi[38], bf0[25], cosBit);
        bf1[26] = TransformMath.HalfBtf(cospi[42], bf0[21], cospi[22], bf0[26], cosBit);
        bf1[27] = TransformMath.HalfBtf(cospi[10], bf0[20], cospi[54], bf0[27], cosBit);
        bf1[28] = TransformMath.HalfBtf(cospi[50], bf0[19], cospi[14], bf0[28], cosBit);
        bf1[29] = TransformMath.HalfBtf(cospi[18], bf0[18], cospi[46], bf0[29], cosBit);
        bf1[30] = TransformMath.HalfBtf(cospi[34], bf0[17], cospi[30], bf0[30], cosBit);
        bf1[31] = TransformMath.HalfBtf(cospi[2], bf0[16], cospi[62], bf0[31], cosBit);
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
        bf1[8] = TransformMath.HalfBtf(cospi[60], bf0[8], -cospi[4], bf0[15], cosBit);
        bf1[9] = TransformMath.HalfBtf(cospi[28], bf0[9], -cospi[36], bf0[14], cosBit);
        bf1[10] = TransformMath.HalfBtf(cospi[44], bf0[10], -cospi[20], bf0[13], cosBit);
        bf1[11] = TransformMath.HalfBtf(cospi[12], bf0[11], -cospi[52], bf0[12], cosBit);
        bf1[12] = TransformMath.HalfBtf(cospi[52], bf0[11], cospi[12], bf0[12], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[20], bf0[10], cospi[44], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(cospi[36], bf0[9], cospi[28], bf0[14], cosBit);
        bf1[15] = TransformMath.HalfBtf(cospi[4], bf0[8], cospi[60], bf0[15], cosBit);
        bf1[16] = TransformMath.ClampValue(bf0[16] + bf0[17], range);
        bf1[17] = TransformMath.ClampValue(bf0[16] - bf0[17], range);
        bf1[18] = TransformMath.ClampValue(-bf0[18] + bf0[19], range);
        bf1[19] = TransformMath.ClampValue(bf0[18] + bf0[19], range);
        bf1[20] = TransformMath.ClampValue(bf0[20] + bf0[21], range);
        bf1[21] = TransformMath.ClampValue(bf0[20] - bf0[21], range);
        bf1[22] = TransformMath.ClampValue(-bf0[22] + bf0[23], range);
        bf1[23] = TransformMath.ClampValue(bf0[22] + bf0[23], range);
        bf1[24] = TransformMath.ClampValue(bf0[24] + bf0[25], range);
        bf1[25] = TransformMath.ClampValue(bf0[24] - bf0[25], range);
        bf1[26] = TransformMath.ClampValue(-bf0[26] + bf0[27], range);
        bf1[27] = TransformMath.ClampValue(bf0[26] + bf0[27], range);
        bf1[28] = TransformMath.ClampValue(bf0[28] + bf0[29], range);
        bf1[29] = TransformMath.ClampValue(bf0[28] - bf0[29], range);
        bf1[30] = TransformMath.ClampValue(-bf0[30] + bf0[31], range);
        bf1[31] = TransformMath.ClampValue(bf0[30] + bf0[31], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = TransformMath.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[9], range);
        bf1[9] = TransformMath.ClampValue(bf0[8] - bf0[9], range);
        bf1[10] = TransformMath.ClampValue(-bf0[10] + bf0[11], range);
        bf1[11] = TransformMath.ClampValue(bf0[10] + bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[12] + bf0[13], range);
        bf1[13] = TransformMath.ClampValue(bf0[12] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(-bf0[14] + bf0[15], range);
        bf1[15] = TransformMath.ClampValue(bf0[14] + bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = TransformMath.HalfBtf(-cospi[8], bf0[17], cospi[56], bf0[30], cosBit);
        bf1[18] = TransformMath.HalfBtf(-cospi[56], bf0[18], -cospi[8], bf0[29], cosBit);
        bf1[19] = bf0[19];
        bf1[20] = bf0[20];
        bf1[21] = TransformMath.HalfBtf(-cospi[40], bf0[21], cospi[24], bf0[26], cosBit);
        bf1[22] = TransformMath.HalfBtf(-cospi[24], bf0[22], -cospi[40], bf0[25], cosBit);
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = TransformMath.HalfBtf(-cospi[40], bf0[22], cospi[24], bf0[25], cosBit);
        bf1[26] = TransformMath.HalfBtf(cospi[24], bf0[21], cospi[40], bf0[26], cosBit);
        bf1[27] = bf0[27];
        bf1[28] = bf0[28];
        bf1[29] = TransformMath.HalfBtf(-cospi[8], bf0[18], cospi[56], bf0[29], cosBit);
        bf1[30] = TransformMath.HalfBtf(cospi[56], bf0[17], cospi[8], bf0[30], cosBit);
        bf1[31] = bf0[31];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = TransformMath.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = TransformMath.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[5], range);
        bf1[5] = TransformMath.ClampValue(bf0[4] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(-bf0[6] + bf0[7], range);
        bf1[7] = TransformMath.ClampValue(bf0[6] + bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = TransformMath.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = TransformMath.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = TransformMath.HalfBtf(-cospi[16], bf0[10], cospi[48], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(cospi[48], bf0[9], cospi[16], bf0[14], cosBit);
        bf1[15] = bf0[15];
        bf1[16] = TransformMath.ClampValue(bf0[16] + bf0[19], range);
        bf1[17] = TransformMath.ClampValue(bf0[17] + bf0[18], range);
        bf1[18] = TransformMath.ClampValue(bf0[17] - bf0[18], range);
        bf1[19] = TransformMath.ClampValue(bf0[16] - bf0[19], range);
        bf1[20] = TransformMath.ClampValue(-bf0[20] + bf0[23], range);
        bf1[21] = TransformMath.ClampValue(-bf0[21] + bf0[22], range);
        bf1[22] = TransformMath.ClampValue(bf0[21] + bf0[22], range);
        bf1[23] = TransformMath.ClampValue(bf0[20] + bf0[23], range);
        bf1[24] = TransformMath.ClampValue(bf0[24] + bf0[27], range);
        bf1[25] = TransformMath.ClampValue(bf0[25] + bf0[26], range);
        bf1[26] = TransformMath.ClampValue(bf0[25] - bf0[26], range);
        bf1[27] = TransformMath.ClampValue(bf0[24] - bf0[27], range);
        bf1[28] = TransformMath.ClampValue(-bf0[28] + bf0[31], range);
        bf1[29] = TransformMath.ClampValue(-bf0[29] + bf0[30], range);
        bf1[30] = TransformMath.ClampValue(bf0[29] + bf0[30], range);
        bf1[31] = TransformMath.ClampValue(bf0[28] + bf0[31], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[3], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[2], range);
        bf1[2] = TransformMath.ClampValue(bf0[1] - bf0[2], range);
        bf1[3] = TransformMath.ClampValue(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = TransformMath.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[11], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[10], range);
        bf1[10] = TransformMath.ClampValue(bf0[9] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[8] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(-bf0[12] + bf0[15], range);
        bf1[13] = TransformMath.ClampValue(-bf0[13] + bf0[14], range);
        bf1[14] = TransformMath.ClampValue(bf0[13] + bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[12] + bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = TransformMath.HalfBtf(-cospi[16], bf0[18], cospi[48], bf0[29], cosBit);
        bf1[19] = TransformMath.HalfBtf(-cospi[16], bf0[19], cospi[48], bf0[28], cosBit);
        bf1[20] = TransformMath.HalfBtf(-cospi[48], bf0[20], -cospi[16], bf0[27], cosBit);
        bf1[21] = TransformMath.HalfBtf(-cospi[48], bf0[21], -cospi[16], bf0[26], cosBit);
        bf1[22] = bf0[22];
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = bf0[25];
        bf1[26] = TransformMath.HalfBtf(-cospi[16], bf0[21], cospi[48], bf0[26], cosBit);
        bf1[27] = TransformMath.HalfBtf(-cospi[16], bf0[20], cospi[48], bf0[27], cosBit);
        bf1[28] = TransformMath.HalfBtf(cospi[48], bf0[19], cospi[16], bf0[28], cosBit);
        bf1[29] = TransformMath.HalfBtf(cospi[48], bf0[18], cospi[16], bf0[29], cosBit);
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[7], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[6], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[5], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[4], range);
        bf1[4] = TransformMath.ClampValue(bf0[3] - bf0[4], range);
        bf1[5] = TransformMath.ClampValue(bf0[2] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(bf0[1] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[0] - bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = TransformMath.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = TransformMath.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = TransformMath.HalfBtf(cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = TransformMath.ClampValue(bf0[16] + bf0[23], range);
        bf1[17] = TransformMath.ClampValue(bf0[17] + bf0[22], range);
        bf1[18] = TransformMath.ClampValue(bf0[18] + bf0[21], range);
        bf1[19] = TransformMath.ClampValue(bf0[19] + bf0[20], range);
        bf1[20] = TransformMath.ClampValue(bf0[19] - bf0[20], range);
        bf1[21] = TransformMath.ClampValue(bf0[18] - bf0[21], range);
        bf1[22] = TransformMath.ClampValue(bf0[17] - bf0[22], range);
        bf1[23] = TransformMath.ClampValue(bf0[16] - bf0[23], range);
        bf1[24] = TransformMath.ClampValue(-bf0[24] + bf0[31], range);
        bf1[25] = TransformMath.ClampValue(-bf0[25] + bf0[30], range);
        bf1[26] = TransformMath.ClampValue(-bf0[26] + bf0[29], range);
        bf1[27] = TransformMath.ClampValue(-bf0[27] + bf0[28], range);
        bf1[28] = TransformMath.ClampValue(bf0[27] + bf0[28], range);
        bf1[29] = TransformMath.ClampValue(bf0[26] + bf0[29], range);
        bf1[30] = TransformMath.ClampValue(bf0[25] + bf0[30], range);
        bf1[31] = TransformMath.ClampValue(bf0[24] + bf0[31], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[15], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[14], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[13], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[12], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[11], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[10], range);
        bf1[6] = TransformMath.ClampValue(bf0[6] + bf0[9], range);
        bf1[7] = TransformMath.ClampValue(bf0[7] + bf0[8], range);
        bf1[8] = TransformMath.ClampValue(bf0[7] - bf0[8], range);
        bf1[9] = TransformMath.ClampValue(bf0[6] - bf0[9], range);
        bf1[10] = TransformMath.ClampValue(bf0[5] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[4] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[3] - bf0[12], range);
        bf1[13] = TransformMath.ClampValue(bf0[2] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(bf0[1] - bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[0] - bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = bf0[18];
        bf1[19] = bf0[19];
        bf1[20] = TransformMath.HalfBtf(-cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[21] = TransformMath.HalfBtf(-cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[22] = TransformMath.HalfBtf(-cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[23] = TransformMath.HalfBtf(-cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[24] = TransformMath.HalfBtf(cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[25] = TransformMath.HalfBtf(cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[26] = TransformMath.HalfBtf(cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[27] = TransformMath.HalfBtf(cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[28] = bf0[28];
        bf1[29] = bf0[29];
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[31], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[30], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[29], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[28], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[27], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[26], range);
        bf1[6] = TransformMath.ClampValue(bf0[6] + bf0[25], range);
        bf1[7] = TransformMath.ClampValue(bf0[7] + bf0[24], range);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[23], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[22], range);
        bf1[10] = TransformMath.ClampValue(bf0[10] + bf0[21], range);
        bf1[11] = TransformMath.ClampValue(bf0[11] + bf0[20], range);
        bf1[12] = TransformMath.ClampValue(bf0[12] + bf0[19], range);
        bf1[13] = TransformMath.ClampValue(bf0[13] + bf0[18], range);
        bf1[14] = TransformMath.ClampValue(bf0[14] + bf0[17], range);
        bf1[15] = TransformMath.ClampValue(bf0[15] + bf0[16], range);
        bf1[16] = TransformMath.ClampValue(bf0[15] - bf0[16], range);
        bf1[17] = TransformMath.ClampValue(bf0[14] - bf0[17], range);
        bf1[18] = TransformMath.ClampValue(bf0[13] - bf0[18], range);
        bf1[19] = TransformMath.ClampValue(bf0[12] - bf0[19], range);
        bf1[20] = TransformMath.ClampValue(bf0[11] - bf0[20], range);
        bf1[21] = TransformMath.ClampValue(bf0[10] - bf0[21], range);
        bf1[22] = TransformMath.ClampValue(bf0[9] - bf0[22], range);
        bf1[23] = TransformMath.ClampValue(bf0[8] - bf0[23], range);
        bf1[24] = TransformMath.ClampValue(bf0[7] - bf0[24], range);
        bf1[25] = TransformMath.ClampValue(bf0[6] - bf0[25], range);
        bf1[26] = TransformMath.ClampValue(bf0[5] - bf0[26], range);
        bf1[27] = TransformMath.ClampValue(bf0[4] - bf0[27], range);
        bf1[28] = TransformMath.ClampValue(bf0[3] - bf0[28], range);
        bf1[29] = TransformMath.ClampValue(bf0[2] - bf0[29], range);
        bf1[30] = TransformMath.ClampValue(bf0[1] - bf0[30], range);
        bf1[31] = TransformMath.ClampValue(bf0[0] - bf0[31], range);
    }

    // av1_iadst4.
    private static void Adst4(ReadOnlySpan<int> input, Span<int> output, int cosBit)
    {
        int bit = cosBit;
        ReadOnlySpan<int> sinpi = TransformMath.SinPi(bit);
        long s0,
            s1,
            s2,
            s3,
            s4,
            s5,
            s6,
            s7;
        long x0 = input[0];
        long x1 = input[1];
        long x2 = input[2];
        long x3 = input[3];
        if ((x0 | x1 | x2 | x3) == 0)
        {
            output[0] = output[1] = output[2] = output[3] = 0;
            return;
        }
        s0 = (sinpi[1] * x0);
        s1 = (sinpi[2] * x0);
        s2 = (sinpi[3] * x1);
        s3 = (sinpi[4] * x2);
        s4 = (sinpi[1] * x2);
        s5 = (sinpi[2] * x3);
        s6 = (sinpi[4] * x3);
        s7 = ((x0 - x2) + x3);
        s0 = (s0 + s3);
        s1 = (s1 - s4);
        s3 = (s2);
        s2 = (sinpi[3] * s7);
        s0 = (s0 + s5);
        s1 = (s1 - s6);
        x0 = (s0 + s3);
        x1 = (s1 + s3);
        x2 = (s2);
        x3 = (s0 + s1);
        x3 = (x3 - s3);
        output[0] = TransformMath.RoundShift(x0, bit);
        output[1] = TransformMath.RoundShift(x1, bit);
        output[2] = TransformMath.RoundShift(x2, bit);
        output[3] = TransformMath.RoundShift(x3, bit);
    }

    // av1_iadst8.
    private static void Adst8(ReadOnlySpan<int> input, Span<int> output, int cosBit, int range)
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<int> bf0,
            bf1;
        Span<int> step = stackalloc int[8];
        bf1 = output;
        bf1[0] = input[7];
        bf1[1] = input[0];
        bf1[2] = input[5];
        bf1[3] = input[2];
        bf1[4] = input[3];
        bf1[5] = input[4];
        bf1[6] = input[1];
        bf1[7] = input[6];
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.HalfBtf(cospi[4], bf0[0], cospi[60], bf0[1], cosBit);
        bf1[1] = TransformMath.HalfBtf(cospi[60], bf0[0], -cospi[4], bf0[1], cosBit);
        bf1[2] = TransformMath.HalfBtf(cospi[20], bf0[2], cospi[44], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[44], bf0[2], -cospi[20], bf0[3], cosBit);
        bf1[4] = TransformMath.HalfBtf(cospi[36], bf0[4], cospi[28], bf0[5], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[28], bf0[4], -cospi[36], bf0[5], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[52], bf0[6], cospi[12], bf0[7], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[12], bf0[6], -cospi[52], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[4], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[5], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[6], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[7], range);
        bf1[4] = TransformMath.ClampValue(bf0[0] - bf0[4], range);
        bf1[5] = TransformMath.ClampValue(bf0[1] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(bf0[2] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[3] - bf0[7], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = TransformMath.HalfBtf(cospi[16], bf0[4], cospi[48], bf0[5], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[48], bf0[4], -cospi[16], bf0[5], cosBit);
        bf1[6] = TransformMath.HalfBtf(-cospi[48], bf0[6], cospi[16], bf0[7], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[16], bf0[6], cospi[48], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[2], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[3], range);
        bf1[2] = TransformMath.ClampValue(bf0[0] - bf0[2], range);
        bf1[3] = TransformMath.ClampValue(bf0[1] - bf0[3], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[6], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[7], range);
        bf1[6] = TransformMath.ClampValue(bf0[4] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[5] - bf0[7], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = TransformMath.HalfBtf(cospi[32], bf0[2], cospi[32], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[32], bf0[2], -cospi[32], bf0[3], cosBit);
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = TransformMath.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[7], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[32], bf0[6], -cospi[32], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = -bf0[4];
        bf1[2] = bf0[6];
        bf1[3] = -bf0[2];
        bf1[4] = bf0[3];
        bf1[5] = -bf0[7];
        bf1[6] = bf0[5];
        bf1[7] = -bf0[1];
    }

    // av1_iadst16.
    private static void Adst16(ReadOnlySpan<int> input, Span<int> output, int cosBit, int range)
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<int> bf0,
            bf1;
        Span<int> step = stackalloc int[16];
        bf1 = output;
        bf1[0] = input[15];
        bf1[1] = input[0];
        bf1[2] = input[13];
        bf1[3] = input[2];
        bf1[4] = input[11];
        bf1[5] = input[4];
        bf1[6] = input[9];
        bf1[7] = input[6];
        bf1[8] = input[7];
        bf1[9] = input[8];
        bf1[10] = input[5];
        bf1[11] = input[10];
        bf1[12] = input[3];
        bf1[13] = input[12];
        bf1[14] = input[1];
        bf1[15] = input[14];
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.HalfBtf(cospi[2], bf0[0], cospi[62], bf0[1], cosBit);
        bf1[1] = TransformMath.HalfBtf(cospi[62], bf0[0], -cospi[2], bf0[1], cosBit);
        bf1[2] = TransformMath.HalfBtf(cospi[10], bf0[2], cospi[54], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[54], bf0[2], -cospi[10], bf0[3], cosBit);
        bf1[4] = TransformMath.HalfBtf(cospi[18], bf0[4], cospi[46], bf0[5], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[46], bf0[4], -cospi[18], bf0[5], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[26], bf0[6], cospi[38], bf0[7], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[38], bf0[6], -cospi[26], bf0[7], cosBit);
        bf1[8] = TransformMath.HalfBtf(cospi[34], bf0[8], cospi[30], bf0[9], cosBit);
        bf1[9] = TransformMath.HalfBtf(cospi[30], bf0[8], -cospi[34], bf0[9], cosBit);
        bf1[10] = TransformMath.HalfBtf(cospi[42], bf0[10], cospi[22], bf0[11], cosBit);
        bf1[11] = TransformMath.HalfBtf(cospi[22], bf0[10], -cospi[42], bf0[11], cosBit);
        bf1[12] = TransformMath.HalfBtf(cospi[50], bf0[12], cospi[14], bf0[13], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[14], bf0[12], -cospi[50], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(cospi[58], bf0[14], cospi[6], bf0[15], cosBit);
        bf1[15] = TransformMath.HalfBtf(cospi[6], bf0[14], -cospi[58], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[8], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[9], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[10], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[11], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[12], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[13], range);
        bf1[6] = TransformMath.ClampValue(bf0[6] + bf0[14], range);
        bf1[7] = TransformMath.ClampValue(bf0[7] + bf0[15], range);
        bf1[8] = TransformMath.ClampValue(bf0[0] - bf0[8], range);
        bf1[9] = TransformMath.ClampValue(bf0[1] - bf0[9], range);
        bf1[10] = TransformMath.ClampValue(bf0[2] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[3] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[4] - bf0[12], range);
        bf1[13] = TransformMath.ClampValue(bf0[5] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(bf0[6] - bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[7] - bf0[15], range);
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
        bf1[8] = TransformMath.HalfBtf(cospi[8], bf0[8], cospi[56], bf0[9], cosBit);
        bf1[9] = TransformMath.HalfBtf(cospi[56], bf0[8], -cospi[8], bf0[9], cosBit);
        bf1[10] = TransformMath.HalfBtf(cospi[40], bf0[10], cospi[24], bf0[11], cosBit);
        bf1[11] = TransformMath.HalfBtf(cospi[24], bf0[10], -cospi[40], bf0[11], cosBit);
        bf1[12] = TransformMath.HalfBtf(-cospi[56], bf0[12], cospi[8], bf0[13], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[8], bf0[12], cospi[56], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(-cospi[24], bf0[14], cospi[40], bf0[15], cosBit);
        bf1[15] = TransformMath.HalfBtf(cospi[40], bf0[14], cospi[24], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[4], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[5], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[6], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[7], range);
        bf1[4] = TransformMath.ClampValue(bf0[0] - bf0[4], range);
        bf1[5] = TransformMath.ClampValue(bf0[1] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(bf0[2] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[3] - bf0[7], range);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[12], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[13], range);
        bf1[10] = TransformMath.ClampValue(bf0[10] + bf0[14], range);
        bf1[11] = TransformMath.ClampValue(bf0[11] + bf0[15], range);
        bf1[12] = TransformMath.ClampValue(bf0[8] - bf0[12], range);
        bf1[13] = TransformMath.ClampValue(bf0[9] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(bf0[10] - bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[11] - bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = TransformMath.HalfBtf(cospi[16], bf0[4], cospi[48], bf0[5], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[48], bf0[4], -cospi[16], bf0[5], cosBit);
        bf1[6] = TransformMath.HalfBtf(-cospi[48], bf0[6], cospi[16], bf0[7], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[16], bf0[6], cospi[48], bf0[7], cosBit);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = bf0[10];
        bf1[11] = bf0[11];
        bf1[12] = TransformMath.HalfBtf(cospi[16], bf0[12], cospi[48], bf0[13], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[48], bf0[12], -cospi[16], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(-cospi[48], bf0[14], cospi[16], bf0[15], cosBit);
        bf1[15] = TransformMath.HalfBtf(cospi[16], bf0[14], cospi[48], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[2], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[3], range);
        bf1[2] = TransformMath.ClampValue(bf0[0] - bf0[2], range);
        bf1[3] = TransformMath.ClampValue(bf0[1] - bf0[3], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[6], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[7], range);
        bf1[6] = TransformMath.ClampValue(bf0[4] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[5] - bf0[7], range);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[10], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[11], range);
        bf1[10] = TransformMath.ClampValue(bf0[8] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[9] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[12] + bf0[14], range);
        bf1[13] = TransformMath.ClampValue(bf0[13] + bf0[15], range);
        bf1[14] = TransformMath.ClampValue(bf0[12] - bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[13] - bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = TransformMath.HalfBtf(cospi[32], bf0[2], cospi[32], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[32], bf0[2], -cospi[32], bf0[3], cosBit);
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = TransformMath.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[7], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[32], bf0[6], -cospi[32], bf0[7], cosBit);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = TransformMath.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[11], cosBit);
        bf1[11] = TransformMath.HalfBtf(cospi[32], bf0[10], -cospi[32], bf0[11], cosBit);
        bf1[12] = bf0[12];
        bf1[13] = bf0[13];
        bf1[14] = TransformMath.HalfBtf(cospi[32], bf0[14], cospi[32], bf0[15], cosBit);
        bf1[15] = TransformMath.HalfBtf(cospi[32], bf0[14], -cospi[32], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = -bf0[8];
        bf1[2] = bf0[12];
        bf1[3] = -bf0[4];
        bf1[4] = bf0[6];
        bf1[5] = -bf0[14];
        bf1[6] = bf0[10];
        bf1[7] = -bf0[2];
        bf1[8] = bf0[3];
        bf1[9] = -bf0[11];
        bf1[10] = bf0[15];
        bf1[11] = -bf0[7];
        bf1[12] = bf0[5];
        bf1[13] = -bf0[13];
        bf1[14] = bf0[9];
        bf1[15] = -bf0[1];
    }

    // av1_iidentity4_c.
    private static void Identity4(ReadOnlySpan<int> input, Span<int> output)
    {
        for (int i = 0; i < 4; ++i)
        {
            output[i] = TransformMath.RoundShift((long)TransformMath.NewSqrt2 * input[i], TransformMath.NewSqrt2Bits);
        }
    }

    // av1_iidentity8_c.
    private static void Identity8(ReadOnlySpan<int> input, Span<int> output)
    {
        for (int i = 0; i < 8; ++i)
            output[i] = (int)((long)input[i] * 2);
    }

    // av1_iidentity16_c.
    private static void Identity16(ReadOnlySpan<int> input, Span<int> output)
    {
        for (int i = 0; i < 16; ++i)
            output[i] = TransformMath.RoundShift((long)TransformMath.NewSqrt2 * 2 * input[i], TransformMath.NewSqrt2Bits);
    }

    // av1_iidentity32_c.
    private static void Identity32(ReadOnlySpan<int> input, Span<int> output)
    {
        for (int i = 0; i < 32; ++i)
            output[i] = (int)((long)input[i] * 4);
    }

    // av1_idct64.
    private static void Dct64(ReadOnlySpan<int> input, Span<int> output, int cosBit, int range)
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<int> bf0,
            bf1;
        Span<int> step = stackalloc int[64];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = input[32];
        bf1[2] = input[16];
        bf1[3] = input[48];
        bf1[4] = input[8];
        bf1[5] = input[40];
        bf1[6] = input[24];
        bf1[7] = input[56];
        bf1[8] = input[4];
        bf1[9] = input[36];
        bf1[10] = input[20];
        bf1[11] = input[52];
        bf1[12] = input[12];
        bf1[13] = input[44];
        bf1[14] = input[28];
        bf1[15] = input[60];
        bf1[16] = input[2];
        bf1[17] = input[34];
        bf1[18] = input[18];
        bf1[19] = input[50];
        bf1[20] = input[10];
        bf1[21] = input[42];
        bf1[22] = input[26];
        bf1[23] = input[58];
        bf1[24] = input[6];
        bf1[25] = input[38];
        bf1[26] = input[22];
        bf1[27] = input[54];
        bf1[28] = input[14];
        bf1[29] = input[46];
        bf1[30] = input[30];
        bf1[31] = input[62];
        bf1[32] = input[1];
        bf1[33] = input[33];
        bf1[34] = input[17];
        bf1[35] = input[49];
        bf1[36] = input[9];
        bf1[37] = input[41];
        bf1[38] = input[25];
        bf1[39] = input[57];
        bf1[40] = input[5];
        bf1[41] = input[37];
        bf1[42] = input[21];
        bf1[43] = input[53];
        bf1[44] = input[13];
        bf1[45] = input[45];
        bf1[46] = input[29];
        bf1[47] = input[61];
        bf1[48] = input[3];
        bf1[49] = input[35];
        bf1[50] = input[19];
        bf1[51] = input[51];
        bf1[52] = input[11];
        bf1[53] = input[43];
        bf1[54] = input[27];
        bf1[55] = input[59];
        bf1[56] = input[7];
        bf1[57] = input[39];
        bf1[58] = input[23];
        bf1[59] = input[55];
        bf1[60] = input[15];
        bf1[61] = input[47];
        bf1[62] = input[31];
        bf1[63] = input[63];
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
        bf1[32] = TransformMath.HalfBtf(cospi[63], bf0[32], -cospi[1], bf0[63], cosBit);
        bf1[33] = TransformMath.HalfBtf(cospi[31], bf0[33], -cospi[33], bf0[62], cosBit);
        bf1[34] = TransformMath.HalfBtf(cospi[47], bf0[34], -cospi[17], bf0[61], cosBit);
        bf1[35] = TransformMath.HalfBtf(cospi[15], bf0[35], -cospi[49], bf0[60], cosBit);
        bf1[36] = TransformMath.HalfBtf(cospi[55], bf0[36], -cospi[9], bf0[59], cosBit);
        bf1[37] = TransformMath.HalfBtf(cospi[23], bf0[37], -cospi[41], bf0[58], cosBit);
        bf1[38] = TransformMath.HalfBtf(cospi[39], bf0[38], -cospi[25], bf0[57], cosBit);
        bf1[39] = TransformMath.HalfBtf(cospi[7], bf0[39], -cospi[57], bf0[56], cosBit);
        bf1[40] = TransformMath.HalfBtf(cospi[59], bf0[40], -cospi[5], bf0[55], cosBit);
        bf1[41] = TransformMath.HalfBtf(cospi[27], bf0[41], -cospi[37], bf0[54], cosBit);
        bf1[42] = TransformMath.HalfBtf(cospi[43], bf0[42], -cospi[21], bf0[53], cosBit);
        bf1[43] = TransformMath.HalfBtf(cospi[11], bf0[43], -cospi[53], bf0[52], cosBit);
        bf1[44] = TransformMath.HalfBtf(cospi[51], bf0[44], -cospi[13], bf0[51], cosBit);
        bf1[45] = TransformMath.HalfBtf(cospi[19], bf0[45], -cospi[45], bf0[50], cosBit);
        bf1[46] = TransformMath.HalfBtf(cospi[35], bf0[46], -cospi[29], bf0[49], cosBit);
        bf1[47] = TransformMath.HalfBtf(cospi[3], bf0[47], -cospi[61], bf0[48], cosBit);
        bf1[48] = TransformMath.HalfBtf(cospi[61], bf0[47], cospi[3], bf0[48], cosBit);
        bf1[49] = TransformMath.HalfBtf(cospi[29], bf0[46], cospi[35], bf0[49], cosBit);
        bf1[50] = TransformMath.HalfBtf(cospi[45], bf0[45], cospi[19], bf0[50], cosBit);
        bf1[51] = TransformMath.HalfBtf(cospi[13], bf0[44], cospi[51], bf0[51], cosBit);
        bf1[52] = TransformMath.HalfBtf(cospi[53], bf0[43], cospi[11], bf0[52], cosBit);
        bf1[53] = TransformMath.HalfBtf(cospi[21], bf0[42], cospi[43], bf0[53], cosBit);
        bf1[54] = TransformMath.HalfBtf(cospi[37], bf0[41], cospi[27], bf0[54], cosBit);
        bf1[55] = TransformMath.HalfBtf(cospi[5], bf0[40], cospi[59], bf0[55], cosBit);
        bf1[56] = TransformMath.HalfBtf(cospi[57], bf0[39], cospi[7], bf0[56], cosBit);
        bf1[57] = TransformMath.HalfBtf(cospi[25], bf0[38], cospi[39], bf0[57], cosBit);
        bf1[58] = TransformMath.HalfBtf(cospi[41], bf0[37], cospi[23], bf0[58], cosBit);
        bf1[59] = TransformMath.HalfBtf(cospi[9], bf0[36], cospi[55], bf0[59], cosBit);
        bf1[60] = TransformMath.HalfBtf(cospi[49], bf0[35], cospi[15], bf0[60], cosBit);
        bf1[61] = TransformMath.HalfBtf(cospi[17], bf0[34], cospi[47], bf0[61], cosBit);
        bf1[62] = TransformMath.HalfBtf(cospi[33], bf0[33], cospi[31], bf0[62], cosBit);
        bf1[63] = TransformMath.HalfBtf(cospi[1], bf0[32], cospi[63], bf0[63], cosBit);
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
        bf1[16] = TransformMath.HalfBtf(cospi[62], bf0[16], -cospi[2], bf0[31], cosBit);
        bf1[17] = TransformMath.HalfBtf(cospi[30], bf0[17], -cospi[34], bf0[30], cosBit);
        bf1[18] = TransformMath.HalfBtf(cospi[46], bf0[18], -cospi[18], bf0[29], cosBit);
        bf1[19] = TransformMath.HalfBtf(cospi[14], bf0[19], -cospi[50], bf0[28], cosBit);
        bf1[20] = TransformMath.HalfBtf(cospi[54], bf0[20], -cospi[10], bf0[27], cosBit);
        bf1[21] = TransformMath.HalfBtf(cospi[22], bf0[21], -cospi[42], bf0[26], cosBit);
        bf1[22] = TransformMath.HalfBtf(cospi[38], bf0[22], -cospi[26], bf0[25], cosBit);
        bf1[23] = TransformMath.HalfBtf(cospi[6], bf0[23], -cospi[58], bf0[24], cosBit);
        bf1[24] = TransformMath.HalfBtf(cospi[58], bf0[23], cospi[6], bf0[24], cosBit);
        bf1[25] = TransformMath.HalfBtf(cospi[26], bf0[22], cospi[38], bf0[25], cosBit);
        bf1[26] = TransformMath.HalfBtf(cospi[42], bf0[21], cospi[22], bf0[26], cosBit);
        bf1[27] = TransformMath.HalfBtf(cospi[10], bf0[20], cospi[54], bf0[27], cosBit);
        bf1[28] = TransformMath.HalfBtf(cospi[50], bf0[19], cospi[14], bf0[28], cosBit);
        bf1[29] = TransformMath.HalfBtf(cospi[18], bf0[18], cospi[46], bf0[29], cosBit);
        bf1[30] = TransformMath.HalfBtf(cospi[34], bf0[17], cospi[30], bf0[30], cosBit);
        bf1[31] = TransformMath.HalfBtf(cospi[2], bf0[16], cospi[62], bf0[31], cosBit);
        bf1[32] = TransformMath.ClampValue(bf0[32] + bf0[33], range);
        bf1[33] = TransformMath.ClampValue(bf0[32] - bf0[33], range);
        bf1[34] = TransformMath.ClampValue(-bf0[34] + bf0[35], range);
        bf1[35] = TransformMath.ClampValue(bf0[34] + bf0[35], range);
        bf1[36] = TransformMath.ClampValue(bf0[36] + bf0[37], range);
        bf1[37] = TransformMath.ClampValue(bf0[36] - bf0[37], range);
        bf1[38] = TransformMath.ClampValue(-bf0[38] + bf0[39], range);
        bf1[39] = TransformMath.ClampValue(bf0[38] + bf0[39], range);
        bf1[40] = TransformMath.ClampValue(bf0[40] + bf0[41], range);
        bf1[41] = TransformMath.ClampValue(bf0[40] - bf0[41], range);
        bf1[42] = TransformMath.ClampValue(-bf0[42] + bf0[43], range);
        bf1[43] = TransformMath.ClampValue(bf0[42] + bf0[43], range);
        bf1[44] = TransformMath.ClampValue(bf0[44] + bf0[45], range);
        bf1[45] = TransformMath.ClampValue(bf0[44] - bf0[45], range);
        bf1[46] = TransformMath.ClampValue(-bf0[46] + bf0[47], range);
        bf1[47] = TransformMath.ClampValue(bf0[46] + bf0[47], range);
        bf1[48] = TransformMath.ClampValue(bf0[48] + bf0[49], range);
        bf1[49] = TransformMath.ClampValue(bf0[48] - bf0[49], range);
        bf1[50] = TransformMath.ClampValue(-bf0[50] + bf0[51], range);
        bf1[51] = TransformMath.ClampValue(bf0[50] + bf0[51], range);
        bf1[52] = TransformMath.ClampValue(bf0[52] + bf0[53], range);
        bf1[53] = TransformMath.ClampValue(bf0[52] - bf0[53], range);
        bf1[54] = TransformMath.ClampValue(-bf0[54] + bf0[55], range);
        bf1[55] = TransformMath.ClampValue(bf0[54] + bf0[55], range);
        bf1[56] = TransformMath.ClampValue(bf0[56] + bf0[57], range);
        bf1[57] = TransformMath.ClampValue(bf0[56] - bf0[57], range);
        bf1[58] = TransformMath.ClampValue(-bf0[58] + bf0[59], range);
        bf1[59] = TransformMath.ClampValue(bf0[58] + bf0[59], range);
        bf1[60] = TransformMath.ClampValue(bf0[60] + bf0[61], range);
        bf1[61] = TransformMath.ClampValue(bf0[60] - bf0[61], range);
        bf1[62] = TransformMath.ClampValue(-bf0[62] + bf0[63], range);
        bf1[63] = TransformMath.ClampValue(bf0[62] + bf0[63], range);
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
        bf1[8] = TransformMath.HalfBtf(cospi[60], bf0[8], -cospi[4], bf0[15], cosBit);
        bf1[9] = TransformMath.HalfBtf(cospi[28], bf0[9], -cospi[36], bf0[14], cosBit);
        bf1[10] = TransformMath.HalfBtf(cospi[44], bf0[10], -cospi[20], bf0[13], cosBit);
        bf1[11] = TransformMath.HalfBtf(cospi[12], bf0[11], -cospi[52], bf0[12], cosBit);
        bf1[12] = TransformMath.HalfBtf(cospi[52], bf0[11], cospi[12], bf0[12], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[20], bf0[10], cospi[44], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(cospi[36], bf0[9], cospi[28], bf0[14], cosBit);
        bf1[15] = TransformMath.HalfBtf(cospi[4], bf0[8], cospi[60], bf0[15], cosBit);
        bf1[16] = TransformMath.ClampValue(bf0[16] + bf0[17], range);
        bf1[17] = TransformMath.ClampValue(bf0[16] - bf0[17], range);
        bf1[18] = TransformMath.ClampValue(-bf0[18] + bf0[19], range);
        bf1[19] = TransformMath.ClampValue(bf0[18] + bf0[19], range);
        bf1[20] = TransformMath.ClampValue(bf0[20] + bf0[21], range);
        bf1[21] = TransformMath.ClampValue(bf0[20] - bf0[21], range);
        bf1[22] = TransformMath.ClampValue(-bf0[22] + bf0[23], range);
        bf1[23] = TransformMath.ClampValue(bf0[22] + bf0[23], range);
        bf1[24] = TransformMath.ClampValue(bf0[24] + bf0[25], range);
        bf1[25] = TransformMath.ClampValue(bf0[24] - bf0[25], range);
        bf1[26] = TransformMath.ClampValue(-bf0[26] + bf0[27], range);
        bf1[27] = TransformMath.ClampValue(bf0[26] + bf0[27], range);
        bf1[28] = TransformMath.ClampValue(bf0[28] + bf0[29], range);
        bf1[29] = TransformMath.ClampValue(bf0[28] - bf0[29], range);
        bf1[30] = TransformMath.ClampValue(-bf0[30] + bf0[31], range);
        bf1[31] = TransformMath.ClampValue(bf0[30] + bf0[31], range);
        bf1[32] = bf0[32];
        bf1[33] = TransformMath.HalfBtf(-cospi[4], bf0[33], cospi[60], bf0[62], cosBit);
        bf1[34] = TransformMath.HalfBtf(-cospi[60], bf0[34], -cospi[4], bf0[61], cosBit);
        bf1[35] = bf0[35];
        bf1[36] = bf0[36];
        bf1[37] = TransformMath.HalfBtf(-cospi[36], bf0[37], cospi[28], bf0[58], cosBit);
        bf1[38] = TransformMath.HalfBtf(-cospi[28], bf0[38], -cospi[36], bf0[57], cosBit);
        bf1[39] = bf0[39];
        bf1[40] = bf0[40];
        bf1[41] = TransformMath.HalfBtf(-cospi[20], bf0[41], cospi[44], bf0[54], cosBit);
        bf1[42] = TransformMath.HalfBtf(-cospi[44], bf0[42], -cospi[20], bf0[53], cosBit);
        bf1[43] = bf0[43];
        bf1[44] = bf0[44];
        bf1[45] = TransformMath.HalfBtf(-cospi[52], bf0[45], cospi[12], bf0[50], cosBit);
        bf1[46] = TransformMath.HalfBtf(-cospi[12], bf0[46], -cospi[52], bf0[49], cosBit);
        bf1[47] = bf0[47];
        bf1[48] = bf0[48];
        bf1[49] = TransformMath.HalfBtf(-cospi[52], bf0[46], cospi[12], bf0[49], cosBit);
        bf1[50] = TransformMath.HalfBtf(cospi[12], bf0[45], cospi[52], bf0[50], cosBit);
        bf1[51] = bf0[51];
        bf1[52] = bf0[52];
        bf1[53] = TransformMath.HalfBtf(-cospi[20], bf0[42], cospi[44], bf0[53], cosBit);
        bf1[54] = TransformMath.HalfBtf(cospi[44], bf0[41], cospi[20], bf0[54], cosBit);
        bf1[55] = bf0[55];
        bf1[56] = bf0[56];
        bf1[57] = TransformMath.HalfBtf(-cospi[36], bf0[38], cospi[28], bf0[57], cosBit);
        bf1[58] = TransformMath.HalfBtf(cospi[28], bf0[37], cospi[36], bf0[58], cosBit);
        bf1[59] = bf0[59];
        bf1[60] = bf0[60];
        bf1[61] = TransformMath.HalfBtf(-cospi[4], bf0[34], cospi[60], bf0[61], cosBit);
        bf1[62] = TransformMath.HalfBtf(cospi[60], bf0[33], cospi[4], bf0[62], cosBit);
        bf1[63] = bf0[63];
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = TransformMath.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = TransformMath.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = TransformMath.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[9], range);
        bf1[9] = TransformMath.ClampValue(bf0[8] - bf0[9], range);
        bf1[10] = TransformMath.ClampValue(-bf0[10] + bf0[11], range);
        bf1[11] = TransformMath.ClampValue(bf0[10] + bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[12] + bf0[13], range);
        bf1[13] = TransformMath.ClampValue(bf0[12] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(-bf0[14] + bf0[15], range);
        bf1[15] = TransformMath.ClampValue(bf0[14] + bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = TransformMath.HalfBtf(-cospi[8], bf0[17], cospi[56], bf0[30], cosBit);
        bf1[18] = TransformMath.HalfBtf(-cospi[56], bf0[18], -cospi[8], bf0[29], cosBit);
        bf1[19] = bf0[19];
        bf1[20] = bf0[20];
        bf1[21] = TransformMath.HalfBtf(-cospi[40], bf0[21], cospi[24], bf0[26], cosBit);
        bf1[22] = TransformMath.HalfBtf(-cospi[24], bf0[22], -cospi[40], bf0[25], cosBit);
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = TransformMath.HalfBtf(-cospi[40], bf0[22], cospi[24], bf0[25], cosBit);
        bf1[26] = TransformMath.HalfBtf(cospi[24], bf0[21], cospi[40], bf0[26], cosBit);
        bf1[27] = bf0[27];
        bf1[28] = bf0[28];
        bf1[29] = TransformMath.HalfBtf(-cospi[8], bf0[18], cospi[56], bf0[29], cosBit);
        bf1[30] = TransformMath.HalfBtf(cospi[56], bf0[17], cospi[8], bf0[30], cosBit);
        bf1[31] = bf0[31];
        bf1[32] = TransformMath.ClampValue(bf0[32] + bf0[35], range);
        bf1[33] = TransformMath.ClampValue(bf0[33] + bf0[34], range);
        bf1[34] = TransformMath.ClampValue(bf0[33] - bf0[34], range);
        bf1[35] = TransformMath.ClampValue(bf0[32] - bf0[35], range);
        bf1[36] = TransformMath.ClampValue(-bf0[36] + bf0[39], range);
        bf1[37] = TransformMath.ClampValue(-bf0[37] + bf0[38], range);
        bf1[38] = TransformMath.ClampValue(bf0[37] + bf0[38], range);
        bf1[39] = TransformMath.ClampValue(bf0[36] + bf0[39], range);
        bf1[40] = TransformMath.ClampValue(bf0[40] + bf0[43], range);
        bf1[41] = TransformMath.ClampValue(bf0[41] + bf0[42], range);
        bf1[42] = TransformMath.ClampValue(bf0[41] - bf0[42], range);
        bf1[43] = TransformMath.ClampValue(bf0[40] - bf0[43], range);
        bf1[44] = TransformMath.ClampValue(-bf0[44] + bf0[47], range);
        bf1[45] = TransformMath.ClampValue(-bf0[45] + bf0[46], range);
        bf1[46] = TransformMath.ClampValue(bf0[45] + bf0[46], range);
        bf1[47] = TransformMath.ClampValue(bf0[44] + bf0[47], range);
        bf1[48] = TransformMath.ClampValue(bf0[48] + bf0[51], range);
        bf1[49] = TransformMath.ClampValue(bf0[49] + bf0[50], range);
        bf1[50] = TransformMath.ClampValue(bf0[49] - bf0[50], range);
        bf1[51] = TransformMath.ClampValue(bf0[48] - bf0[51], range);
        bf1[52] = TransformMath.ClampValue(-bf0[52] + bf0[55], range);
        bf1[53] = TransformMath.ClampValue(-bf0[53] + bf0[54], range);
        bf1[54] = TransformMath.ClampValue(bf0[53] + bf0[54], range);
        bf1[55] = TransformMath.ClampValue(bf0[52] + bf0[55], range);
        bf1[56] = TransformMath.ClampValue(bf0[56] + bf0[59], range);
        bf1[57] = TransformMath.ClampValue(bf0[57] + bf0[58], range);
        bf1[58] = TransformMath.ClampValue(bf0[57] - bf0[58], range);
        bf1[59] = TransformMath.ClampValue(bf0[56] - bf0[59], range);
        bf1[60] = TransformMath.ClampValue(-bf0[60] + bf0[63], range);
        bf1[61] = TransformMath.ClampValue(-bf0[61] + bf0[62], range);
        bf1[62] = TransformMath.ClampValue(bf0[61] + bf0[62], range);
        bf1[63] = TransformMath.ClampValue(bf0[60] + bf0[63], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = TransformMath.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = TransformMath.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = TransformMath.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[5], range);
        bf1[5] = TransformMath.ClampValue(bf0[4] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(-bf0[6] + bf0[7], range);
        bf1[7] = TransformMath.ClampValue(bf0[6] + bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = TransformMath.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = TransformMath.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = TransformMath.HalfBtf(-cospi[16], bf0[10], cospi[48], bf0[13], cosBit);
        bf1[14] = TransformMath.HalfBtf(cospi[48], bf0[9], cospi[16], bf0[14], cosBit);
        bf1[15] = bf0[15];
        bf1[16] = TransformMath.ClampValue(bf0[16] + bf0[19], range);
        bf1[17] = TransformMath.ClampValue(bf0[17] + bf0[18], range);
        bf1[18] = TransformMath.ClampValue(bf0[17] - bf0[18], range);
        bf1[19] = TransformMath.ClampValue(bf0[16] - bf0[19], range);
        bf1[20] = TransformMath.ClampValue(-bf0[20] + bf0[23], range);
        bf1[21] = TransformMath.ClampValue(-bf0[21] + bf0[22], range);
        bf1[22] = TransformMath.ClampValue(bf0[21] + bf0[22], range);
        bf1[23] = TransformMath.ClampValue(bf0[20] + bf0[23], range);
        bf1[24] = TransformMath.ClampValue(bf0[24] + bf0[27], range);
        bf1[25] = TransformMath.ClampValue(bf0[25] + bf0[26], range);
        bf1[26] = TransformMath.ClampValue(bf0[25] - bf0[26], range);
        bf1[27] = TransformMath.ClampValue(bf0[24] - bf0[27], range);
        bf1[28] = TransformMath.ClampValue(-bf0[28] + bf0[31], range);
        bf1[29] = TransformMath.ClampValue(-bf0[29] + bf0[30], range);
        bf1[30] = TransformMath.ClampValue(bf0[29] + bf0[30], range);
        bf1[31] = TransformMath.ClampValue(bf0[28] + bf0[31], range);
        bf1[32] = bf0[32];
        bf1[33] = bf0[33];
        bf1[34] = TransformMath.HalfBtf(-cospi[8], bf0[34], cospi[56], bf0[61], cosBit);
        bf1[35] = TransformMath.HalfBtf(-cospi[8], bf0[35], cospi[56], bf0[60], cosBit);
        bf1[36] = TransformMath.HalfBtf(-cospi[56], bf0[36], -cospi[8], bf0[59], cosBit);
        bf1[37] = TransformMath.HalfBtf(-cospi[56], bf0[37], -cospi[8], bf0[58], cosBit);
        bf1[38] = bf0[38];
        bf1[39] = bf0[39];
        bf1[40] = bf0[40];
        bf1[41] = bf0[41];
        bf1[42] = TransformMath.HalfBtf(-cospi[40], bf0[42], cospi[24], bf0[53], cosBit);
        bf1[43] = TransformMath.HalfBtf(-cospi[40], bf0[43], cospi[24], bf0[52], cosBit);
        bf1[44] = TransformMath.HalfBtf(-cospi[24], bf0[44], -cospi[40], bf0[51], cosBit);
        bf1[45] = TransformMath.HalfBtf(-cospi[24], bf0[45], -cospi[40], bf0[50], cosBit);
        bf1[46] = bf0[46];
        bf1[47] = bf0[47];
        bf1[48] = bf0[48];
        bf1[49] = bf0[49];
        bf1[50] = TransformMath.HalfBtf(-cospi[40], bf0[45], cospi[24], bf0[50], cosBit);
        bf1[51] = TransformMath.HalfBtf(-cospi[40], bf0[44], cospi[24], bf0[51], cosBit);
        bf1[52] = TransformMath.HalfBtf(cospi[24], bf0[43], cospi[40], bf0[52], cosBit);
        bf1[53] = TransformMath.HalfBtf(cospi[24], bf0[42], cospi[40], bf0[53], cosBit);
        bf1[54] = bf0[54];
        bf1[55] = bf0[55];
        bf1[56] = bf0[56];
        bf1[57] = bf0[57];
        bf1[58] = TransformMath.HalfBtf(-cospi[8], bf0[37], cospi[56], bf0[58], cosBit);
        bf1[59] = TransformMath.HalfBtf(-cospi[8], bf0[36], cospi[56], bf0[59], cosBit);
        bf1[60] = TransformMath.HalfBtf(cospi[56], bf0[35], cospi[8], bf0[60], cosBit);
        bf1[61] = TransformMath.HalfBtf(cospi[56], bf0[34], cospi[8], bf0[61], cosBit);
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[3], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[2], range);
        bf1[2] = TransformMath.ClampValue(bf0[1] - bf0[2], range);
        bf1[3] = TransformMath.ClampValue(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = TransformMath.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = TransformMath.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[11], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[10], range);
        bf1[10] = TransformMath.ClampValue(bf0[9] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[8] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(-bf0[12] + bf0[15], range);
        bf1[13] = TransformMath.ClampValue(-bf0[13] + bf0[14], range);
        bf1[14] = TransformMath.ClampValue(bf0[13] + bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[12] + bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = TransformMath.HalfBtf(-cospi[16], bf0[18], cospi[48], bf0[29], cosBit);
        bf1[19] = TransformMath.HalfBtf(-cospi[16], bf0[19], cospi[48], bf0[28], cosBit);
        bf1[20] = TransformMath.HalfBtf(-cospi[48], bf0[20], -cospi[16], bf0[27], cosBit);
        bf1[21] = TransformMath.HalfBtf(-cospi[48], bf0[21], -cospi[16], bf0[26], cosBit);
        bf1[22] = bf0[22];
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = bf0[25];
        bf1[26] = TransformMath.HalfBtf(-cospi[16], bf0[21], cospi[48], bf0[26], cosBit);
        bf1[27] = TransformMath.HalfBtf(-cospi[16], bf0[20], cospi[48], bf0[27], cosBit);
        bf1[28] = TransformMath.HalfBtf(cospi[48], bf0[19], cospi[16], bf0[28], cosBit);
        bf1[29] = TransformMath.HalfBtf(cospi[48], bf0[18], cospi[16], bf0[29], cosBit);
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf1[32] = TransformMath.ClampValue(bf0[32] + bf0[39], range);
        bf1[33] = TransformMath.ClampValue(bf0[33] + bf0[38], range);
        bf1[34] = TransformMath.ClampValue(bf0[34] + bf0[37], range);
        bf1[35] = TransformMath.ClampValue(bf0[35] + bf0[36], range);
        bf1[36] = TransformMath.ClampValue(bf0[35] - bf0[36], range);
        bf1[37] = TransformMath.ClampValue(bf0[34] - bf0[37], range);
        bf1[38] = TransformMath.ClampValue(bf0[33] - bf0[38], range);
        bf1[39] = TransformMath.ClampValue(bf0[32] - bf0[39], range);
        bf1[40] = TransformMath.ClampValue(-bf0[40] + bf0[47], range);
        bf1[41] = TransformMath.ClampValue(-bf0[41] + bf0[46], range);
        bf1[42] = TransformMath.ClampValue(-bf0[42] + bf0[45], range);
        bf1[43] = TransformMath.ClampValue(-bf0[43] + bf0[44], range);
        bf1[44] = TransformMath.ClampValue(bf0[43] + bf0[44], range);
        bf1[45] = TransformMath.ClampValue(bf0[42] + bf0[45], range);
        bf1[46] = TransformMath.ClampValue(bf0[41] + bf0[46], range);
        bf1[47] = TransformMath.ClampValue(bf0[40] + bf0[47], range);
        bf1[48] = TransformMath.ClampValue(bf0[48] + bf0[55], range);
        bf1[49] = TransformMath.ClampValue(bf0[49] + bf0[54], range);
        bf1[50] = TransformMath.ClampValue(bf0[50] + bf0[53], range);
        bf1[51] = TransformMath.ClampValue(bf0[51] + bf0[52], range);
        bf1[52] = TransformMath.ClampValue(bf0[51] - bf0[52], range);
        bf1[53] = TransformMath.ClampValue(bf0[50] - bf0[53], range);
        bf1[54] = TransformMath.ClampValue(bf0[49] - bf0[54], range);
        bf1[55] = TransformMath.ClampValue(bf0[48] - bf0[55], range);
        bf1[56] = TransformMath.ClampValue(-bf0[56] + bf0[63], range);
        bf1[57] = TransformMath.ClampValue(-bf0[57] + bf0[62], range);
        bf1[58] = TransformMath.ClampValue(-bf0[58] + bf0[61], range);
        bf1[59] = TransformMath.ClampValue(-bf0[59] + bf0[60], range);
        bf1[60] = TransformMath.ClampValue(bf0[59] + bf0[60], range);
        bf1[61] = TransformMath.ClampValue(bf0[58] + bf0[61], range);
        bf1[62] = TransformMath.ClampValue(bf0[57] + bf0[62], range);
        bf1[63] = TransformMath.ClampValue(bf0[56] + bf0[63], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[7], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[6], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[5], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[4], range);
        bf1[4] = TransformMath.ClampValue(bf0[3] - bf0[4], range);
        bf1[5] = TransformMath.ClampValue(bf0[2] - bf0[5], range);
        bf1[6] = TransformMath.ClampValue(bf0[1] - bf0[6], range);
        bf1[7] = TransformMath.ClampValue(bf0[0] - bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = TransformMath.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = TransformMath.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = TransformMath.HalfBtf(cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[13] = TransformMath.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = TransformMath.ClampValue(bf0[16] + bf0[23], range);
        bf1[17] = TransformMath.ClampValue(bf0[17] + bf0[22], range);
        bf1[18] = TransformMath.ClampValue(bf0[18] + bf0[21], range);
        bf1[19] = TransformMath.ClampValue(bf0[19] + bf0[20], range);
        bf1[20] = TransformMath.ClampValue(bf0[19] - bf0[20], range);
        bf1[21] = TransformMath.ClampValue(bf0[18] - bf0[21], range);
        bf1[22] = TransformMath.ClampValue(bf0[17] - bf0[22], range);
        bf1[23] = TransformMath.ClampValue(bf0[16] - bf0[23], range);
        bf1[24] = TransformMath.ClampValue(-bf0[24] + bf0[31], range);
        bf1[25] = TransformMath.ClampValue(-bf0[25] + bf0[30], range);
        bf1[26] = TransformMath.ClampValue(-bf0[26] + bf0[29], range);
        bf1[27] = TransformMath.ClampValue(-bf0[27] + bf0[28], range);
        bf1[28] = TransformMath.ClampValue(bf0[27] + bf0[28], range);
        bf1[29] = TransformMath.ClampValue(bf0[26] + bf0[29], range);
        bf1[30] = TransformMath.ClampValue(bf0[25] + bf0[30], range);
        bf1[31] = TransformMath.ClampValue(bf0[24] + bf0[31], range);
        bf1[32] = bf0[32];
        bf1[33] = bf0[33];
        bf1[34] = bf0[34];
        bf1[35] = bf0[35];
        bf1[36] = TransformMath.HalfBtf(-cospi[16], bf0[36], cospi[48], bf0[59], cosBit);
        bf1[37] = TransformMath.HalfBtf(-cospi[16], bf0[37], cospi[48], bf0[58], cosBit);
        bf1[38] = TransformMath.HalfBtf(-cospi[16], bf0[38], cospi[48], bf0[57], cosBit);
        bf1[39] = TransformMath.HalfBtf(-cospi[16], bf0[39], cospi[48], bf0[56], cosBit);
        bf1[40] = TransformMath.HalfBtf(-cospi[48], bf0[40], -cospi[16], bf0[55], cosBit);
        bf1[41] = TransformMath.HalfBtf(-cospi[48], bf0[41], -cospi[16], bf0[54], cosBit);
        bf1[42] = TransformMath.HalfBtf(-cospi[48], bf0[42], -cospi[16], bf0[53], cosBit);
        bf1[43] = TransformMath.HalfBtf(-cospi[48], bf0[43], -cospi[16], bf0[52], cosBit);
        bf1[44] = bf0[44];
        bf1[45] = bf0[45];
        bf1[46] = bf0[46];
        bf1[47] = bf0[47];
        bf1[48] = bf0[48];
        bf1[49] = bf0[49];
        bf1[50] = bf0[50];
        bf1[51] = bf0[51];
        bf1[52] = TransformMath.HalfBtf(-cospi[16], bf0[43], cospi[48], bf0[52], cosBit);
        bf1[53] = TransformMath.HalfBtf(-cospi[16], bf0[42], cospi[48], bf0[53], cosBit);
        bf1[54] = TransformMath.HalfBtf(-cospi[16], bf0[41], cospi[48], bf0[54], cosBit);
        bf1[55] = TransformMath.HalfBtf(-cospi[16], bf0[40], cospi[48], bf0[55], cosBit);
        bf1[56] = TransformMath.HalfBtf(cospi[48], bf0[39], cospi[16], bf0[56], cosBit);
        bf1[57] = TransformMath.HalfBtf(cospi[48], bf0[38], cospi[16], bf0[57], cosBit);
        bf1[58] = TransformMath.HalfBtf(cospi[48], bf0[37], cospi[16], bf0[58], cosBit);
        bf1[59] = TransformMath.HalfBtf(cospi[48], bf0[36], cospi[16], bf0[59], cosBit);
        bf1[60] = bf0[60];
        bf1[61] = bf0[61];
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[15], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[14], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[13], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[12], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[11], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[10], range);
        bf1[6] = TransformMath.ClampValue(bf0[6] + bf0[9], range);
        bf1[7] = TransformMath.ClampValue(bf0[7] + bf0[8], range);
        bf1[8] = TransformMath.ClampValue(bf0[7] - bf0[8], range);
        bf1[9] = TransformMath.ClampValue(bf0[6] - bf0[9], range);
        bf1[10] = TransformMath.ClampValue(bf0[5] - bf0[10], range);
        bf1[11] = TransformMath.ClampValue(bf0[4] - bf0[11], range);
        bf1[12] = TransformMath.ClampValue(bf0[3] - bf0[12], range);
        bf1[13] = TransformMath.ClampValue(bf0[2] - bf0[13], range);
        bf1[14] = TransformMath.ClampValue(bf0[1] - bf0[14], range);
        bf1[15] = TransformMath.ClampValue(bf0[0] - bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = bf0[18];
        bf1[19] = bf0[19];
        bf1[20] = TransformMath.HalfBtf(-cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[21] = TransformMath.HalfBtf(-cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[22] = TransformMath.HalfBtf(-cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[23] = TransformMath.HalfBtf(-cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[24] = TransformMath.HalfBtf(cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[25] = TransformMath.HalfBtf(cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[26] = TransformMath.HalfBtf(cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[27] = TransformMath.HalfBtf(cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[28] = bf0[28];
        bf1[29] = bf0[29];
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf1[32] = TransformMath.ClampValue(bf0[32] + bf0[47], range);
        bf1[33] = TransformMath.ClampValue(bf0[33] + bf0[46], range);
        bf1[34] = TransformMath.ClampValue(bf0[34] + bf0[45], range);
        bf1[35] = TransformMath.ClampValue(bf0[35] + bf0[44], range);
        bf1[36] = TransformMath.ClampValue(bf0[36] + bf0[43], range);
        bf1[37] = TransformMath.ClampValue(bf0[37] + bf0[42], range);
        bf1[38] = TransformMath.ClampValue(bf0[38] + bf0[41], range);
        bf1[39] = TransformMath.ClampValue(bf0[39] + bf0[40], range);
        bf1[40] = TransformMath.ClampValue(bf0[39] - bf0[40], range);
        bf1[41] = TransformMath.ClampValue(bf0[38] - bf0[41], range);
        bf1[42] = TransformMath.ClampValue(bf0[37] - bf0[42], range);
        bf1[43] = TransformMath.ClampValue(bf0[36] - bf0[43], range);
        bf1[44] = TransformMath.ClampValue(bf0[35] - bf0[44], range);
        bf1[45] = TransformMath.ClampValue(bf0[34] - bf0[45], range);
        bf1[46] = TransformMath.ClampValue(bf0[33] - bf0[46], range);
        bf1[47] = TransformMath.ClampValue(bf0[32] - bf0[47], range);
        bf1[48] = TransformMath.ClampValue(-bf0[48] + bf0[63], range);
        bf1[49] = TransformMath.ClampValue(-bf0[49] + bf0[62], range);
        bf1[50] = TransformMath.ClampValue(-bf0[50] + bf0[61], range);
        bf1[51] = TransformMath.ClampValue(-bf0[51] + bf0[60], range);
        bf1[52] = TransformMath.ClampValue(-bf0[52] + bf0[59], range);
        bf1[53] = TransformMath.ClampValue(-bf0[53] + bf0[58], range);
        bf1[54] = TransformMath.ClampValue(-bf0[54] + bf0[57], range);
        bf1[55] = TransformMath.ClampValue(-bf0[55] + bf0[56], range);
        bf1[56] = TransformMath.ClampValue(bf0[55] + bf0[56], range);
        bf1[57] = TransformMath.ClampValue(bf0[54] + bf0[57], range);
        bf1[58] = TransformMath.ClampValue(bf0[53] + bf0[58], range);
        bf1[59] = TransformMath.ClampValue(bf0[52] + bf0[59], range);
        bf1[60] = TransformMath.ClampValue(bf0[51] + bf0[60], range);
        bf1[61] = TransformMath.ClampValue(bf0[50] + bf0[61], range);
        bf1[62] = TransformMath.ClampValue(bf0[49] + bf0[62], range);
        bf1[63] = TransformMath.ClampValue(bf0[48] + bf0[63], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[31], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[30], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[29], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[28], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[27], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[26], range);
        bf1[6] = TransformMath.ClampValue(bf0[6] + bf0[25], range);
        bf1[7] = TransformMath.ClampValue(bf0[7] + bf0[24], range);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[23], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[22], range);
        bf1[10] = TransformMath.ClampValue(bf0[10] + bf0[21], range);
        bf1[11] = TransformMath.ClampValue(bf0[11] + bf0[20], range);
        bf1[12] = TransformMath.ClampValue(bf0[12] + bf0[19], range);
        bf1[13] = TransformMath.ClampValue(bf0[13] + bf0[18], range);
        bf1[14] = TransformMath.ClampValue(bf0[14] + bf0[17], range);
        bf1[15] = TransformMath.ClampValue(bf0[15] + bf0[16], range);
        bf1[16] = TransformMath.ClampValue(bf0[15] - bf0[16], range);
        bf1[17] = TransformMath.ClampValue(bf0[14] - bf0[17], range);
        bf1[18] = TransformMath.ClampValue(bf0[13] - bf0[18], range);
        bf1[19] = TransformMath.ClampValue(bf0[12] - bf0[19], range);
        bf1[20] = TransformMath.ClampValue(bf0[11] - bf0[20], range);
        bf1[21] = TransformMath.ClampValue(bf0[10] - bf0[21], range);
        bf1[22] = TransformMath.ClampValue(bf0[9] - bf0[22], range);
        bf1[23] = TransformMath.ClampValue(bf0[8] - bf0[23], range);
        bf1[24] = TransformMath.ClampValue(bf0[7] - bf0[24], range);
        bf1[25] = TransformMath.ClampValue(bf0[6] - bf0[25], range);
        bf1[26] = TransformMath.ClampValue(bf0[5] - bf0[26], range);
        bf1[27] = TransformMath.ClampValue(bf0[4] - bf0[27], range);
        bf1[28] = TransformMath.ClampValue(bf0[3] - bf0[28], range);
        bf1[29] = TransformMath.ClampValue(bf0[2] - bf0[29], range);
        bf1[30] = TransformMath.ClampValue(bf0[1] - bf0[30], range);
        bf1[31] = TransformMath.ClampValue(bf0[0] - bf0[31], range);
        bf1[32] = bf0[32];
        bf1[33] = bf0[33];
        bf1[34] = bf0[34];
        bf1[35] = bf0[35];
        bf1[36] = bf0[36];
        bf1[37] = bf0[37];
        bf1[38] = bf0[38];
        bf1[39] = bf0[39];
        bf1[40] = TransformMath.HalfBtf(-cospi[32], bf0[40], cospi[32], bf0[55], cosBit);
        bf1[41] = TransformMath.HalfBtf(-cospi[32], bf0[41], cospi[32], bf0[54], cosBit);
        bf1[42] = TransformMath.HalfBtf(-cospi[32], bf0[42], cospi[32], bf0[53], cosBit);
        bf1[43] = TransformMath.HalfBtf(-cospi[32], bf0[43], cospi[32], bf0[52], cosBit);
        bf1[44] = TransformMath.HalfBtf(-cospi[32], bf0[44], cospi[32], bf0[51], cosBit);
        bf1[45] = TransformMath.HalfBtf(-cospi[32], bf0[45], cospi[32], bf0[50], cosBit);
        bf1[46] = TransformMath.HalfBtf(-cospi[32], bf0[46], cospi[32], bf0[49], cosBit);
        bf1[47] = TransformMath.HalfBtf(-cospi[32], bf0[47], cospi[32], bf0[48], cosBit);
        bf1[48] = TransformMath.HalfBtf(cospi[32], bf0[47], cospi[32], bf0[48], cosBit);
        bf1[49] = TransformMath.HalfBtf(cospi[32], bf0[46], cospi[32], bf0[49], cosBit);
        bf1[50] = TransformMath.HalfBtf(cospi[32], bf0[45], cospi[32], bf0[50], cosBit);
        bf1[51] = TransformMath.HalfBtf(cospi[32], bf0[44], cospi[32], bf0[51], cosBit);
        bf1[52] = TransformMath.HalfBtf(cospi[32], bf0[43], cospi[32], bf0[52], cosBit);
        bf1[53] = TransformMath.HalfBtf(cospi[32], bf0[42], cospi[32], bf0[53], cosBit);
        bf1[54] = TransformMath.HalfBtf(cospi[32], bf0[41], cospi[32], bf0[54], cosBit);
        bf1[55] = TransformMath.HalfBtf(cospi[32], bf0[40], cospi[32], bf0[55], cosBit);
        bf1[56] = bf0[56];
        bf1[57] = bf0[57];
        bf1[58] = bf0[58];
        bf1[59] = bf0[59];
        bf1[60] = bf0[60];
        bf1[61] = bf0[61];
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        bf0 = step;
        bf1 = output;
        bf1[0] = TransformMath.ClampValue(bf0[0] + bf0[63], range);
        bf1[1] = TransformMath.ClampValue(bf0[1] + bf0[62], range);
        bf1[2] = TransformMath.ClampValue(bf0[2] + bf0[61], range);
        bf1[3] = TransformMath.ClampValue(bf0[3] + bf0[60], range);
        bf1[4] = TransformMath.ClampValue(bf0[4] + bf0[59], range);
        bf1[5] = TransformMath.ClampValue(bf0[5] + bf0[58], range);
        bf1[6] = TransformMath.ClampValue(bf0[6] + bf0[57], range);
        bf1[7] = TransformMath.ClampValue(bf0[7] + bf0[56], range);
        bf1[8] = TransformMath.ClampValue(bf0[8] + bf0[55], range);
        bf1[9] = TransformMath.ClampValue(bf0[9] + bf0[54], range);
        bf1[10] = TransformMath.ClampValue(bf0[10] + bf0[53], range);
        bf1[11] = TransformMath.ClampValue(bf0[11] + bf0[52], range);
        bf1[12] = TransformMath.ClampValue(bf0[12] + bf0[51], range);
        bf1[13] = TransformMath.ClampValue(bf0[13] + bf0[50], range);
        bf1[14] = TransformMath.ClampValue(bf0[14] + bf0[49], range);
        bf1[15] = TransformMath.ClampValue(bf0[15] + bf0[48], range);
        bf1[16] = TransformMath.ClampValue(bf0[16] + bf0[47], range);
        bf1[17] = TransformMath.ClampValue(bf0[17] + bf0[46], range);
        bf1[18] = TransformMath.ClampValue(bf0[18] + bf0[45], range);
        bf1[19] = TransformMath.ClampValue(bf0[19] + bf0[44], range);
        bf1[20] = TransformMath.ClampValue(bf0[20] + bf0[43], range);
        bf1[21] = TransformMath.ClampValue(bf0[21] + bf0[42], range);
        bf1[22] = TransformMath.ClampValue(bf0[22] + bf0[41], range);
        bf1[23] = TransformMath.ClampValue(bf0[23] + bf0[40], range);
        bf1[24] = TransformMath.ClampValue(bf0[24] + bf0[39], range);
        bf1[25] = TransformMath.ClampValue(bf0[25] + bf0[38], range);
        bf1[26] = TransformMath.ClampValue(bf0[26] + bf0[37], range);
        bf1[27] = TransformMath.ClampValue(bf0[27] + bf0[36], range);
        bf1[28] = TransformMath.ClampValue(bf0[28] + bf0[35], range);
        bf1[29] = TransformMath.ClampValue(bf0[29] + bf0[34], range);
        bf1[30] = TransformMath.ClampValue(bf0[30] + bf0[33], range);
        bf1[31] = TransformMath.ClampValue(bf0[31] + bf0[32], range);
        bf1[32] = TransformMath.ClampValue(bf0[31] - bf0[32], range);
        bf1[33] = TransformMath.ClampValue(bf0[30] - bf0[33], range);
        bf1[34] = TransformMath.ClampValue(bf0[29] - bf0[34], range);
        bf1[35] = TransformMath.ClampValue(bf0[28] - bf0[35], range);
        bf1[36] = TransformMath.ClampValue(bf0[27] - bf0[36], range);
        bf1[37] = TransformMath.ClampValue(bf0[26] - bf0[37], range);
        bf1[38] = TransformMath.ClampValue(bf0[25] - bf0[38], range);
        bf1[39] = TransformMath.ClampValue(bf0[24] - bf0[39], range);
        bf1[40] = TransformMath.ClampValue(bf0[23] - bf0[40], range);
        bf1[41] = TransformMath.ClampValue(bf0[22] - bf0[41], range);
        bf1[42] = TransformMath.ClampValue(bf0[21] - bf0[42], range);
        bf1[43] = TransformMath.ClampValue(bf0[20] - bf0[43], range);
        bf1[44] = TransformMath.ClampValue(bf0[19] - bf0[44], range);
        bf1[45] = TransformMath.ClampValue(bf0[18] - bf0[45], range);
        bf1[46] = TransformMath.ClampValue(bf0[17] - bf0[46], range);
        bf1[47] = TransformMath.ClampValue(bf0[16] - bf0[47], range);
        bf1[48] = TransformMath.ClampValue(bf0[15] - bf0[48], range);
        bf1[49] = TransformMath.ClampValue(bf0[14] - bf0[49], range);
        bf1[50] = TransformMath.ClampValue(bf0[13] - bf0[50], range);
        bf1[51] = TransformMath.ClampValue(bf0[12] - bf0[51], range);
        bf1[52] = TransformMath.ClampValue(bf0[11] - bf0[52], range);
        bf1[53] = TransformMath.ClampValue(bf0[10] - bf0[53], range);
        bf1[54] = TransformMath.ClampValue(bf0[9] - bf0[54], range);
        bf1[55] = TransformMath.ClampValue(bf0[8] - bf0[55], range);
        bf1[56] = TransformMath.ClampValue(bf0[7] - bf0[56], range);
        bf1[57] = TransformMath.ClampValue(bf0[6] - bf0[57], range);
        bf1[58] = TransformMath.ClampValue(bf0[5] - bf0[58], range);
        bf1[59] = TransformMath.ClampValue(bf0[4] - bf0[59], range);
        bf1[60] = TransformMath.ClampValue(bf0[3] - bf0[60], range);
        bf1[61] = TransformMath.ClampValue(bf0[2] - bf0[61], range);
        bf1[62] = TransformMath.ClampValue(bf0[1] - bf0[62], range);
        bf1[63] = TransformMath.ClampValue(bf0[0] - bf0[63], range);
    }
}
