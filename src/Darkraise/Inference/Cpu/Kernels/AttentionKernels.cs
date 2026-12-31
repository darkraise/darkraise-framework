using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// One head of one query row. The scores are made for four keys at a time; what is missing to four is filled with the last key,
/// whose score is then written behind the others and dropped. The values are added key after key, with a block of the head's
/// columns in registers. <see cref="CpuKernels"/> describes the parameters.
/// </summary>
internal static unsafe class AttentionKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

    [MethodImpl(Hot)]
    internal static void AttendV128(
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    ) => AttendRowsV128(false, query, keys, values, keyStride, valueStride, table, count, width, scale, scores, result);

    [MethodImpl(Hot)]
    internal static void AttendHalvesV128(
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    ) => AttendRowsV128(true, query, keys, values, keyStride, valueStride, table, count, width, scale, scores, result);

    [MethodImpl(Hot)]
    internal static void AttendV256(
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    ) => AttendRowsV256(false, query, keys, values, keyStride, valueStride, table, count, width, scale, scores, result);

    [MethodImpl(Hot)]
    internal static void AttendHalvesV256(
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    ) => AttendRowsV256(true, query, keys, values, keyStride, valueStride, table, count, width, scale, scores, result);

    [MethodImpl(Hot)]
    internal static void AttendV512(
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    ) => AttendRowsV512(false, query, keys, values, keyStride, valueStride, table, count, width, scale, scores, result);

    [MethodImpl(Hot)]
    internal static void AttendHalvesV512(
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    ) => AttendRowsV512(true, query, keys, values, keyStride, valueStride, table, count, width, scale, scores, result);

    [MethodImpl(Inline)]
    private static void AttendRowsV128(
        bool halves,
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    )
    {
        Vector128<float> scales = Vector128.Create(scale);
        for (int k = 0; k < count; k += 4)
        {
            void* a = Row(halves, keys, keyStride, table, k);
            void* b = Row(halves, keys, keyStride, table, Math.Min(k + 1, count - 1));
            void* c = Row(halves, keys, keyStride, table, Math.Min(k + 2, count - 1));
            void* d = Row(halves, keys, keyStride, table, Math.Min(k + 3, count - 1));
            Vector128<float> a0 = Vector128<float>.Zero,
                a1 = a0,
                b0 = a0,
                b1 = a0,
                c0 = a0,
                c1 = a0,
                d0 = a0,
                d1 = a0;
            int i = 0;
            for (; i <= width - 8; i += 8)
            {
                Vector128<float> q0 = Vector128.Load(query + i),
                    q1 = Vector128.Load(query + i + 4);
                a0 = Vector128.MultiplyAddEstimate(q0, LoadV128(halves, a, i), a0);
                a1 = Vector128.MultiplyAddEstimate(q1, LoadV128(halves, a, i + 4), a1);
                b0 = Vector128.MultiplyAddEstimate(q0, LoadV128(halves, b, i), b0);
                b1 = Vector128.MultiplyAddEstimate(q1, LoadV128(halves, b, i + 4), b1);
                c0 = Vector128.MultiplyAddEstimate(q0, LoadV128(halves, c, i), c0);
                c1 = Vector128.MultiplyAddEstimate(q1, LoadV128(halves, c, i + 4), c1);
                d0 = Vector128.MultiplyAddEstimate(q0, LoadV128(halves, d, i), d0);
                d1 = Vector128.MultiplyAddEstimate(q1, LoadV128(halves, d, i + 4), d1);
            }

            Vector128<float> sums = KernelMath.SumEachV128(a0 + a1, b0 + b1, c0 + c1, d0 + d1);
            (sums * scales).Store(scores + k);
            for (; i < width; i++)
            {
                float q = query[i] * scale;
                scores[k] += q * Number(halves, a, i);
                scores[k + 1] += q * Number(halves, b, i);
                scores[k + 2] += q * Number(halves, c, i);
                scores[k + 3] += q * Number(halves, d, i);
            }
        }

        float inverse = SoftmaxV128(scores, count);
        Vector128<float> factor = Vector128.Create(inverse);
        int column = 0;
        for (; column <= width - 32; column += 32)
        {
            Vector128<float> r0 = Vector128<float>.Zero,
                r1 = r0,
                r2 = r0,
                r3 = r0,
                r4 = r0,
                r5 = r0,
                r6 = r0,
                r7 = r0;
            for (int k = 0; k < count; k++)
            {
                void* v = Row(halves, values, valueStride, table, k);
                Vector128<float> score = Vector128.Create(scores[k]);
                r0 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column), r0);
                r1 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column + 4), r1);
                r2 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column + 8), r2);
                r3 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column + 12), r3);
                r4 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column + 16), r4);
                r5 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column + 20), r5);
                r6 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column + 24), r6);
                r7 = Vector128.MultiplyAddEstimate(score, LoadV128(halves, v, column + 28), r7);
            }

            (r0 * factor).Store(result + column);
            (r1 * factor).Store(result + column + 4);
            (r2 * factor).Store(result + column + 8);
            (r3 * factor).Store(result + column + 12);
            (r4 * factor).Store(result + column + 16);
            (r5 * factor).Store(result + column + 20);
            (r6 * factor).Store(result + column + 24);
            (r7 * factor).Store(result + column + 28);
        }

        for (; column <= width - 4; column += 4)
        {
            Vector128<float> r = Vector128<float>.Zero;
            for (int k = 0; k < count; k++)
                r = Vector128.MultiplyAddEstimate(
                    Vector128.Create(scores[k]),
                    LoadV128(halves, Row(halves, values, valueStride, table, k), column),
                    r
                );
            (r * factor).Store(result + column);
        }

        AddColumns(halves, values, valueStride, table, count, scores, inverse, result, column, width);
    }

    [MethodImpl(Inline)]
    private static void AttendRowsV256(
        bool halves,
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    )
    {
        Vector256<float> scales = Vector256.Create(scale);
        for (int k = 0; k < count; k += 4)
        {
            void* a = Row(halves, keys, keyStride, table, k);
            void* b = Row(halves, keys, keyStride, table, Math.Min(k + 1, count - 1));
            void* c = Row(halves, keys, keyStride, table, Math.Min(k + 2, count - 1));
            void* d = Row(halves, keys, keyStride, table, Math.Min(k + 3, count - 1));
            Vector256<float> a0 = Vector256<float>.Zero,
                a1 = a0,
                b0 = a0,
                b1 = a0,
                c0 = a0,
                c1 = a0,
                d0 = a0,
                d1 = a0;
            int i = 0;
            for (; i <= width - 16; i += 16)
            {
                Vector256<float> q0 = Avx.LoadVector256(query + i),
                    q1 = Avx.LoadVector256(query + i + 8);
                a0 = Fma.MultiplyAdd(q0, LoadV256(halves, a, i), a0);
                a1 = Fma.MultiplyAdd(q1, LoadV256(halves, a, i + 8), a1);
                b0 = Fma.MultiplyAdd(q0, LoadV256(halves, b, i), b0);
                b1 = Fma.MultiplyAdd(q1, LoadV256(halves, b, i + 8), b1);
                c0 = Fma.MultiplyAdd(q0, LoadV256(halves, c, i), c0);
                c1 = Fma.MultiplyAdd(q1, LoadV256(halves, c, i + 8), c1);
                d0 = Fma.MultiplyAdd(q0, LoadV256(halves, d, i), d0);
                d1 = Fma.MultiplyAdd(q1, LoadV256(halves, d, i + 8), d1);
            }

            if (i <= width - 8)
            {
                Vector256<float> q0 = Avx.LoadVector256(query + i);
                a0 = Fma.MultiplyAdd(q0, LoadV256(halves, a, i), a0);
                b0 = Fma.MultiplyAdd(q0, LoadV256(halves, b, i), b0);
                c0 = Fma.MultiplyAdd(q0, LoadV256(halves, c, i), c0);
                d0 = Fma.MultiplyAdd(q0, LoadV256(halves, d, i), d0);
                i += 8;
            }

            Vector256<float> sums = KernelMath.SumEachV256(Avx.Add(a0, a1), Avx.Add(b0, b1), Avx.Add(c0, c1), Avx.Add(d0, d1));
            KernelMath.StoreQuarterV256(Avx.Multiply(sums, scales), scores + k);
            for (; i < width; i++)
            {
                float q = query[i] * scale;
                scores[k] += q * Number(halves, a, i);
                scores[k + 1] += q * Number(halves, b, i);
                scores[k + 2] += q * Number(halves, c, i);
                scores[k + 3] += q * Number(halves, d, i);
            }
        }

        float inverse = SoftmaxV256(scores, count);
        Vector256<float> factor = Vector256.Create(inverse);
        int column = 0;
        for (; column <= width - 64; column += 64)
        {
            Vector256<float> r0 = Vector256<float>.Zero,
                r1 = r0,
                r2 = r0,
                r3 = r0,
                r4 = r0,
                r5 = r0,
                r6 = r0,
                r7 = r0;
            for (int k = 0; k < count; k++)
            {
                void* v = Row(halves, values, valueStride, table, k);
                Vector256<float> score = Avx.BroadcastScalarToVector256(scores + k);
                r0 = Fma.MultiplyAdd(score, LoadV256(halves, v, column), r0);
                r1 = Fma.MultiplyAdd(score, LoadV256(halves, v, column + 8), r1);
                r2 = Fma.MultiplyAdd(score, LoadV256(halves, v, column + 16), r2);
                r3 = Fma.MultiplyAdd(score, LoadV256(halves, v, column + 24), r3);
                r4 = Fma.MultiplyAdd(score, LoadV256(halves, v, column + 32), r4);
                r5 = Fma.MultiplyAdd(score, LoadV256(halves, v, column + 40), r5);
                r6 = Fma.MultiplyAdd(score, LoadV256(halves, v, column + 48), r6);
                r7 = Fma.MultiplyAdd(score, LoadV256(halves, v, column + 56), r7);
            }

            Avx.Store(result + column, Avx.Multiply(r0, factor));
            Avx.Store(result + column + 8, Avx.Multiply(r1, factor));
            Avx.Store(result + column + 16, Avx.Multiply(r2, factor));
            Avx.Store(result + column + 24, Avx.Multiply(r3, factor));
            Avx.Store(result + column + 32, Avx.Multiply(r4, factor));
            Avx.Store(result + column + 40, Avx.Multiply(r5, factor));
            Avx.Store(result + column + 48, Avx.Multiply(r6, factor));
            Avx.Store(result + column + 56, Avx.Multiply(r7, factor));
        }

        for (; column <= width - 8; column += 8)
        {
            Vector256<float> r = Vector256<float>.Zero;
            for (int k = 0; k < count; k++)
                r = Fma.MultiplyAdd(
                    Avx.BroadcastScalarToVector256(scores + k),
                    LoadV256(halves, Row(halves, values, valueStride, table, k), column),
                    r
                );
            Avx.Store(result + column, Avx.Multiply(r, factor));
        }

        AddColumns(halves, values, valueStride, table, count, scores, inverse, result, column, width);
    }

    [MethodImpl(Inline)]
    private static void AttendRowsV512(
        bool halves,
        float* query,
        void* keys,
        void* values,
        int keyStride,
        int valueStride,
        int* table,
        int count,
        int width,
        float scale,
        float* scores,
        float* result
    )
    {
        Vector512<float> scales = Vector512.Create(scale);
        for (int k = 0; k < count; k += 4)
        {
            void* a = Row(halves, keys, keyStride, table, k);
            void* b = Row(halves, keys, keyStride, table, Math.Min(k + 1, count - 1));
            void* c = Row(halves, keys, keyStride, table, Math.Min(k + 2, count - 1));
            void* d = Row(halves, keys, keyStride, table, Math.Min(k + 3, count - 1));
            Vector512<float> a0 = Vector512<float>.Zero,
                a1 = a0,
                b0 = a0,
                b1 = a0,
                c0 = a0,
                c1 = a0,
                d0 = a0,
                d1 = a0;
            int i = 0;
            for (; i <= width - 32; i += 32)
            {
                Vector512<float> q0 = Avx512F.LoadVector512(query + i),
                    q1 = Avx512F.LoadVector512(query + i + 16);
                a0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, a, i), a0);
                a1 = Avx512F.FusedMultiplyAdd(q1, LoadV512(halves, a, i + 16), a1);
                b0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, b, i), b0);
                b1 = Avx512F.FusedMultiplyAdd(q1, LoadV512(halves, b, i + 16), b1);
                c0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, c, i), c0);
                c1 = Avx512F.FusedMultiplyAdd(q1, LoadV512(halves, c, i + 16), c1);
                d0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, d, i), d0);
                d1 = Avx512F.FusedMultiplyAdd(q1, LoadV512(halves, d, i + 16), d1);
            }

            if (i <= width - 16)
            {
                Vector512<float> q0 = Avx512F.LoadVector512(query + i);
                a0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, a, i), a0);
                b0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, b, i), b0);
                c0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, c, i), c0);
                d0 = Avx512F.FusedMultiplyAdd(q0, LoadV512(halves, d, i), d0);
                i += 16;
            }

            Vector512<float> sums = KernelMath.SumEachV512(
                Avx512F.Add(a0, a1),
                Avx512F.Add(b0, b1),
                Avx512F.Add(c0, c1),
                Avx512F.Add(d0, d1)
            );
            KernelMath.StoreQuarterV512(Avx512F.Multiply(sums, scales), scores + k);
            for (; i < width; i++)
            {
                float q = query[i] * scale;
                scores[k] += q * Number(halves, a, i);
                scores[k + 1] += q * Number(halves, b, i);
                scores[k + 2] += q * Number(halves, c, i);
                scores[k + 3] += q * Number(halves, d, i);
            }
        }

        float inverse = SoftmaxV512(scores, count);
        Vector512<float> factor = Vector512.Create(inverse);
        int column = 0;
        for (; column <= width - 64; column += 64)
        {
            Vector512<float> r0 = Vector512<float>.Zero,
                r1 = r0,
                r2 = r0,
                r3 = r0;
            for (int k = 0; k < count; k++)
            {
                void* v = Row(halves, values, valueStride, table, k);
                Vector512<float> score = Vector512.Create(scores[k]);
                r0 = Avx512F.FusedMultiplyAdd(score, LoadV512(halves, v, column), r0);
                r1 = Avx512F.FusedMultiplyAdd(score, LoadV512(halves, v, column + 16), r1);
                r2 = Avx512F.FusedMultiplyAdd(score, LoadV512(halves, v, column + 32), r2);
                r3 = Avx512F.FusedMultiplyAdd(score, LoadV512(halves, v, column + 48), r3);
            }

            Avx512F.Store(result + column, Avx512F.Multiply(r0, factor));
            Avx512F.Store(result + column + 16, Avx512F.Multiply(r1, factor));
            Avx512F.Store(result + column + 32, Avx512F.Multiply(r2, factor));
            Avx512F.Store(result + column + 48, Avx512F.Multiply(r3, factor));
        }

        for (; column <= width - 16; column += 16)
        {
            Vector512<float> r = Vector512<float>.Zero;
            for (int k = 0; k < count; k++)
                r = Avx512F.FusedMultiplyAdd(
                    Vector512.Create(scores[k]),
                    LoadV512(halves, Row(halves, values, valueStride, table, k), column),
                    r
                );
            Avx512F.Store(result + column, Avx512F.Multiply(r, factor));
        }

        AddColumns(halves, values, valueStride, table, count, scores, inverse, result, column, width);
    }

    // Makes scores into powers of e that have to be divided by their sum, and gives 1 over the sum.
    [MethodImpl(Hot)]
    private static float SoftmaxV128(float* scores, int count)
    {
        int end = FillUp(scores, count, 4);
        Vector128<float> most = Vector128.Load(scores);
        for (int i = 4; i < end; i += 4)
            most = Vector128.MaxNative(most, Vector128.Load(scores + i));
        most = Vector128.Create(
            MathF.Max(MathF.Max(most.GetElement(0), most.GetElement(1)), MathF.Max(most.GetElement(2), most.GetElement(3)))
        );
        Vector128<float> sum = Vector128<float>.Zero;
        for (int i = 0; i < end; i += 4)
        {
            Vector128<float> power = KernelMath.ExpV128(Vector128.Load(scores + i) - most);
            power.Store(scores + i);
            sum += power;
        }

        return 1 / KernelMath.SumV128(sum);
    }

    [MethodImpl(Hot)]
    private static float SoftmaxV256(float* scores, int count)
    {
        int end = FillUp(scores, count, 8);
        Vector256<float> most = Avx.LoadVector256(scores);
        for (int i = 8; i < end; i += 8)
            most = Avx.Max(most, Avx.LoadVector256(scores + i));
        most = Avx.Max(most, Avx.Permute2x128(most, most, 1));
        most = Avx.Max(most, Avx.Permute(most, 0b01_00_11_10));
        most = Avx.Max(most, Avx.Permute(most, 0b10_11_00_01));
        Vector256<float> sum = Vector256<float>.Zero;
        for (int i = 0; i < end; i += 8)
        {
            Vector256<float> power = KernelMath.ExpV256(Avx.Subtract(Avx.LoadVector256(scores + i), most));
            Avx.Store(scores + i, power);
            sum = Avx.Add(sum, power);
        }

        return 1 / KernelMath.SumV256(sum);
    }

    [MethodImpl(Hot)]
    private static float SoftmaxV512(float* scores, int count)
    {
        int end = FillUp(scores, count, 16);
        Vector512<float> most = Avx512F.LoadVector512(scores);
        for (int i = 16; i < end; i += 16)
            most = Avx512F.Max(most, Avx512F.LoadVector512(scores + i));
        most = Avx512F.Max(most, Avx512F.Shuffle4x128(most, most, 0b01_00_11_10));
        most = Avx512F.Max(most, Avx512F.Shuffle4x128(most, most, 0b10_11_00_01));
        most = Avx512F.Max(most, Avx512F.Permute4x32(most, 0b01_00_11_10));
        most = Avx512F.Max(most, Avx512F.Permute4x32(most, 0b10_11_00_01));
        Vector512<float> sum = Vector512<float>.Zero;
        for (int i = 0; i < end; i += 16)
        {
            Vector512<float> power = KernelMath.ExpV512(Avx512F.Subtract(Avx512F.LoadVector512(scores + i), most));
            Avx512F.Store(scores + i, power);
            sum = Avx512F.Add(sum, power);
        }

        return 1 / KernelMath.SumV512(sum);
    }

    // The scores are filled up to whole vectors with what adds nothing: its power is far below the last bit of a sum that has
    // the 1 of the largest score in it.
    private static int FillUp(float* scores, int count, int lanes)
    {
        int end = (int)((count + (uint)lanes - 1) / (uint)lanes) * lanes;
        for (int i = count; i < end; i++)
            scores[i] = float.NegativeInfinity;
        return end;
    }

    // The columns behind the whole vectors.
    private static void AddColumns(
        bool halves,
        void* values,
        int stride,
        int* table,
        int count,
        float* scores,
        float inverse,
        float* result,
        int column,
        int width
    )
    {
        for (; column < width; column++)
        {
            float sum = 0;
            for (int k = 0; k < count; k++)
                sum += scores[k] * Number(halves, Row(halves, values, stride, table, k), column);
            result[column] = sum * inverse;
        }
    }

    [MethodImpl(Inline)]
    private static void* Row(bool halves, void* rows, int stride, int* table, int index) =>
        (byte*)rows + (long)(table is null ? index : table[index]) * stride * (halves ? sizeof(Half) : sizeof(float));

    [MethodImpl(Inline)]
    private static float Number(bool halves, void* row, int column) =>
        halves ? (float)((Half*)row)[column] : ((float*)row)[column];

    [MethodImpl(Inline)]
    private static Vector128<float> LoadV128(bool halves, void* row, int column) =>
        halves ? KernelMath.LoadHalvesV128((short*)row + column) : Vector128.Load((float*)row + column);

    [MethodImpl(Inline)]
    private static Vector256<float> LoadV256(bool halves, void* row, int column) =>
        halves ? KernelMath.LoadHalvesV256((short*)row + column) : Avx.LoadVector256((float*)row + column);

    [MethodImpl(Inline)]
    private static Vector512<float> LoadV512(bool halves, void* row, int column) =>
        halves ? KernelMath.LoadHalvesV512((short*)row + column) : Avx512F.LoadVector512((float*)row + column);
}
