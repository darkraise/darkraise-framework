// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/av1_inv_txfm2d.c, av1/common/av1_inv_txfm1d.c, av1/common/idct.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Pixels;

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
    [SkipLocalsInit]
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
        // get_flip_cfg: a flipped ADST is the ADST with its output reversed, down the columns or along the rows.
        bool upDown = columnType == TxType1D.FlipAdst;
        bool leftRight = rowType == TxType1D.FlipAdst;
        bool halfRectangle = TransformMath.IsHalfRectangle(w, h);
        int codedWidth = TxSizes.CodedWidth(txSize);
        int codedHeight = TxSizes.CodedHeight(txSize);
        int max = (1 << bitDepth) - 1;

        if (eob == 1 && columnType == TxType1D.Dct && rowType == TxType1D.Dct)
        {
            int flat = Flat(dqcoeffs[0], halfRectangle, bitDepth, shift);
            switch (ForwardTransform.LaneWidth(w))
            {
                case SimdWidth.V256:
                    AddFlat<Vector256Lane>(flat, dest, stride, w, h, max);
                    break;
                case SimdWidth.V128:
                    AddFlat<Vector128Lane>(flat, dest, stride, w, h, max);
                    break;
                default:
                    AddFlat<ScalarLane>(flat, dest, stride, w, h, max);
                    break;
            }

            return;
        }

        Span<int> buffer = stackalloc int[w * h];
        var coded = new Coded(codedWidth, codedHeight, halfRectangle, bitDepth + 8);
        switch (ForwardTransform.LaneWidth(h))
        {
            case SimdWidth.V256:
                Rows<Vector256Lane>(dqcoeffs, buffer, coded, rowType, w, h, rowRange, shift[0]);
                break;
            case SimdWidth.V128:
                Rows<Vector128Lane>(dqcoeffs, buffer, coded, rowType, w, h, rowRange, shift[0]);
                break;
            default:
                Rows<ScalarLane>(dqcoeffs, buffer, coded, rowType, w, h, rowRange, shift[0]);
                break;
        }

        var columns = new Output(upDown, leftRight, Math.Max(bitDepth + 6, 16), max);
        switch (ForwardTransform.LaneWidth(w))
        {
            case SimdWidth.V256:
                Columns<Vector256Lane>(buffer, dest, stride, columns, columnType, w, h, columnRange, shift[1]);
                break;
            case SimdWidth.V128:
                Columns<Vector128Lane>(buffer, dest, stride, columns, columnType, w, h, columnRange, shift[1]);
                break;
            default:
                Columns<ScalarLane>(buffer, dest, stride, columns, columnType, w, h, columnRange, shift[1]);
                break;
        }
    }

    // Both passes over the first coefficient alone, which make every sample the same.
    private static int Flat(int coefficient, bool halfRectangle, int bitDepth, ReadOnlySpan<sbyte> shift)
    {
        Span<ScalarLane> value = [new(coefficient)];
        if (halfRectangle)
            value[0] = ScalarLane.MulRoundShift(value[0], TransformMath.NewInvSqrt2, TransformMath.NewSqrt2Bits);
        int cosine = TransformMath.CosPi(CosBit)[32];
        TransformLanes.ClampBuffer(value, bitDepth + 8);
        value[0] = ScalarLane.HalfBtf(cosine, value[0], 0, value[0], CosBit);
        TransformLanes.RoundShiftArray(value, -shift[0]);
        TransformLanes.ClampBuffer(value, Math.Max(bitDepth + 6, 16));
        value[0] = ScalarLane.HalfBtf(cosine, value[0], 0, value[0], CosBit);
        TransformLanes.RoundShiftArray(value, -shift[1]);
        Span<int> flat = stackalloc int[1];
        ScalarLane.Store(value[0], flat);
        return flat[0];
    }

    private static void AddFlat<T>(int flat, Span<ushort> dest, int stride, int w, int h, int max)
        where T : unmanaged, ITransformLane<T>
    {
        Span<int> lanes = stackalloc int[T.Count];
        lanes.Fill(flat);
        T value = T.Load(lanes);
        for (int r = 0; r < h; r++)
        {
            Span<ushort> row = dest.Slice(r * stride, w);
            for (int c = 0; c < w; c += T.Count)
                T.AddTo(value, row[c..], max);
        }
    }

    private readonly record struct Coded(int Width, int Height, bool HalfRectangle, int ClampBits);

    private readonly record struct Output(bool UpDown, bool LeftRight, int ClampBits, int Max);

    // The row pass, one row per lane: the coded coefficients (zero outside the coded area) into buffer's rows.
    [SkipLocalsInit]
    private static void Rows<T>(
        ReadOnlySpan<int> dqcoeffs,
        Span<int> buffer,
        in Coded coded,
        TxType1D type,
        int w,
        int h,
        int range,
        int shift
    )
        where T : unmanaged, ITransformLane<T>
    {
        Span<T> tempIn = stackalloc T[64];
        Span<T> tempOut = stackalloc T[64];
        Span<int> lanes = stackalloc int[T.Count];
        for (int r = 0; r < h; r += T.Count)
        {
            // Rows without coefficients stay zero.
            if (IsZero(dqcoeffs, coded, r, T.Count))
            {
                buffer.Slice(r * w, T.Count * w).Clear();
                continue;
            }

            for (int c = 0; c < w; c++)
            {
                T value = c < coded.Width ? T.Load(dqcoeffs[(c * coded.Height + r)..]) : default;
                if (coded.HalfRectangle)
                    value = T.MulRoundShift(value, TransformMath.NewInvSqrt2, TransformMath.NewSqrt2Bits);
                tempIn[c] = value;
            }

            TransformLanes.ClampBuffer(tempIn[..w], coded.ClampBits);
            Kernel(type, w, tempIn[..w], tempOut[..w], range);
            TransformLanes.RoundShiftArray(tempOut[..w], -shift);
            for (int c = 0; c < w; c++)
            {
                T.Store(tempOut[c], lanes);
                for (int i = 0; i < lanes.Length; i++)
                    buffer[(r + i) * w + c] = lanes[i];
            }
        }
    }

    private static bool IsZero(ReadOnlySpan<int> dqcoeffs, in Coded coded, int row, int count)
    {
        if (row >= coded.Height)
            return true;
        for (int c = 0; c < coded.Width; c++)
        {
            if (dqcoeffs.Slice(c * coded.Height + row, count).ContainsAnyExcept(0))
                return false;
        }

        return true;
    }

    // The column pass, one column per lane, added to dest and clamped to the depth's range.
    [SkipLocalsInit]
    private static void Columns<T>(
        ReadOnlySpan<int> buffer,
        Span<ushort> dest,
        int stride,
        in Output output,
        TxType1D type,
        int w,
        int h,
        int range,
        int shift
    )
        where T : unmanaged, ITransformLane<T>
    {
        Span<T> tempIn = stackalloc T[64];
        Span<T> tempOut = stackalloc T[64];
        Span<int> lanes = stackalloc int[T.Count];
        for (int c = 0; c < w; c += T.Count)
        {
            for (int r = 0; r < h; r++)
            {
                if (!output.LeftRight)
                {
                    tempIn[r] = T.Load(buffer[(r * w + c)..]);
                    continue;
                }

                for (int i = 0; i < lanes.Length; i++)
                    lanes[i] = buffer[r * w + w - (c + i) - 1];
                tempIn[r] = T.Load(lanes);
            }
            TransformLanes.ClampBuffer(tempIn[..h], output.ClampBits);
            Kernel(type, h, tempIn[..h], tempOut[..h], range);
            TransformLanes.RoundShiftArray(tempOut[..h], -shift);
            for (int r = 0; r < h; r++)
                T.AddTo(tempOut[output.UpDown ? h - r - 1 : r], dest[(r * stride + c)..], output.Max);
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
    private static void Kernel<T>(TxType1D type, int size, ReadOnlySpan<T> input, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        switch (type, size)
        {
            case (TxType1D.Dct, 4):
                Dct4(input, 1, output, range);
                break;
            case (TxType1D.Dct, 8):
                Dct8(input, 1, output, range);
                break;
            case (TxType1D.Dct, 16):
                Dct16(input, 1, output, range);
                break;
            case (TxType1D.Dct, 32):
                Dct32(input, 1, output, range);
                break;
            case (TxType1D.Dct, 64):
                Dct64(input, 1, output, range);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 4):
                Adst4(input, output);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 8):
                Adst8(input, output, range);
                break;
            case (TxType1D.Adst or TxType1D.FlipAdst, 16):
                Adst16(input, output, range);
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

    // av1_idct4 over every step-th number.
    private static void Dct4<T>(ReadOnlySpan<T> input, int step, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        T sum = T.HalfBtf(cospi[32], input[0], cospi[32], input[2 * step], CosBit);
        T difference = T.HalfBtf(cospi[32], input[0], -cospi[32], input[2 * step], CosBit);
        T a = input[step];
        T b = input[3 * step];
        Turn(ref a, ref b, cospi[48], -cospi[16]);
        output[0] = T.Clamp(sum + b, range);
        output[1] = T.Clamp(difference + a, range);
        output[2] = T.Clamp(difference - a, range);
        output[3] = T.Clamp(sum - b, range);
    }

    // av1_idct8: the transform of half its size over every other number, and what the numbers between them add.
    private static void Dct8<T>(ReadOnlySpan<T> input, int step, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        Dct4(input, 2 * step, output[..4], range);
        Span<T> v = output.Slice(4, 4);
        v[0] = input[1 * step];
        v[1] = input[5 * step];
        v[2] = input[3 * step];
        v[3] = input[7 * step];
        Dct8Odd(v, range);
        Join(output[..8], range);
    }

    private static void Dct8Odd<T>(Span<T> v, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        v = v[..4];
        Turn(ref v[0], ref v[3], cospi[56], -cospi[8]);
        Turn(ref v[1], ref v[2], cospi[24], -cospi[40]);

        Cross(ref v[0], ref v[1], range);
        Cross(ref v[3], ref v[2], range);

        Mirror(ref v[1], ref v[2], -cospi[32], cospi[32]);
    }

    // av1_idct16: the transform of half its size over every other number, and what the numbers between them add.
    private static void Dct16<T>(ReadOnlySpan<T> input, int step, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        Dct8(input, 2 * step, output[..8], range);
        Span<T> v = output.Slice(8, 8);
        v[0] = input[1 * step];
        v[1] = input[9 * step];
        v[2] = input[5 * step];
        v[3] = input[13 * step];
        v[4] = input[3 * step];
        v[5] = input[11 * step];
        v[6] = input[7 * step];
        v[7] = input[15 * step];
        Dct16Odd(v, range);
        Join(output[..16], range);
    }

    private static void Dct16Odd<T>(Span<T> v, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        v = v[..8];
        Turn(ref v[0], ref v[7], cospi[60], -cospi[4]);
        Turn(ref v[1], ref v[6], cospi[28], -cospi[36]);
        Turn(ref v[2], ref v[5], cospi[44], -cospi[20]);
        Turn(ref v[3], ref v[4], cospi[12], -cospi[52]);

        Cross(ref v[0], ref v[1], range);
        Cross(ref v[3], ref v[2], range);
        Cross(ref v[4], ref v[5], range);
        Cross(ref v[7], ref v[6], range);

        Mirror(ref v[1], ref v[6], -cospi[16], cospi[48]);
        Mirror(ref v[2], ref v[5], -cospi[48], -cospi[16]);

        Cross(ref v[0], ref v[3], range);
        Cross(ref v[1], ref v[2], range);
        Cross(ref v[7], ref v[4], range);
        Cross(ref v[6], ref v[5], range);

        Mirror(ref v[2], ref v[5], -cospi[32], cospi[32]);
        Mirror(ref v[3], ref v[4], -cospi[32], cospi[32]);
    }

    // av1_idct32: the transform of half its size over every other number, and what the numbers between them add.
    private static void Dct32<T>(ReadOnlySpan<T> input, int step, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        Dct16(input, 2 * step, output[..16], range);
        Span<T> v = output.Slice(16, 16);
        v[0] = input[1 * step];
        v[1] = input[17 * step];
        v[2] = input[9 * step];
        v[3] = input[25 * step];
        v[4] = input[5 * step];
        v[5] = input[21 * step];
        v[6] = input[13 * step];
        v[7] = input[29 * step];
        v[8] = input[3 * step];
        v[9] = input[19 * step];
        v[10] = input[11 * step];
        v[11] = input[27 * step];
        v[12] = input[7 * step];
        v[13] = input[23 * step];
        v[14] = input[15 * step];
        v[15] = input[31 * step];
        Dct32Odd(v, range);
        Join(output[..32], range);
    }

    private static void Dct32Odd<T>(Span<T> v, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        v = v[..16];
        Turn(ref v[0], ref v[15], cospi[62], -cospi[2]);
        Turn(ref v[1], ref v[14], cospi[30], -cospi[34]);
        Turn(ref v[2], ref v[13], cospi[46], -cospi[18]);
        Turn(ref v[3], ref v[12], cospi[14], -cospi[50]);
        Turn(ref v[4], ref v[11], cospi[54], -cospi[10]);
        Turn(ref v[5], ref v[10], cospi[22], -cospi[42]);
        Turn(ref v[6], ref v[9], cospi[38], -cospi[26]);
        Turn(ref v[7], ref v[8], cospi[6], -cospi[58]);

        Cross(ref v[0], ref v[1], range);
        Cross(ref v[3], ref v[2], range);
        Cross(ref v[4], ref v[5], range);
        Cross(ref v[7], ref v[6], range);
        Cross(ref v[8], ref v[9], range);
        Cross(ref v[11], ref v[10], range);
        Cross(ref v[12], ref v[13], range);
        Cross(ref v[15], ref v[14], range);

        Mirror(ref v[1], ref v[14], -cospi[8], cospi[56]);
        Mirror(ref v[2], ref v[13], -cospi[56], -cospi[8]);
        Mirror(ref v[5], ref v[10], -cospi[40], cospi[24]);
        Mirror(ref v[6], ref v[9], -cospi[24], -cospi[40]);

        Cross(ref v[0], ref v[3], range);
        Cross(ref v[1], ref v[2], range);
        Cross(ref v[7], ref v[4], range);
        Cross(ref v[6], ref v[5], range);
        Cross(ref v[8], ref v[11], range);
        Cross(ref v[9], ref v[10], range);
        Cross(ref v[15], ref v[12], range);
        Cross(ref v[14], ref v[13], range);

        Mirror(ref v[2], ref v[13], -cospi[16], cospi[48]);
        Mirror(ref v[3], ref v[12], -cospi[16], cospi[48]);
        Mirror(ref v[4], ref v[11], -cospi[48], -cospi[16]);
        Mirror(ref v[5], ref v[10], -cospi[48], -cospi[16]);

        Cross(ref v[0], ref v[7], range);
        Cross(ref v[1], ref v[6], range);
        Cross(ref v[2], ref v[5], range);
        Cross(ref v[3], ref v[4], range);
        Cross(ref v[15], ref v[8], range);
        Cross(ref v[14], ref v[9], range);
        Cross(ref v[13], ref v[10], range);
        Cross(ref v[12], ref v[11], range);

        Mirror(ref v[4], ref v[11], -cospi[32], cospi[32]);
        Mirror(ref v[5], ref v[10], -cospi[32], cospi[32]);
        Mirror(ref v[6], ref v[9], -cospi[32], cospi[32]);
        Mirror(ref v[7], ref v[8], -cospi[32], cospi[32]);
    }

    // av1_idct64: the transform of half its size over every other number, and what the numbers between them add.
    private static void Dct64<T>(ReadOnlySpan<T> input, int step, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        Dct32(input, 2 * step, output[..32], range);
        Span<T> v = output.Slice(32, 32);
        v[0] = input[1 * step];
        v[1] = input[33 * step];
        v[2] = input[17 * step];
        v[3] = input[49 * step];
        v[4] = input[9 * step];
        v[5] = input[41 * step];
        v[6] = input[25 * step];
        v[7] = input[57 * step];
        v[8] = input[5 * step];
        v[9] = input[37 * step];
        v[10] = input[21 * step];
        v[11] = input[53 * step];
        v[12] = input[13 * step];
        v[13] = input[45 * step];
        v[14] = input[29 * step];
        v[15] = input[61 * step];
        v[16] = input[3 * step];
        v[17] = input[35 * step];
        v[18] = input[19 * step];
        v[19] = input[51 * step];
        v[20] = input[11 * step];
        v[21] = input[43 * step];
        v[22] = input[27 * step];
        v[23] = input[59 * step];
        v[24] = input[7 * step];
        v[25] = input[39 * step];
        v[26] = input[23 * step];
        v[27] = input[55 * step];
        v[28] = input[15 * step];
        v[29] = input[47 * step];
        v[30] = input[31 * step];
        v[31] = input[63 * step];
        Dct64OddBegin(v, range);
        Dct64OddEnd(v, range);
        Join(output[..64], range);
    }

    private static void Dct64OddBegin<T>(Span<T> v, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        v = v[..32];
        Turn(ref v[0], ref v[31], cospi[63], -cospi[1]);
        Turn(ref v[1], ref v[30], cospi[31], -cospi[33]);
        Turn(ref v[2], ref v[29], cospi[47], -cospi[17]);
        Turn(ref v[3], ref v[28], cospi[15], -cospi[49]);
        Turn(ref v[4], ref v[27], cospi[55], -cospi[9]);
        Turn(ref v[5], ref v[26], cospi[23], -cospi[41]);
        Turn(ref v[6], ref v[25], cospi[39], -cospi[25]);
        Turn(ref v[7], ref v[24], cospi[7], -cospi[57]);
        Turn(ref v[8], ref v[23], cospi[59], -cospi[5]);
        Turn(ref v[9], ref v[22], cospi[27], -cospi[37]);
        Turn(ref v[10], ref v[21], cospi[43], -cospi[21]);
        Turn(ref v[11], ref v[20], cospi[11], -cospi[53]);
        Turn(ref v[12], ref v[19], cospi[51], -cospi[13]);
        Turn(ref v[13], ref v[18], cospi[19], -cospi[45]);
        Turn(ref v[14], ref v[17], cospi[35], -cospi[29]);
        Turn(ref v[15], ref v[16], cospi[3], -cospi[61]);

        Cross(ref v[0], ref v[1], range);
        Cross(ref v[3], ref v[2], range);
        Cross(ref v[4], ref v[5], range);
        Cross(ref v[7], ref v[6], range);
        Cross(ref v[8], ref v[9], range);
        Cross(ref v[11], ref v[10], range);
        Cross(ref v[12], ref v[13], range);
        Cross(ref v[15], ref v[14], range);
        Cross(ref v[16], ref v[17], range);
        Cross(ref v[19], ref v[18], range);
        Cross(ref v[20], ref v[21], range);
        Cross(ref v[23], ref v[22], range);
        Cross(ref v[24], ref v[25], range);
        Cross(ref v[27], ref v[26], range);
        Cross(ref v[28], ref v[29], range);
        Cross(ref v[31], ref v[30], range);

        Mirror(ref v[1], ref v[30], -cospi[4], cospi[60]);
        Mirror(ref v[2], ref v[29], -cospi[60], -cospi[4]);
        Mirror(ref v[5], ref v[26], -cospi[36], cospi[28]);
        Mirror(ref v[6], ref v[25], -cospi[28], -cospi[36]);
        Mirror(ref v[9], ref v[22], -cospi[20], cospi[44]);
        Mirror(ref v[10], ref v[21], -cospi[44], -cospi[20]);
        Mirror(ref v[13], ref v[18], -cospi[52], cospi[12]);
        Mirror(ref v[14], ref v[17], -cospi[12], -cospi[52]);

        Cross(ref v[0], ref v[3], range);
        Cross(ref v[1], ref v[2], range);
        Cross(ref v[7], ref v[4], range);
        Cross(ref v[6], ref v[5], range);
        Cross(ref v[8], ref v[11], range);
        Cross(ref v[9], ref v[10], range);
        Cross(ref v[15], ref v[12], range);
        Cross(ref v[14], ref v[13], range);
        Cross(ref v[16], ref v[19], range);
        Cross(ref v[17], ref v[18], range);
        Cross(ref v[23], ref v[20], range);
        Cross(ref v[22], ref v[21], range);
        Cross(ref v[24], ref v[27], range);
        Cross(ref v[25], ref v[26], range);
        Cross(ref v[31], ref v[28], range);
        Cross(ref v[30], ref v[29], range);
    }

    private static void Dct64OddEnd<T>(Span<T> v, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        v = v[..32];
        Mirror(ref v[2], ref v[29], -cospi[8], cospi[56]);
        Mirror(ref v[3], ref v[28], -cospi[8], cospi[56]);
        Mirror(ref v[4], ref v[27], -cospi[56], -cospi[8]);
        Mirror(ref v[5], ref v[26], -cospi[56], -cospi[8]);
        Mirror(ref v[10], ref v[21], -cospi[40], cospi[24]);
        Mirror(ref v[11], ref v[20], -cospi[40], cospi[24]);
        Mirror(ref v[12], ref v[19], -cospi[24], -cospi[40]);
        Mirror(ref v[13], ref v[18], -cospi[24], -cospi[40]);

        Cross(ref v[0], ref v[7], range);
        Cross(ref v[1], ref v[6], range);
        Cross(ref v[2], ref v[5], range);
        Cross(ref v[3], ref v[4], range);
        Cross(ref v[15], ref v[8], range);
        Cross(ref v[14], ref v[9], range);
        Cross(ref v[13], ref v[10], range);
        Cross(ref v[12], ref v[11], range);
        Cross(ref v[16], ref v[23], range);
        Cross(ref v[17], ref v[22], range);
        Cross(ref v[18], ref v[21], range);
        Cross(ref v[19], ref v[20], range);
        Cross(ref v[31], ref v[24], range);
        Cross(ref v[30], ref v[25], range);
        Cross(ref v[29], ref v[26], range);
        Cross(ref v[28], ref v[27], range);

        Mirror(ref v[4], ref v[27], -cospi[16], cospi[48]);
        Mirror(ref v[5], ref v[26], -cospi[16], cospi[48]);
        Mirror(ref v[6], ref v[25], -cospi[16], cospi[48]);
        Mirror(ref v[7], ref v[24], -cospi[16], cospi[48]);
        Mirror(ref v[8], ref v[23], -cospi[48], -cospi[16]);
        Mirror(ref v[9], ref v[22], -cospi[48], -cospi[16]);
        Mirror(ref v[10], ref v[21], -cospi[48], -cospi[16]);
        Mirror(ref v[11], ref v[20], -cospi[48], -cospi[16]);

        Cross(ref v[0], ref v[15], range);
        Cross(ref v[1], ref v[14], range);
        Cross(ref v[2], ref v[13], range);
        Cross(ref v[3], ref v[12], range);
        Cross(ref v[4], ref v[11], range);
        Cross(ref v[5], ref v[10], range);
        Cross(ref v[6], ref v[9], range);
        Cross(ref v[7], ref v[8], range);
        Cross(ref v[31], ref v[16], range);
        Cross(ref v[30], ref v[17], range);
        Cross(ref v[29], ref v[18], range);
        Cross(ref v[28], ref v[19], range);
        Cross(ref v[27], ref v[20], range);
        Cross(ref v[26], ref v[21], range);
        Cross(ref v[25], ref v[22], range);
        Cross(ref v[24], ref v[23], range);

        Mirror(ref v[8], ref v[23], -cospi[32], cospi[32]);
        Mirror(ref v[9], ref v[22], -cospi[32], cospi[32]);
        Mirror(ref v[10], ref v[21], -cospi[32], cospi[32]);
        Mirror(ref v[11], ref v[20], -cospi[32], cospi[32]);
        Mirror(ref v[12], ref v[19], -cospi[32], cospi[32]);
        Mirror(ref v[13], ref v[18], -cospi[32], cospi[32]);
        Mirror(ref v[14], ref v[17], -cospi[32], cospi[32]);
        Mirror(ref v[15], ref v[16], -cospi[32], cospi[32]);
    }

    // Two numbers turned: the first one's share of itself and of the other.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Turn<T>(ref T a, ref T b, int own, int other)
        where T : unmanaged, ITransformLane<T>
    {
        T first = a;
        a = T.HalfBtf(own, first, other, b, CosBit);
        b = T.HalfBtf(-other, first, own, b, CosBit);
    }

    // Two numbers turned and the second one mirrored.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mirror<T>(ref T a, ref T b, int own, int other)
        where T : unmanaged, ITransformLane<T>
    {
        T first = a;
        a = T.HalfBtf(own, first, other, b, CosBit);
        b = T.HalfBtf(other, first, -own, b, CosBit);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Cross<T>(ref T a, ref T b, int range)
        where T : unmanaged, ITransformLane<T>
    {
        T first = a;
        a = T.Clamp(first + b, range);
        b = T.Clamp(first - b, range);
    }

    // The last step of each transform: the first half with the second turned round.
    private static void Join<T>(Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0, j = output.Length - 1; i < j; i++, j--)
            Cross(ref output[i], ref output[j], range);
    }

    // av1_iadst4.
    // Each output of av1_iadst4 as one 64-bit sum over the inputs: the same integers as its stepwise long sums.
    private static void Adst4<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        int bit = CosBit;
        ReadOnlySpan<int> sinpi = TransformMath.SinPi(bit);
        long p1 = sinpi[1],
            p2 = sinpi[2],
            p3 = sinpi[3],
            p4 = sinpi[4];
        T x0 = input[0];
        T x1 = input[1];
        T x2 = input[2];
        T x3 = input[3];
        output[0] = T.Dot4RoundShift(p1, x0, p3, x1, p4, x2, p2, x3, bit);
        output[1] = T.Dot4RoundShift(p2, x0, p3, x1, -p1, x2, -p4, x3, bit);
        output[2] = T.Dot4RoundShift(p3, x0, 0, x1, -p3, x2, p3, x3, bit);
        output[3] = T.Dot4RoundShift(p1 + p2, x0, -p3, x1, p4 - p1, x2, p2 - p4, x3, bit);
    }

    // av1_iadst8.
    private static void Adst8<T>(ReadOnlySpan<T> input, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[8];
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
        bf1[0] = T.HalfBtf(cospi[4], bf0[0], cospi[60], bf0[1], CosBit);
        bf1[1] = T.HalfBtf(cospi[60], bf0[0], -cospi[4], bf0[1], CosBit);
        bf1[2] = T.HalfBtf(cospi[20], bf0[2], cospi[44], bf0[3], CosBit);
        bf1[3] = T.HalfBtf(cospi[44], bf0[2], -cospi[20], bf0[3], CosBit);
        bf1[4] = T.HalfBtf(cospi[36], bf0[4], cospi[28], bf0[5], CosBit);
        bf1[5] = T.HalfBtf(cospi[28], bf0[4], -cospi[36], bf0[5], CosBit);
        bf1[6] = T.HalfBtf(cospi[52], bf0[6], cospi[12], bf0[7], CosBit);
        bf1[7] = T.HalfBtf(cospi[12], bf0[6], -cospi[52], bf0[7], CosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[4], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[5], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[6], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[7], range);
        bf1[4] = T.Clamp(bf0[0] - bf0[4], range);
        bf1[5] = T.Clamp(bf0[1] - bf0[5], range);
        bf1[6] = T.Clamp(bf0[2] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[3] - bf0[7], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[16], bf0[4], cospi[48], bf0[5], CosBit);
        bf1[5] = T.HalfBtf(cospi[48], bf0[4], -cospi[16], bf0[5], CosBit);
        bf1[6] = T.HalfBtf(-cospi[48], bf0[6], cospi[16], bf0[7], CosBit);
        bf1[7] = T.HalfBtf(cospi[16], bf0[6], cospi[48], bf0[7], CosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[2], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[3], range);
        bf1[2] = T.Clamp(bf0[0] - bf0[2], range);
        bf1[3] = T.Clamp(bf0[1] - bf0[3], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[6], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[7], range);
        bf1[6] = T.Clamp(bf0[4] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[5] - bf0[7], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = T.HalfBtf(cospi[32], bf0[2], cospi[32], bf0[3], CosBit);
        bf1[3] = T.HalfBtf(cospi[32], bf0[2], -cospi[32], bf0[3], CosBit);
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[7], CosBit);
        bf1[7] = T.HalfBtf(cospi[32], bf0[6], -cospi[32], bf0[7], CosBit);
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
    [SkipLocalsInit]
    private static void Adst16<T>(ReadOnlySpan<T> input, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(CosBit);
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[16];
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
        bf1[0] = T.HalfBtf(cospi[2], bf0[0], cospi[62], bf0[1], CosBit);
        bf1[1] = T.HalfBtf(cospi[62], bf0[0], -cospi[2], bf0[1], CosBit);
        bf1[2] = T.HalfBtf(cospi[10], bf0[2], cospi[54], bf0[3], CosBit);
        bf1[3] = T.HalfBtf(cospi[54], bf0[2], -cospi[10], bf0[3], CosBit);
        bf1[4] = T.HalfBtf(cospi[18], bf0[4], cospi[46], bf0[5], CosBit);
        bf1[5] = T.HalfBtf(cospi[46], bf0[4], -cospi[18], bf0[5], CosBit);
        bf1[6] = T.HalfBtf(cospi[26], bf0[6], cospi[38], bf0[7], CosBit);
        bf1[7] = T.HalfBtf(cospi[38], bf0[6], -cospi[26], bf0[7], CosBit);
        bf1[8] = T.HalfBtf(cospi[34], bf0[8], cospi[30], bf0[9], CosBit);
        bf1[9] = T.HalfBtf(cospi[30], bf0[8], -cospi[34], bf0[9], CosBit);
        bf1[10] = T.HalfBtf(cospi[42], bf0[10], cospi[22], bf0[11], CosBit);
        bf1[11] = T.HalfBtf(cospi[22], bf0[10], -cospi[42], bf0[11], CosBit);
        bf1[12] = T.HalfBtf(cospi[50], bf0[12], cospi[14], bf0[13], CosBit);
        bf1[13] = T.HalfBtf(cospi[14], bf0[12], -cospi[50], bf0[13], CosBit);
        bf1[14] = T.HalfBtf(cospi[58], bf0[14], cospi[6], bf0[15], CosBit);
        bf1[15] = T.HalfBtf(cospi[6], bf0[14], -cospi[58], bf0[15], CosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[8], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[9], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[10], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[11], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[12], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[13], range);
        bf1[6] = T.Clamp(bf0[6] + bf0[14], range);
        bf1[7] = T.Clamp(bf0[7] + bf0[15], range);
        bf1[8] = T.Clamp(bf0[0] - bf0[8], range);
        bf1[9] = T.Clamp(bf0[1] - bf0[9], range);
        bf1[10] = T.Clamp(bf0[2] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[3] - bf0[11], range);
        bf1[12] = T.Clamp(bf0[4] - bf0[12], range);
        bf1[13] = T.Clamp(bf0[5] - bf0[13], range);
        bf1[14] = T.Clamp(bf0[6] - bf0[14], range);
        bf1[15] = T.Clamp(bf0[7] - bf0[15], range);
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
        bf1[8] = T.HalfBtf(cospi[8], bf0[8], cospi[56], bf0[9], CosBit);
        bf1[9] = T.HalfBtf(cospi[56], bf0[8], -cospi[8], bf0[9], CosBit);
        bf1[10] = T.HalfBtf(cospi[40], bf0[10], cospi[24], bf0[11], CosBit);
        bf1[11] = T.HalfBtf(cospi[24], bf0[10], -cospi[40], bf0[11], CosBit);
        bf1[12] = T.HalfBtf(-cospi[56], bf0[12], cospi[8], bf0[13], CosBit);
        bf1[13] = T.HalfBtf(cospi[8], bf0[12], cospi[56], bf0[13], CosBit);
        bf1[14] = T.HalfBtf(-cospi[24], bf0[14], cospi[40], bf0[15], CosBit);
        bf1[15] = T.HalfBtf(cospi[40], bf0[14], cospi[24], bf0[15], CosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[4], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[5], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[6], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[7], range);
        bf1[4] = T.Clamp(bf0[0] - bf0[4], range);
        bf1[5] = T.Clamp(bf0[1] - bf0[5], range);
        bf1[6] = T.Clamp(bf0[2] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[3] - bf0[7], range);
        bf1[8] = T.Clamp(bf0[8] + bf0[12], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[13], range);
        bf1[10] = T.Clamp(bf0[10] + bf0[14], range);
        bf1[11] = T.Clamp(bf0[11] + bf0[15], range);
        bf1[12] = T.Clamp(bf0[8] - bf0[12], range);
        bf1[13] = T.Clamp(bf0[9] - bf0[13], range);
        bf1[14] = T.Clamp(bf0[10] - bf0[14], range);
        bf1[15] = T.Clamp(bf0[11] - bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[16], bf0[4], cospi[48], bf0[5], CosBit);
        bf1[5] = T.HalfBtf(cospi[48], bf0[4], -cospi[16], bf0[5], CosBit);
        bf1[6] = T.HalfBtf(-cospi[48], bf0[6], cospi[16], bf0[7], CosBit);
        bf1[7] = T.HalfBtf(cospi[16], bf0[6], cospi[48], bf0[7], CosBit);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = bf0[10];
        bf1[11] = bf0[11];
        bf1[12] = T.HalfBtf(cospi[16], bf0[12], cospi[48], bf0[13], CosBit);
        bf1[13] = T.HalfBtf(cospi[48], bf0[12], -cospi[16], bf0[13], CosBit);
        bf1[14] = T.HalfBtf(-cospi[48], bf0[14], cospi[16], bf0[15], CosBit);
        bf1[15] = T.HalfBtf(cospi[16], bf0[14], cospi[48], bf0[15], CosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[2], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[3], range);
        bf1[2] = T.Clamp(bf0[0] - bf0[2], range);
        bf1[3] = T.Clamp(bf0[1] - bf0[3], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[6], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[7], range);
        bf1[6] = T.Clamp(bf0[4] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[5] - bf0[7], range);
        bf1[8] = T.Clamp(bf0[8] + bf0[10], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[11], range);
        bf1[10] = T.Clamp(bf0[8] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[9] - bf0[11], range);
        bf1[12] = T.Clamp(bf0[12] + bf0[14], range);
        bf1[13] = T.Clamp(bf0[13] + bf0[15], range);
        bf1[14] = T.Clamp(bf0[12] - bf0[14], range);
        bf1[15] = T.Clamp(bf0[13] - bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = T.HalfBtf(cospi[32], bf0[2], cospi[32], bf0[3], CosBit);
        bf1[3] = T.HalfBtf(cospi[32], bf0[2], -cospi[32], bf0[3], CosBit);
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[7], CosBit);
        bf1[7] = T.HalfBtf(cospi[32], bf0[6], -cospi[32], bf0[7], CosBit);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[11], CosBit);
        bf1[11] = T.HalfBtf(cospi[32], bf0[10], -cospi[32], bf0[11], CosBit);
        bf1[12] = bf0[12];
        bf1[13] = bf0[13];
        bf1[14] = T.HalfBtf(cospi[32], bf0[14], cospi[32], bf0[15], CosBit);
        bf1[15] = T.HalfBtf(cospi[32], bf0[14], -cospi[32], bf0[15], CosBit);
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
    private static void Identity4<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 4; ++i)
            output[i] = T.MulRoundShift(input[i], TransformMath.NewSqrt2, TransformMath.NewSqrt2Bits);
    }

    // av1_iidentity8_c.
    private static void Identity8<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 8; ++i)
            output[i] = input[i] * 2;
    }

    // av1_iidentity16_c.
    private static void Identity16<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 16; ++i)
            output[i] = T.MulRoundShift(input[i], 2L * TransformMath.NewSqrt2, TransformMath.NewSqrt2Bits);
    }

    // av1_iidentity32_c.
    private static void Identity32<T>(ReadOnlySpan<T> input, Span<T> output)
        where T : unmanaged, ITransformLane<T>
    {
        for (int i = 0; i < 32; ++i)
            output[i] = input[i] * 4;
    }
}
