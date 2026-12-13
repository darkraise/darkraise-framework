// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/av1_inv_txfm2d.c, av1/common/av1_inv_txfm1d.c, av1/common/idct.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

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
        // The flipped ADSTs are in no intra transform set, so this intra-only encoder never codes one; the flips below
        // are libaom's and stay unreached.
        if (columnType == TxType1D.FlipAdst || rowType == TxType1D.FlipAdst)
            throw new NotSupportedException($"{txType} is an inter transform type; the encoder codes intra frames only.");
        bool upDown = columnType == TxType1D.FlipAdst;
        bool leftRight = rowType == TxType1D.FlipAdst;
        bool halfRectangle = TransformMath.IsHalfRectangle(w, h);
        int codedWidth = TxSizes.CodedWidth(txSize);
        int codedHeight = TxSizes.CodedHeight(txSize);
        int max = (1 << bitDepth) - 1;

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

    private readonly record struct Coded(int Width, int Height, bool HalfRectangle, int ClampBits);

    private readonly record struct Output(bool UpDown, bool LeftRight, int ClampBits, int Max);

    // The row pass, one row per lane: the coded coefficients (zero outside the coded area) into buffer's rows.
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
            for (int c = 0; c < w; c++)
            {
                for (int i = 0; i < lanes.Length; i++)
                    lanes[i] = c < coded.Width && r + i < coded.Height ? dqcoeffs[c * coded.Height + r + i] : 0;
                T value = T.Load(lanes);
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

    // The column pass, one column per lane, added to dest and clamped to the depth's range.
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
                for (int i = 0; i < lanes.Length; i++)
                    lanes[i] = buffer[r * w + (output.LeftRight ? w - (c + i) - 1 : c + i)];
                tempIn[r] = T.Load(lanes);
            }
            TransformLanes.ClampBuffer(tempIn[..h], output.ClampBits);
            Kernel(type, h, tempIn[..h], tempOut[..h], range);
            TransformLanes.RoundShiftArray(tempOut[..h], -shift);
            for (int r = 0; r < h; r++)
            {
                T.Store(tempOut[output.UpDown ? h - r - 1 : r], lanes);
                int at = r * stride + c;
                for (int i = 0; i < lanes.Length; i++)
                    dest[at + i] = (ushort)Math.Clamp(dest[at + i] + lanes[i], 0, output.Max);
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
    private static void Kernel<T>(TxType1D type, int size, ReadOnlySpan<T> input, Span<T> output, int range)
        where T : unmanaged, ITransformLane<T>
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
    private static void Dct4<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[4];
        bf1 = output;
        bf1[0] = input[0];
        bf1[1] = input[2];
        bf1[2] = input[1];
        bf1[3] = input[3];
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[3], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[2], range);
        bf1[2] = T.Clamp(bf0[1] - bf0[2], range);
        bf1[3] = T.Clamp(bf0[0] - bf0[3], range);
    }

    // av1_idct8.
    private static void Dct8<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[8];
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
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = T.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = T.Clamp(bf0[4] + bf0[5], range);
        bf1[5] = T.Clamp(bf0[4] - bf0[5], range);
        bf1[6] = T.Clamp(-bf0[6] + bf0[7], range);
        bf1[7] = T.Clamp(bf0[6] + bf0[7], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.Clamp(bf0[0] + bf0[3], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[2], range);
        bf1[2] = T.Clamp(bf0[1] - bf0[2], range);
        bf1[3] = T.Clamp(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[7], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[6], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[5], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[4], range);
        bf1[4] = T.Clamp(bf0[3] - bf0[4], range);
        bf1[5] = T.Clamp(bf0[2] - bf0[5], range);
        bf1[6] = T.Clamp(bf0[1] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[0] - bf0[7], range);
    }

    // av1_idct16.
    private static void Dct16<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[16];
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
        bf1[8] = T.HalfBtf(cospi[60], bf0[8], -cospi[4], bf0[15], cosBit);
        bf1[9] = T.HalfBtf(cospi[28], bf0[9], -cospi[36], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(cospi[44], bf0[10], -cospi[20], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(cospi[12], bf0[11], -cospi[52], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[52], bf0[11], cospi[12], bf0[12], cosBit);
        bf1[13] = T.HalfBtf(cospi[20], bf0[10], cospi[44], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(cospi[36], bf0[9], cospi[28], bf0[14], cosBit);
        bf1[15] = T.HalfBtf(cospi[4], bf0[8], cospi[60], bf0[15], cosBit);
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = T.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf1[8] = T.Clamp(bf0[8] + bf0[9], range);
        bf1[9] = T.Clamp(bf0[8] - bf0[9], range);
        bf1[10] = T.Clamp(-bf0[10] + bf0[11], range);
        bf1[11] = T.Clamp(bf0[10] + bf0[11], range);
        bf1[12] = T.Clamp(bf0[12] + bf0[13], range);
        bf1[13] = T.Clamp(bf0[12] - bf0[13], range);
        bf1[14] = T.Clamp(-bf0[14] + bf0[15], range);
        bf1[15] = T.Clamp(bf0[14] + bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = T.Clamp(bf0[4] + bf0[5], range);
        bf1[5] = T.Clamp(bf0[4] - bf0[5], range);
        bf1[6] = T.Clamp(-bf0[6] + bf0[7], range);
        bf1[7] = T.Clamp(bf0[6] + bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = T.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = T.HalfBtf(-cospi[16], bf0[10], cospi[48], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(cospi[48], bf0[9], cospi[16], bf0[14], cosBit);
        bf1[15] = bf0[15];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[3], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[2], range);
        bf1[2] = T.Clamp(bf0[1] - bf0[2], range);
        bf1[3] = T.Clamp(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = T.Clamp(bf0[8] + bf0[11], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[10], range);
        bf1[10] = T.Clamp(bf0[9] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[8] - bf0[11], range);
        bf1[12] = T.Clamp(-bf0[12] + bf0[15], range);
        bf1[13] = T.Clamp(-bf0[13] + bf0[14], range);
        bf1[14] = T.Clamp(bf0[13] + bf0[14], range);
        bf1[15] = T.Clamp(bf0[12] + bf0[15], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.Clamp(bf0[0] + bf0[7], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[6], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[5], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[4], range);
        bf1[4] = T.Clamp(bf0[3] - bf0[4], range);
        bf1[5] = T.Clamp(bf0[2] - bf0[5], range);
        bf1[6] = T.Clamp(bf0[1] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[0] - bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[13] = T.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[15], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[14], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[13], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[12], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[11], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[10], range);
        bf1[6] = T.Clamp(bf0[6] + bf0[9], range);
        bf1[7] = T.Clamp(bf0[7] + bf0[8], range);
        bf1[8] = T.Clamp(bf0[7] - bf0[8], range);
        bf1[9] = T.Clamp(bf0[6] - bf0[9], range);
        bf1[10] = T.Clamp(bf0[5] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[4] - bf0[11], range);
        bf1[12] = T.Clamp(bf0[3] - bf0[12], range);
        bf1[13] = T.Clamp(bf0[2] - bf0[13], range);
        bf1[14] = T.Clamp(bf0[1] - bf0[14], range);
        bf1[15] = T.Clamp(bf0[0] - bf0[15], range);
    }

    // av1_idct32.
    private static void Dct32<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[32];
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
        bf1[16] = T.HalfBtf(cospi[62], bf0[16], -cospi[2], bf0[31], cosBit);
        bf1[17] = T.HalfBtf(cospi[30], bf0[17], -cospi[34], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(cospi[46], bf0[18], -cospi[18], bf0[29], cosBit);
        bf1[19] = T.HalfBtf(cospi[14], bf0[19], -cospi[50], bf0[28], cosBit);
        bf1[20] = T.HalfBtf(cospi[54], bf0[20], -cospi[10], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(cospi[22], bf0[21], -cospi[42], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(cospi[38], bf0[22], -cospi[26], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(cospi[6], bf0[23], -cospi[58], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[58], bf0[23], cospi[6], bf0[24], cosBit);
        bf1[25] = T.HalfBtf(cospi[26], bf0[22], cospi[38], bf0[25], cosBit);
        bf1[26] = T.HalfBtf(cospi[42], bf0[21], cospi[22], bf0[26], cosBit);
        bf1[27] = T.HalfBtf(cospi[10], bf0[20], cospi[54], bf0[27], cosBit);
        bf1[28] = T.HalfBtf(cospi[50], bf0[19], cospi[14], bf0[28], cosBit);
        bf1[29] = T.HalfBtf(cospi[18], bf0[18], cospi[46], bf0[29], cosBit);
        bf1[30] = T.HalfBtf(cospi[34], bf0[17], cospi[30], bf0[30], cosBit);
        bf1[31] = T.HalfBtf(cospi[2], bf0[16], cospi[62], bf0[31], cosBit);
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
        bf1[8] = T.HalfBtf(cospi[60], bf0[8], -cospi[4], bf0[15], cosBit);
        bf1[9] = T.HalfBtf(cospi[28], bf0[9], -cospi[36], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(cospi[44], bf0[10], -cospi[20], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(cospi[12], bf0[11], -cospi[52], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[52], bf0[11], cospi[12], bf0[12], cosBit);
        bf1[13] = T.HalfBtf(cospi[20], bf0[10], cospi[44], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(cospi[36], bf0[9], cospi[28], bf0[14], cosBit);
        bf1[15] = T.HalfBtf(cospi[4], bf0[8], cospi[60], bf0[15], cosBit);
        bf1[16] = T.Clamp(bf0[16] + bf0[17], range);
        bf1[17] = T.Clamp(bf0[16] - bf0[17], range);
        bf1[18] = T.Clamp(-bf0[18] + bf0[19], range);
        bf1[19] = T.Clamp(bf0[18] + bf0[19], range);
        bf1[20] = T.Clamp(bf0[20] + bf0[21], range);
        bf1[21] = T.Clamp(bf0[20] - bf0[21], range);
        bf1[22] = T.Clamp(-bf0[22] + bf0[23], range);
        bf1[23] = T.Clamp(bf0[22] + bf0[23], range);
        bf1[24] = T.Clamp(bf0[24] + bf0[25], range);
        bf1[25] = T.Clamp(bf0[24] - bf0[25], range);
        bf1[26] = T.Clamp(-bf0[26] + bf0[27], range);
        bf1[27] = T.Clamp(bf0[26] + bf0[27], range);
        bf1[28] = T.Clamp(bf0[28] + bf0[29], range);
        bf1[29] = T.Clamp(bf0[28] - bf0[29], range);
        bf1[30] = T.Clamp(-bf0[30] + bf0[31], range);
        bf1[31] = T.Clamp(bf0[30] + bf0[31], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = T.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf1[8] = T.Clamp(bf0[8] + bf0[9], range);
        bf1[9] = T.Clamp(bf0[8] - bf0[9], range);
        bf1[10] = T.Clamp(-bf0[10] + bf0[11], range);
        bf1[11] = T.Clamp(bf0[10] + bf0[11], range);
        bf1[12] = T.Clamp(bf0[12] + bf0[13], range);
        bf1[13] = T.Clamp(bf0[12] - bf0[13], range);
        bf1[14] = T.Clamp(-bf0[14] + bf0[15], range);
        bf1[15] = T.Clamp(bf0[14] + bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = T.HalfBtf(-cospi[8], bf0[17], cospi[56], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(-cospi[56], bf0[18], -cospi[8], bf0[29], cosBit);
        bf1[19] = bf0[19];
        bf1[20] = bf0[20];
        bf1[21] = T.HalfBtf(-cospi[40], bf0[21], cospi[24], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[24], bf0[22], -cospi[40], bf0[25], cosBit);
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = T.HalfBtf(-cospi[40], bf0[22], cospi[24], bf0[25], cosBit);
        bf1[26] = T.HalfBtf(cospi[24], bf0[21], cospi[40], bf0[26], cosBit);
        bf1[27] = bf0[27];
        bf1[28] = bf0[28];
        bf1[29] = T.HalfBtf(-cospi[8], bf0[18], cospi[56], bf0[29], cosBit);
        bf1[30] = T.HalfBtf(cospi[56], bf0[17], cospi[8], bf0[30], cosBit);
        bf1[31] = bf0[31];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = T.Clamp(bf0[4] + bf0[5], range);
        bf1[5] = T.Clamp(bf0[4] - bf0[5], range);
        bf1[6] = T.Clamp(-bf0[6] + bf0[7], range);
        bf1[7] = T.Clamp(bf0[6] + bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = T.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = T.HalfBtf(-cospi[16], bf0[10], cospi[48], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(cospi[48], bf0[9], cospi[16], bf0[14], cosBit);
        bf1[15] = bf0[15];
        bf1[16] = T.Clamp(bf0[16] + bf0[19], range);
        bf1[17] = T.Clamp(bf0[17] + bf0[18], range);
        bf1[18] = T.Clamp(bf0[17] - bf0[18], range);
        bf1[19] = T.Clamp(bf0[16] - bf0[19], range);
        bf1[20] = T.Clamp(-bf0[20] + bf0[23], range);
        bf1[21] = T.Clamp(-bf0[21] + bf0[22], range);
        bf1[22] = T.Clamp(bf0[21] + bf0[22], range);
        bf1[23] = T.Clamp(bf0[20] + bf0[23], range);
        bf1[24] = T.Clamp(bf0[24] + bf0[27], range);
        bf1[25] = T.Clamp(bf0[25] + bf0[26], range);
        bf1[26] = T.Clamp(bf0[25] - bf0[26], range);
        bf1[27] = T.Clamp(bf0[24] - bf0[27], range);
        bf1[28] = T.Clamp(-bf0[28] + bf0[31], range);
        bf1[29] = T.Clamp(-bf0[29] + bf0[30], range);
        bf1[30] = T.Clamp(bf0[29] + bf0[30], range);
        bf1[31] = T.Clamp(bf0[28] + bf0[31], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.Clamp(bf0[0] + bf0[3], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[2], range);
        bf1[2] = T.Clamp(bf0[1] - bf0[2], range);
        bf1[3] = T.Clamp(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = T.Clamp(bf0[8] + bf0[11], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[10], range);
        bf1[10] = T.Clamp(bf0[9] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[8] - bf0[11], range);
        bf1[12] = T.Clamp(-bf0[12] + bf0[15], range);
        bf1[13] = T.Clamp(-bf0[13] + bf0[14], range);
        bf1[14] = T.Clamp(bf0[13] + bf0[14], range);
        bf1[15] = T.Clamp(bf0[12] + bf0[15], range);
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
        bf1[26] = T.HalfBtf(-cospi[16], bf0[21], cospi[48], bf0[26], cosBit);
        bf1[27] = T.HalfBtf(-cospi[16], bf0[20], cospi[48], bf0[27], cosBit);
        bf1[28] = T.HalfBtf(cospi[48], bf0[19], cospi[16], bf0[28], cosBit);
        bf1[29] = T.HalfBtf(cospi[48], bf0[18], cospi[16], bf0[29], cosBit);
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[7], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[6], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[5], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[4], range);
        bf1[4] = T.Clamp(bf0[3] - bf0[4], range);
        bf1[5] = T.Clamp(bf0[2] - bf0[5], range);
        bf1[6] = T.Clamp(bf0[1] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[0] - bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[13] = T.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = T.Clamp(bf0[16] + bf0[23], range);
        bf1[17] = T.Clamp(bf0[17] + bf0[22], range);
        bf1[18] = T.Clamp(bf0[18] + bf0[21], range);
        bf1[19] = T.Clamp(bf0[19] + bf0[20], range);
        bf1[20] = T.Clamp(bf0[19] - bf0[20], range);
        bf1[21] = T.Clamp(bf0[18] - bf0[21], range);
        bf1[22] = T.Clamp(bf0[17] - bf0[22], range);
        bf1[23] = T.Clamp(bf0[16] - bf0[23], range);
        bf1[24] = T.Clamp(-bf0[24] + bf0[31], range);
        bf1[25] = T.Clamp(-bf0[25] + bf0[30], range);
        bf1[26] = T.Clamp(-bf0[26] + bf0[29], range);
        bf1[27] = T.Clamp(-bf0[27] + bf0[28], range);
        bf1[28] = T.Clamp(bf0[27] + bf0[28], range);
        bf1[29] = T.Clamp(bf0[26] + bf0[29], range);
        bf1[30] = T.Clamp(bf0[25] + bf0[30], range);
        bf1[31] = T.Clamp(bf0[24] + bf0[31], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.Clamp(bf0[0] + bf0[15], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[14], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[13], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[12], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[11], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[10], range);
        bf1[6] = T.Clamp(bf0[6] + bf0[9], range);
        bf1[7] = T.Clamp(bf0[7] + bf0[8], range);
        bf1[8] = T.Clamp(bf0[7] - bf0[8], range);
        bf1[9] = T.Clamp(bf0[6] - bf0[9], range);
        bf1[10] = T.Clamp(bf0[5] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[4] - bf0[11], range);
        bf1[12] = T.Clamp(bf0[3] - bf0[12], range);
        bf1[13] = T.Clamp(bf0[2] - bf0[13], range);
        bf1[14] = T.Clamp(bf0[1] - bf0[14], range);
        bf1[15] = T.Clamp(bf0[0] - bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = bf0[18];
        bf1[19] = bf0[19];
        bf1[20] = T.HalfBtf(-cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(-cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(-cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[25] = T.HalfBtf(cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[26] = T.HalfBtf(cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[27] = T.HalfBtf(cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[28] = bf0[28];
        bf1[29] = bf0[29];
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[31], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[30], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[29], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[28], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[27], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[26], range);
        bf1[6] = T.Clamp(bf0[6] + bf0[25], range);
        bf1[7] = T.Clamp(bf0[7] + bf0[24], range);
        bf1[8] = T.Clamp(bf0[8] + bf0[23], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[22], range);
        bf1[10] = T.Clamp(bf0[10] + bf0[21], range);
        bf1[11] = T.Clamp(bf0[11] + bf0[20], range);
        bf1[12] = T.Clamp(bf0[12] + bf0[19], range);
        bf1[13] = T.Clamp(bf0[13] + bf0[18], range);
        bf1[14] = T.Clamp(bf0[14] + bf0[17], range);
        bf1[15] = T.Clamp(bf0[15] + bf0[16], range);
        bf1[16] = T.Clamp(bf0[15] - bf0[16], range);
        bf1[17] = T.Clamp(bf0[14] - bf0[17], range);
        bf1[18] = T.Clamp(bf0[13] - bf0[18], range);
        bf1[19] = T.Clamp(bf0[12] - bf0[19], range);
        bf1[20] = T.Clamp(bf0[11] - bf0[20], range);
        bf1[21] = T.Clamp(bf0[10] - bf0[21], range);
        bf1[22] = T.Clamp(bf0[9] - bf0[22], range);
        bf1[23] = T.Clamp(bf0[8] - bf0[23], range);
        bf1[24] = T.Clamp(bf0[7] - bf0[24], range);
        bf1[25] = T.Clamp(bf0[6] - bf0[25], range);
        bf1[26] = T.Clamp(bf0[5] - bf0[26], range);
        bf1[27] = T.Clamp(bf0[4] - bf0[27], range);
        bf1[28] = T.Clamp(bf0[3] - bf0[28], range);
        bf1[29] = T.Clamp(bf0[2] - bf0[29], range);
        bf1[30] = T.Clamp(bf0[1] - bf0[30], range);
        bf1[31] = T.Clamp(bf0[0] - bf0[31], range);
    }

    // av1_iadst4.
    // Each output of av1_iadst4 as one 64-bit sum over the inputs: the same integers as its stepwise long sums.
    private static void Adst4<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit)
        where T : unmanaged, ITransformLane<T>
    {
        int bit = cosBit;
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
    private static void Adst8<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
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
        bf1[4] = T.HalfBtf(cospi[16], bf0[4], cospi[48], bf0[5], cosBit);
        bf1[5] = T.HalfBtf(cospi[48], bf0[4], -cospi[16], bf0[5], cosBit);
        bf1[6] = T.HalfBtf(-cospi[48], bf0[6], cospi[16], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[16], bf0[6], cospi[48], bf0[7], cosBit);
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
        bf1[2] = T.HalfBtf(cospi[32], bf0[2], cospi[32], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[32], bf0[2], -cospi[32], bf0[3], cosBit);
        bf1[4] = bf0[4];
        bf1[5] = bf0[5];
        bf1[6] = T.HalfBtf(cospi[32], bf0[6], cospi[32], bf0[7], cosBit);
        bf1[7] = T.HalfBtf(cospi[32], bf0[6], -cospi[32], bf0[7], cosBit);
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
    private static void Adst16<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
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

    // av1_idct64.
    private static void Dct64<T>(ReadOnlySpan<T> input, Span<T> output, int cosBit, int range)
        where T : unmanaged, ITransformLane<T>
    {
        ReadOnlySpan<int> cospi = TransformMath.CosPi(cosBit);
        scoped Span<T> bf0,
            bf1;
        Span<T> step = stackalloc T[64];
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
        bf1[32] = T.HalfBtf(cospi[63], bf0[32], -cospi[1], bf0[63], cosBit);
        bf1[33] = T.HalfBtf(cospi[31], bf0[33], -cospi[33], bf0[62], cosBit);
        bf1[34] = T.HalfBtf(cospi[47], bf0[34], -cospi[17], bf0[61], cosBit);
        bf1[35] = T.HalfBtf(cospi[15], bf0[35], -cospi[49], bf0[60], cosBit);
        bf1[36] = T.HalfBtf(cospi[55], bf0[36], -cospi[9], bf0[59], cosBit);
        bf1[37] = T.HalfBtf(cospi[23], bf0[37], -cospi[41], bf0[58], cosBit);
        bf1[38] = T.HalfBtf(cospi[39], bf0[38], -cospi[25], bf0[57], cosBit);
        bf1[39] = T.HalfBtf(cospi[7], bf0[39], -cospi[57], bf0[56], cosBit);
        bf1[40] = T.HalfBtf(cospi[59], bf0[40], -cospi[5], bf0[55], cosBit);
        bf1[41] = T.HalfBtf(cospi[27], bf0[41], -cospi[37], bf0[54], cosBit);
        bf1[42] = T.HalfBtf(cospi[43], bf0[42], -cospi[21], bf0[53], cosBit);
        bf1[43] = T.HalfBtf(cospi[11], bf0[43], -cospi[53], bf0[52], cosBit);
        bf1[44] = T.HalfBtf(cospi[51], bf0[44], -cospi[13], bf0[51], cosBit);
        bf1[45] = T.HalfBtf(cospi[19], bf0[45], -cospi[45], bf0[50], cosBit);
        bf1[46] = T.HalfBtf(cospi[35], bf0[46], -cospi[29], bf0[49], cosBit);
        bf1[47] = T.HalfBtf(cospi[3], bf0[47], -cospi[61], bf0[48], cosBit);
        bf1[48] = T.HalfBtf(cospi[61], bf0[47], cospi[3], bf0[48], cosBit);
        bf1[49] = T.HalfBtf(cospi[29], bf0[46], cospi[35], bf0[49], cosBit);
        bf1[50] = T.HalfBtf(cospi[45], bf0[45], cospi[19], bf0[50], cosBit);
        bf1[51] = T.HalfBtf(cospi[13], bf0[44], cospi[51], bf0[51], cosBit);
        bf1[52] = T.HalfBtf(cospi[53], bf0[43], cospi[11], bf0[52], cosBit);
        bf1[53] = T.HalfBtf(cospi[21], bf0[42], cospi[43], bf0[53], cosBit);
        bf1[54] = T.HalfBtf(cospi[37], bf0[41], cospi[27], bf0[54], cosBit);
        bf1[55] = T.HalfBtf(cospi[5], bf0[40], cospi[59], bf0[55], cosBit);
        bf1[56] = T.HalfBtf(cospi[57], bf0[39], cospi[7], bf0[56], cosBit);
        bf1[57] = T.HalfBtf(cospi[25], bf0[38], cospi[39], bf0[57], cosBit);
        bf1[58] = T.HalfBtf(cospi[41], bf0[37], cospi[23], bf0[58], cosBit);
        bf1[59] = T.HalfBtf(cospi[9], bf0[36], cospi[55], bf0[59], cosBit);
        bf1[60] = T.HalfBtf(cospi[49], bf0[35], cospi[15], bf0[60], cosBit);
        bf1[61] = T.HalfBtf(cospi[17], bf0[34], cospi[47], bf0[61], cosBit);
        bf1[62] = T.HalfBtf(cospi[33], bf0[33], cospi[31], bf0[62], cosBit);
        bf1[63] = T.HalfBtf(cospi[1], bf0[32], cospi[63], bf0[63], cosBit);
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
        bf1[16] = T.HalfBtf(cospi[62], bf0[16], -cospi[2], bf0[31], cosBit);
        bf1[17] = T.HalfBtf(cospi[30], bf0[17], -cospi[34], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(cospi[46], bf0[18], -cospi[18], bf0[29], cosBit);
        bf1[19] = T.HalfBtf(cospi[14], bf0[19], -cospi[50], bf0[28], cosBit);
        bf1[20] = T.HalfBtf(cospi[54], bf0[20], -cospi[10], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(cospi[22], bf0[21], -cospi[42], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(cospi[38], bf0[22], -cospi[26], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(cospi[6], bf0[23], -cospi[58], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[58], bf0[23], cospi[6], bf0[24], cosBit);
        bf1[25] = T.HalfBtf(cospi[26], bf0[22], cospi[38], bf0[25], cosBit);
        bf1[26] = T.HalfBtf(cospi[42], bf0[21], cospi[22], bf0[26], cosBit);
        bf1[27] = T.HalfBtf(cospi[10], bf0[20], cospi[54], bf0[27], cosBit);
        bf1[28] = T.HalfBtf(cospi[50], bf0[19], cospi[14], bf0[28], cosBit);
        bf1[29] = T.HalfBtf(cospi[18], bf0[18], cospi[46], bf0[29], cosBit);
        bf1[30] = T.HalfBtf(cospi[34], bf0[17], cospi[30], bf0[30], cosBit);
        bf1[31] = T.HalfBtf(cospi[2], bf0[16], cospi[62], bf0[31], cosBit);
        bf1[32] = T.Clamp(bf0[32] + bf0[33], range);
        bf1[33] = T.Clamp(bf0[32] - bf0[33], range);
        bf1[34] = T.Clamp(-bf0[34] + bf0[35], range);
        bf1[35] = T.Clamp(bf0[34] + bf0[35], range);
        bf1[36] = T.Clamp(bf0[36] + bf0[37], range);
        bf1[37] = T.Clamp(bf0[36] - bf0[37], range);
        bf1[38] = T.Clamp(-bf0[38] + bf0[39], range);
        bf1[39] = T.Clamp(bf0[38] + bf0[39], range);
        bf1[40] = T.Clamp(bf0[40] + bf0[41], range);
        bf1[41] = T.Clamp(bf0[40] - bf0[41], range);
        bf1[42] = T.Clamp(-bf0[42] + bf0[43], range);
        bf1[43] = T.Clamp(bf0[42] + bf0[43], range);
        bf1[44] = T.Clamp(bf0[44] + bf0[45], range);
        bf1[45] = T.Clamp(bf0[44] - bf0[45], range);
        bf1[46] = T.Clamp(-bf0[46] + bf0[47], range);
        bf1[47] = T.Clamp(bf0[46] + bf0[47], range);
        bf1[48] = T.Clamp(bf0[48] + bf0[49], range);
        bf1[49] = T.Clamp(bf0[48] - bf0[49], range);
        bf1[50] = T.Clamp(-bf0[50] + bf0[51], range);
        bf1[51] = T.Clamp(bf0[50] + bf0[51], range);
        bf1[52] = T.Clamp(bf0[52] + bf0[53], range);
        bf1[53] = T.Clamp(bf0[52] - bf0[53], range);
        bf1[54] = T.Clamp(-bf0[54] + bf0[55], range);
        bf1[55] = T.Clamp(bf0[54] + bf0[55], range);
        bf1[56] = T.Clamp(bf0[56] + bf0[57], range);
        bf1[57] = T.Clamp(bf0[56] - bf0[57], range);
        bf1[58] = T.Clamp(-bf0[58] + bf0[59], range);
        bf1[59] = T.Clamp(bf0[58] + bf0[59], range);
        bf1[60] = T.Clamp(bf0[60] + bf0[61], range);
        bf1[61] = T.Clamp(bf0[60] - bf0[61], range);
        bf1[62] = T.Clamp(-bf0[62] + bf0[63], range);
        bf1[63] = T.Clamp(bf0[62] + bf0[63], range);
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
        bf1[8] = T.HalfBtf(cospi[60], bf0[8], -cospi[4], bf0[15], cosBit);
        bf1[9] = T.HalfBtf(cospi[28], bf0[9], -cospi[36], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(cospi[44], bf0[10], -cospi[20], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(cospi[12], bf0[11], -cospi[52], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[52], bf0[11], cospi[12], bf0[12], cosBit);
        bf1[13] = T.HalfBtf(cospi[20], bf0[10], cospi[44], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(cospi[36], bf0[9], cospi[28], bf0[14], cosBit);
        bf1[15] = T.HalfBtf(cospi[4], bf0[8], cospi[60], bf0[15], cosBit);
        bf1[16] = T.Clamp(bf0[16] + bf0[17], range);
        bf1[17] = T.Clamp(bf0[16] - bf0[17], range);
        bf1[18] = T.Clamp(-bf0[18] + bf0[19], range);
        bf1[19] = T.Clamp(bf0[18] + bf0[19], range);
        bf1[20] = T.Clamp(bf0[20] + bf0[21], range);
        bf1[21] = T.Clamp(bf0[20] - bf0[21], range);
        bf1[22] = T.Clamp(-bf0[22] + bf0[23], range);
        bf1[23] = T.Clamp(bf0[22] + bf0[23], range);
        bf1[24] = T.Clamp(bf0[24] + bf0[25], range);
        bf1[25] = T.Clamp(bf0[24] - bf0[25], range);
        bf1[26] = T.Clamp(-bf0[26] + bf0[27], range);
        bf1[27] = T.Clamp(bf0[26] + bf0[27], range);
        bf1[28] = T.Clamp(bf0[28] + bf0[29], range);
        bf1[29] = T.Clamp(bf0[28] - bf0[29], range);
        bf1[30] = T.Clamp(-bf0[30] + bf0[31], range);
        bf1[31] = T.Clamp(bf0[30] + bf0[31], range);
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
        bf1[49] = T.HalfBtf(-cospi[52], bf0[46], cospi[12], bf0[49], cosBit);
        bf1[50] = T.HalfBtf(cospi[12], bf0[45], cospi[52], bf0[50], cosBit);
        bf1[51] = bf0[51];
        bf1[52] = bf0[52];
        bf1[53] = T.HalfBtf(-cospi[20], bf0[42], cospi[44], bf0[53], cosBit);
        bf1[54] = T.HalfBtf(cospi[44], bf0[41], cospi[20], bf0[54], cosBit);
        bf1[55] = bf0[55];
        bf1[56] = bf0[56];
        bf1[57] = T.HalfBtf(-cospi[36], bf0[38], cospi[28], bf0[57], cosBit);
        bf1[58] = T.HalfBtf(cospi[28], bf0[37], cospi[36], bf0[58], cosBit);
        bf1[59] = bf0[59];
        bf1[60] = bf0[60];
        bf1[61] = T.HalfBtf(-cospi[4], bf0[34], cospi[60], bf0[61], cosBit);
        bf1[62] = T.HalfBtf(cospi[60], bf0[33], cospi[4], bf0[62], cosBit);
        bf1[63] = bf0[63];
        bf0 = step;
        bf1 = output;
        bf1[0] = bf0[0];
        bf1[1] = bf0[1];
        bf1[2] = bf0[2];
        bf1[3] = bf0[3];
        bf1[4] = T.HalfBtf(cospi[56], bf0[4], -cospi[8], bf0[7], cosBit);
        bf1[5] = T.HalfBtf(cospi[24], bf0[5], -cospi[40], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[40], bf0[5], cospi[24], bf0[6], cosBit);
        bf1[7] = T.HalfBtf(cospi[8], bf0[4], cospi[56], bf0[7], cosBit);
        bf1[8] = T.Clamp(bf0[8] + bf0[9], range);
        bf1[9] = T.Clamp(bf0[8] - bf0[9], range);
        bf1[10] = T.Clamp(-bf0[10] + bf0[11], range);
        bf1[11] = T.Clamp(bf0[10] + bf0[11], range);
        bf1[12] = T.Clamp(bf0[12] + bf0[13], range);
        bf1[13] = T.Clamp(bf0[12] - bf0[13], range);
        bf1[14] = T.Clamp(-bf0[14] + bf0[15], range);
        bf1[15] = T.Clamp(bf0[14] + bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = T.HalfBtf(-cospi[8], bf0[17], cospi[56], bf0[30], cosBit);
        bf1[18] = T.HalfBtf(-cospi[56], bf0[18], -cospi[8], bf0[29], cosBit);
        bf1[19] = bf0[19];
        bf1[20] = bf0[20];
        bf1[21] = T.HalfBtf(-cospi[40], bf0[21], cospi[24], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[24], bf0[22], -cospi[40], bf0[25], cosBit);
        bf1[23] = bf0[23];
        bf1[24] = bf0[24];
        bf1[25] = T.HalfBtf(-cospi[40], bf0[22], cospi[24], bf0[25], cosBit);
        bf1[26] = T.HalfBtf(cospi[24], bf0[21], cospi[40], bf0[26], cosBit);
        bf1[27] = bf0[27];
        bf1[28] = bf0[28];
        bf1[29] = T.HalfBtf(-cospi[8], bf0[18], cospi[56], bf0[29], cosBit);
        bf1[30] = T.HalfBtf(cospi[56], bf0[17], cospi[8], bf0[30], cosBit);
        bf1[31] = bf0[31];
        bf1[32] = T.Clamp(bf0[32] + bf0[35], range);
        bf1[33] = T.Clamp(bf0[33] + bf0[34], range);
        bf1[34] = T.Clamp(bf0[33] - bf0[34], range);
        bf1[35] = T.Clamp(bf0[32] - bf0[35], range);
        bf1[36] = T.Clamp(-bf0[36] + bf0[39], range);
        bf1[37] = T.Clamp(-bf0[37] + bf0[38], range);
        bf1[38] = T.Clamp(bf0[37] + bf0[38], range);
        bf1[39] = T.Clamp(bf0[36] + bf0[39], range);
        bf1[40] = T.Clamp(bf0[40] + bf0[43], range);
        bf1[41] = T.Clamp(bf0[41] + bf0[42], range);
        bf1[42] = T.Clamp(bf0[41] - bf0[42], range);
        bf1[43] = T.Clamp(bf0[40] - bf0[43], range);
        bf1[44] = T.Clamp(-bf0[44] + bf0[47], range);
        bf1[45] = T.Clamp(-bf0[45] + bf0[46], range);
        bf1[46] = T.Clamp(bf0[45] + bf0[46], range);
        bf1[47] = T.Clamp(bf0[44] + bf0[47], range);
        bf1[48] = T.Clamp(bf0[48] + bf0[51], range);
        bf1[49] = T.Clamp(bf0[49] + bf0[50], range);
        bf1[50] = T.Clamp(bf0[49] - bf0[50], range);
        bf1[51] = T.Clamp(bf0[48] - bf0[51], range);
        bf1[52] = T.Clamp(-bf0[52] + bf0[55], range);
        bf1[53] = T.Clamp(-bf0[53] + bf0[54], range);
        bf1[54] = T.Clamp(bf0[53] + bf0[54], range);
        bf1[55] = T.Clamp(bf0[52] + bf0[55], range);
        bf1[56] = T.Clamp(bf0[56] + bf0[59], range);
        bf1[57] = T.Clamp(bf0[57] + bf0[58], range);
        bf1[58] = T.Clamp(bf0[57] - bf0[58], range);
        bf1[59] = T.Clamp(bf0[56] - bf0[59], range);
        bf1[60] = T.Clamp(-bf0[60] + bf0[63], range);
        bf1[61] = T.Clamp(-bf0[61] + bf0[62], range);
        bf1[62] = T.Clamp(bf0[61] + bf0[62], range);
        bf1[63] = T.Clamp(bf0[60] + bf0[63], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.HalfBtf(cospi[32], bf0[0], cospi[32], bf0[1], cosBit);
        bf1[1] = T.HalfBtf(cospi[32], bf0[0], -cospi[32], bf0[1], cosBit);
        bf1[2] = T.HalfBtf(cospi[48], bf0[2], -cospi[16], bf0[3], cosBit);
        bf1[3] = T.HalfBtf(cospi[16], bf0[2], cospi[48], bf0[3], cosBit);
        bf1[4] = T.Clamp(bf0[4] + bf0[5], range);
        bf1[5] = T.Clamp(bf0[4] - bf0[5], range);
        bf1[6] = T.Clamp(-bf0[6] + bf0[7], range);
        bf1[7] = T.Clamp(bf0[6] + bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = T.HalfBtf(-cospi[16], bf0[9], cospi[48], bf0[14], cosBit);
        bf1[10] = T.HalfBtf(-cospi[48], bf0[10], -cospi[16], bf0[13], cosBit);
        bf1[11] = bf0[11];
        bf1[12] = bf0[12];
        bf1[13] = T.HalfBtf(-cospi[16], bf0[10], cospi[48], bf0[13], cosBit);
        bf1[14] = T.HalfBtf(cospi[48], bf0[9], cospi[16], bf0[14], cosBit);
        bf1[15] = bf0[15];
        bf1[16] = T.Clamp(bf0[16] + bf0[19], range);
        bf1[17] = T.Clamp(bf0[17] + bf0[18], range);
        bf1[18] = T.Clamp(bf0[17] - bf0[18], range);
        bf1[19] = T.Clamp(bf0[16] - bf0[19], range);
        bf1[20] = T.Clamp(-bf0[20] + bf0[23], range);
        bf1[21] = T.Clamp(-bf0[21] + bf0[22], range);
        bf1[22] = T.Clamp(bf0[21] + bf0[22], range);
        bf1[23] = T.Clamp(bf0[20] + bf0[23], range);
        bf1[24] = T.Clamp(bf0[24] + bf0[27], range);
        bf1[25] = T.Clamp(bf0[25] + bf0[26], range);
        bf1[26] = T.Clamp(bf0[25] - bf0[26], range);
        bf1[27] = T.Clamp(bf0[24] - bf0[27], range);
        bf1[28] = T.Clamp(-bf0[28] + bf0[31], range);
        bf1[29] = T.Clamp(-bf0[29] + bf0[30], range);
        bf1[30] = T.Clamp(bf0[29] + bf0[30], range);
        bf1[31] = T.Clamp(bf0[28] + bf0[31], range);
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
        bf1[50] = T.HalfBtf(-cospi[40], bf0[45], cospi[24], bf0[50], cosBit);
        bf1[51] = T.HalfBtf(-cospi[40], bf0[44], cospi[24], bf0[51], cosBit);
        bf1[52] = T.HalfBtf(cospi[24], bf0[43], cospi[40], bf0[52], cosBit);
        bf1[53] = T.HalfBtf(cospi[24], bf0[42], cospi[40], bf0[53], cosBit);
        bf1[54] = bf0[54];
        bf1[55] = bf0[55];
        bf1[56] = bf0[56];
        bf1[57] = bf0[57];
        bf1[58] = T.HalfBtf(-cospi[8], bf0[37], cospi[56], bf0[58], cosBit);
        bf1[59] = T.HalfBtf(-cospi[8], bf0[36], cospi[56], bf0[59], cosBit);
        bf1[60] = T.HalfBtf(cospi[56], bf0[35], cospi[8], bf0[60], cosBit);
        bf1[61] = T.HalfBtf(cospi[56], bf0[34], cospi[8], bf0[61], cosBit);
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[3], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[2], range);
        bf1[2] = T.Clamp(bf0[1] - bf0[2], range);
        bf1[3] = T.Clamp(bf0[0] - bf0[3], range);
        bf1[4] = bf0[4];
        bf1[5] = T.HalfBtf(-cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[6] = T.HalfBtf(cospi[32], bf0[5], cospi[32], bf0[6], cosBit);
        bf1[7] = bf0[7];
        bf1[8] = T.Clamp(bf0[8] + bf0[11], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[10], range);
        bf1[10] = T.Clamp(bf0[9] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[8] - bf0[11], range);
        bf1[12] = T.Clamp(-bf0[12] + bf0[15], range);
        bf1[13] = T.Clamp(-bf0[13] + bf0[14], range);
        bf1[14] = T.Clamp(bf0[13] + bf0[14], range);
        bf1[15] = T.Clamp(bf0[12] + bf0[15], range);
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
        bf1[26] = T.HalfBtf(-cospi[16], bf0[21], cospi[48], bf0[26], cosBit);
        bf1[27] = T.HalfBtf(-cospi[16], bf0[20], cospi[48], bf0[27], cosBit);
        bf1[28] = T.HalfBtf(cospi[48], bf0[19], cospi[16], bf0[28], cosBit);
        bf1[29] = T.HalfBtf(cospi[48], bf0[18], cospi[16], bf0[29], cosBit);
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf1[32] = T.Clamp(bf0[32] + bf0[39], range);
        bf1[33] = T.Clamp(bf0[33] + bf0[38], range);
        bf1[34] = T.Clamp(bf0[34] + bf0[37], range);
        bf1[35] = T.Clamp(bf0[35] + bf0[36], range);
        bf1[36] = T.Clamp(bf0[35] - bf0[36], range);
        bf1[37] = T.Clamp(bf0[34] - bf0[37], range);
        bf1[38] = T.Clamp(bf0[33] - bf0[38], range);
        bf1[39] = T.Clamp(bf0[32] - bf0[39], range);
        bf1[40] = T.Clamp(-bf0[40] + bf0[47], range);
        bf1[41] = T.Clamp(-bf0[41] + bf0[46], range);
        bf1[42] = T.Clamp(-bf0[42] + bf0[45], range);
        bf1[43] = T.Clamp(-bf0[43] + bf0[44], range);
        bf1[44] = T.Clamp(bf0[43] + bf0[44], range);
        bf1[45] = T.Clamp(bf0[42] + bf0[45], range);
        bf1[46] = T.Clamp(bf0[41] + bf0[46], range);
        bf1[47] = T.Clamp(bf0[40] + bf0[47], range);
        bf1[48] = T.Clamp(bf0[48] + bf0[55], range);
        bf1[49] = T.Clamp(bf0[49] + bf0[54], range);
        bf1[50] = T.Clamp(bf0[50] + bf0[53], range);
        bf1[51] = T.Clamp(bf0[51] + bf0[52], range);
        bf1[52] = T.Clamp(bf0[51] - bf0[52], range);
        bf1[53] = T.Clamp(bf0[50] - bf0[53], range);
        bf1[54] = T.Clamp(bf0[49] - bf0[54], range);
        bf1[55] = T.Clamp(bf0[48] - bf0[55], range);
        bf1[56] = T.Clamp(-bf0[56] + bf0[63], range);
        bf1[57] = T.Clamp(-bf0[57] + bf0[62], range);
        bf1[58] = T.Clamp(-bf0[58] + bf0[61], range);
        bf1[59] = T.Clamp(-bf0[59] + bf0[60], range);
        bf1[60] = T.Clamp(bf0[59] + bf0[60], range);
        bf1[61] = T.Clamp(bf0[58] + bf0[61], range);
        bf1[62] = T.Clamp(bf0[57] + bf0[62], range);
        bf1[63] = T.Clamp(bf0[56] + bf0[63], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.Clamp(bf0[0] + bf0[7], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[6], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[5], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[4], range);
        bf1[4] = T.Clamp(bf0[3] - bf0[4], range);
        bf1[5] = T.Clamp(bf0[2] - bf0[5], range);
        bf1[6] = T.Clamp(bf0[1] - bf0[6], range);
        bf1[7] = T.Clamp(bf0[0] - bf0[7], range);
        bf1[8] = bf0[8];
        bf1[9] = bf0[9];
        bf1[10] = T.HalfBtf(-cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[11] = T.HalfBtf(-cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[12] = T.HalfBtf(cospi[32], bf0[11], cospi[32], bf0[12], cosBit);
        bf1[13] = T.HalfBtf(cospi[32], bf0[10], cospi[32], bf0[13], cosBit);
        bf1[14] = bf0[14];
        bf1[15] = bf0[15];
        bf1[16] = T.Clamp(bf0[16] + bf0[23], range);
        bf1[17] = T.Clamp(bf0[17] + bf0[22], range);
        bf1[18] = T.Clamp(bf0[18] + bf0[21], range);
        bf1[19] = T.Clamp(bf0[19] + bf0[20], range);
        bf1[20] = T.Clamp(bf0[19] - bf0[20], range);
        bf1[21] = T.Clamp(bf0[18] - bf0[21], range);
        bf1[22] = T.Clamp(bf0[17] - bf0[22], range);
        bf1[23] = T.Clamp(bf0[16] - bf0[23], range);
        bf1[24] = T.Clamp(-bf0[24] + bf0[31], range);
        bf1[25] = T.Clamp(-bf0[25] + bf0[30], range);
        bf1[26] = T.Clamp(-bf0[26] + bf0[29], range);
        bf1[27] = T.Clamp(-bf0[27] + bf0[28], range);
        bf1[28] = T.Clamp(bf0[27] + bf0[28], range);
        bf1[29] = T.Clamp(bf0[26] + bf0[29], range);
        bf1[30] = T.Clamp(bf0[25] + bf0[30], range);
        bf1[31] = T.Clamp(bf0[24] + bf0[31], range);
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
        bf1[52] = T.HalfBtf(-cospi[16], bf0[43], cospi[48], bf0[52], cosBit);
        bf1[53] = T.HalfBtf(-cospi[16], bf0[42], cospi[48], bf0[53], cosBit);
        bf1[54] = T.HalfBtf(-cospi[16], bf0[41], cospi[48], bf0[54], cosBit);
        bf1[55] = T.HalfBtf(-cospi[16], bf0[40], cospi[48], bf0[55], cosBit);
        bf1[56] = T.HalfBtf(cospi[48], bf0[39], cospi[16], bf0[56], cosBit);
        bf1[57] = T.HalfBtf(cospi[48], bf0[38], cospi[16], bf0[57], cosBit);
        bf1[58] = T.HalfBtf(cospi[48], bf0[37], cospi[16], bf0[58], cosBit);
        bf1[59] = T.HalfBtf(cospi[48], bf0[36], cospi[16], bf0[59], cosBit);
        bf1[60] = bf0[60];
        bf1[61] = bf0[61];
        bf1[62] = bf0[62];
        bf1[63] = bf0[63];
        bf0 = step;
        bf1 = output;
        bf1[0] = T.Clamp(bf0[0] + bf0[15], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[14], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[13], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[12], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[11], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[10], range);
        bf1[6] = T.Clamp(bf0[6] + bf0[9], range);
        bf1[7] = T.Clamp(bf0[7] + bf0[8], range);
        bf1[8] = T.Clamp(bf0[7] - bf0[8], range);
        bf1[9] = T.Clamp(bf0[6] - bf0[9], range);
        bf1[10] = T.Clamp(bf0[5] - bf0[10], range);
        bf1[11] = T.Clamp(bf0[4] - bf0[11], range);
        bf1[12] = T.Clamp(bf0[3] - bf0[12], range);
        bf1[13] = T.Clamp(bf0[2] - bf0[13], range);
        bf1[14] = T.Clamp(bf0[1] - bf0[14], range);
        bf1[15] = T.Clamp(bf0[0] - bf0[15], range);
        bf1[16] = bf0[16];
        bf1[17] = bf0[17];
        bf1[18] = bf0[18];
        bf1[19] = bf0[19];
        bf1[20] = T.HalfBtf(-cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[21] = T.HalfBtf(-cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[22] = T.HalfBtf(-cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[23] = T.HalfBtf(-cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[24] = T.HalfBtf(cospi[32], bf0[23], cospi[32], bf0[24], cosBit);
        bf1[25] = T.HalfBtf(cospi[32], bf0[22], cospi[32], bf0[25], cosBit);
        bf1[26] = T.HalfBtf(cospi[32], bf0[21], cospi[32], bf0[26], cosBit);
        bf1[27] = T.HalfBtf(cospi[32], bf0[20], cospi[32], bf0[27], cosBit);
        bf1[28] = bf0[28];
        bf1[29] = bf0[29];
        bf1[30] = bf0[30];
        bf1[31] = bf0[31];
        bf1[32] = T.Clamp(bf0[32] + bf0[47], range);
        bf1[33] = T.Clamp(bf0[33] + bf0[46], range);
        bf1[34] = T.Clamp(bf0[34] + bf0[45], range);
        bf1[35] = T.Clamp(bf0[35] + bf0[44], range);
        bf1[36] = T.Clamp(bf0[36] + bf0[43], range);
        bf1[37] = T.Clamp(bf0[37] + bf0[42], range);
        bf1[38] = T.Clamp(bf0[38] + bf0[41], range);
        bf1[39] = T.Clamp(bf0[39] + bf0[40], range);
        bf1[40] = T.Clamp(bf0[39] - bf0[40], range);
        bf1[41] = T.Clamp(bf0[38] - bf0[41], range);
        bf1[42] = T.Clamp(bf0[37] - bf0[42], range);
        bf1[43] = T.Clamp(bf0[36] - bf0[43], range);
        bf1[44] = T.Clamp(bf0[35] - bf0[44], range);
        bf1[45] = T.Clamp(bf0[34] - bf0[45], range);
        bf1[46] = T.Clamp(bf0[33] - bf0[46], range);
        bf1[47] = T.Clamp(bf0[32] - bf0[47], range);
        bf1[48] = T.Clamp(-bf0[48] + bf0[63], range);
        bf1[49] = T.Clamp(-bf0[49] + bf0[62], range);
        bf1[50] = T.Clamp(-bf0[50] + bf0[61], range);
        bf1[51] = T.Clamp(-bf0[51] + bf0[60], range);
        bf1[52] = T.Clamp(-bf0[52] + bf0[59], range);
        bf1[53] = T.Clamp(-bf0[53] + bf0[58], range);
        bf1[54] = T.Clamp(-bf0[54] + bf0[57], range);
        bf1[55] = T.Clamp(-bf0[55] + bf0[56], range);
        bf1[56] = T.Clamp(bf0[55] + bf0[56], range);
        bf1[57] = T.Clamp(bf0[54] + bf0[57], range);
        bf1[58] = T.Clamp(bf0[53] + bf0[58], range);
        bf1[59] = T.Clamp(bf0[52] + bf0[59], range);
        bf1[60] = T.Clamp(bf0[51] + bf0[60], range);
        bf1[61] = T.Clamp(bf0[50] + bf0[61], range);
        bf1[62] = T.Clamp(bf0[49] + bf0[62], range);
        bf1[63] = T.Clamp(bf0[48] + bf0[63], range);
        bf0 = output;
        bf1 = step;
        bf1[0] = T.Clamp(bf0[0] + bf0[31], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[30], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[29], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[28], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[27], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[26], range);
        bf1[6] = T.Clamp(bf0[6] + bf0[25], range);
        bf1[7] = T.Clamp(bf0[7] + bf0[24], range);
        bf1[8] = T.Clamp(bf0[8] + bf0[23], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[22], range);
        bf1[10] = T.Clamp(bf0[10] + bf0[21], range);
        bf1[11] = T.Clamp(bf0[11] + bf0[20], range);
        bf1[12] = T.Clamp(bf0[12] + bf0[19], range);
        bf1[13] = T.Clamp(bf0[13] + bf0[18], range);
        bf1[14] = T.Clamp(bf0[14] + bf0[17], range);
        bf1[15] = T.Clamp(bf0[15] + bf0[16], range);
        bf1[16] = T.Clamp(bf0[15] - bf0[16], range);
        bf1[17] = T.Clamp(bf0[14] - bf0[17], range);
        bf1[18] = T.Clamp(bf0[13] - bf0[18], range);
        bf1[19] = T.Clamp(bf0[12] - bf0[19], range);
        bf1[20] = T.Clamp(bf0[11] - bf0[20], range);
        bf1[21] = T.Clamp(bf0[10] - bf0[21], range);
        bf1[22] = T.Clamp(bf0[9] - bf0[22], range);
        bf1[23] = T.Clamp(bf0[8] - bf0[23], range);
        bf1[24] = T.Clamp(bf0[7] - bf0[24], range);
        bf1[25] = T.Clamp(bf0[6] - bf0[25], range);
        bf1[26] = T.Clamp(bf0[5] - bf0[26], range);
        bf1[27] = T.Clamp(bf0[4] - bf0[27], range);
        bf1[28] = T.Clamp(bf0[3] - bf0[28], range);
        bf1[29] = T.Clamp(bf0[2] - bf0[29], range);
        bf1[30] = T.Clamp(bf0[1] - bf0[30], range);
        bf1[31] = T.Clamp(bf0[0] - bf0[31], range);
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
        bf1[48] = T.HalfBtf(cospi[32], bf0[47], cospi[32], bf0[48], cosBit);
        bf1[49] = T.HalfBtf(cospi[32], bf0[46], cospi[32], bf0[49], cosBit);
        bf1[50] = T.HalfBtf(cospi[32], bf0[45], cospi[32], bf0[50], cosBit);
        bf1[51] = T.HalfBtf(cospi[32], bf0[44], cospi[32], bf0[51], cosBit);
        bf1[52] = T.HalfBtf(cospi[32], bf0[43], cospi[32], bf0[52], cosBit);
        bf1[53] = T.HalfBtf(cospi[32], bf0[42], cospi[32], bf0[53], cosBit);
        bf1[54] = T.HalfBtf(cospi[32], bf0[41], cospi[32], bf0[54], cosBit);
        bf1[55] = T.HalfBtf(cospi[32], bf0[40], cospi[32], bf0[55], cosBit);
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
        bf1[0] = T.Clamp(bf0[0] + bf0[63], range);
        bf1[1] = T.Clamp(bf0[1] + bf0[62], range);
        bf1[2] = T.Clamp(bf0[2] + bf0[61], range);
        bf1[3] = T.Clamp(bf0[3] + bf0[60], range);
        bf1[4] = T.Clamp(bf0[4] + bf0[59], range);
        bf1[5] = T.Clamp(bf0[5] + bf0[58], range);
        bf1[6] = T.Clamp(bf0[6] + bf0[57], range);
        bf1[7] = T.Clamp(bf0[7] + bf0[56], range);
        bf1[8] = T.Clamp(bf0[8] + bf0[55], range);
        bf1[9] = T.Clamp(bf0[9] + bf0[54], range);
        bf1[10] = T.Clamp(bf0[10] + bf0[53], range);
        bf1[11] = T.Clamp(bf0[11] + bf0[52], range);
        bf1[12] = T.Clamp(bf0[12] + bf0[51], range);
        bf1[13] = T.Clamp(bf0[13] + bf0[50], range);
        bf1[14] = T.Clamp(bf0[14] + bf0[49], range);
        bf1[15] = T.Clamp(bf0[15] + bf0[48], range);
        bf1[16] = T.Clamp(bf0[16] + bf0[47], range);
        bf1[17] = T.Clamp(bf0[17] + bf0[46], range);
        bf1[18] = T.Clamp(bf0[18] + bf0[45], range);
        bf1[19] = T.Clamp(bf0[19] + bf0[44], range);
        bf1[20] = T.Clamp(bf0[20] + bf0[43], range);
        bf1[21] = T.Clamp(bf0[21] + bf0[42], range);
        bf1[22] = T.Clamp(bf0[22] + bf0[41], range);
        bf1[23] = T.Clamp(bf0[23] + bf0[40], range);
        bf1[24] = T.Clamp(bf0[24] + bf0[39], range);
        bf1[25] = T.Clamp(bf0[25] + bf0[38], range);
        bf1[26] = T.Clamp(bf0[26] + bf0[37], range);
        bf1[27] = T.Clamp(bf0[27] + bf0[36], range);
        bf1[28] = T.Clamp(bf0[28] + bf0[35], range);
        bf1[29] = T.Clamp(bf0[29] + bf0[34], range);
        bf1[30] = T.Clamp(bf0[30] + bf0[33], range);
        bf1[31] = T.Clamp(bf0[31] + bf0[32], range);
        bf1[32] = T.Clamp(bf0[31] - bf0[32], range);
        bf1[33] = T.Clamp(bf0[30] - bf0[33], range);
        bf1[34] = T.Clamp(bf0[29] - bf0[34], range);
        bf1[35] = T.Clamp(bf0[28] - bf0[35], range);
        bf1[36] = T.Clamp(bf0[27] - bf0[36], range);
        bf1[37] = T.Clamp(bf0[26] - bf0[37], range);
        bf1[38] = T.Clamp(bf0[25] - bf0[38], range);
        bf1[39] = T.Clamp(bf0[24] - bf0[39], range);
        bf1[40] = T.Clamp(bf0[23] - bf0[40], range);
        bf1[41] = T.Clamp(bf0[22] - bf0[41], range);
        bf1[42] = T.Clamp(bf0[21] - bf0[42], range);
        bf1[43] = T.Clamp(bf0[20] - bf0[43], range);
        bf1[44] = T.Clamp(bf0[19] - bf0[44], range);
        bf1[45] = T.Clamp(bf0[18] - bf0[45], range);
        bf1[46] = T.Clamp(bf0[17] - bf0[46], range);
        bf1[47] = T.Clamp(bf0[16] - bf0[47], range);
        bf1[48] = T.Clamp(bf0[15] - bf0[48], range);
        bf1[49] = T.Clamp(bf0[14] - bf0[49], range);
        bf1[50] = T.Clamp(bf0[13] - bf0[50], range);
        bf1[51] = T.Clamp(bf0[12] - bf0[51], range);
        bf1[52] = T.Clamp(bf0[11] - bf0[52], range);
        bf1[53] = T.Clamp(bf0[10] - bf0[53], range);
        bf1[54] = T.Clamp(bf0[9] - bf0[54], range);
        bf1[55] = T.Clamp(bf0[8] - bf0[55], range);
        bf1[56] = T.Clamp(bf0[7] - bf0[56], range);
        bf1[57] = T.Clamp(bf0[6] - bf0[57], range);
        bf1[58] = T.Clamp(bf0[5] - bf0[58], range);
        bf1[59] = T.Clamp(bf0[4] - bf0[59], range);
        bf1[60] = T.Clamp(bf0[3] - bf0[60], range);
        bf1[61] = T.Clamp(bf0[2] - bf0[61], range);
        bf1[62] = T.Clamp(bf0[1] - bf0[62], range);
        bf1[63] = T.Clamp(bf0[0] - bf0[63], range);
    }
}
