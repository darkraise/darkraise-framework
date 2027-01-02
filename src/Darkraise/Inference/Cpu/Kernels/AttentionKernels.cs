using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// Attention over F32 and F16 keys. The keys and values of all heads lie in the same rows, which are far apart in memory and
/// more than the near caches hold, and query rows that follow each other mostly look at the same ones: the beams of a text, or
/// its tokens. So four key rows at a time are read once for all heads of all query rows, first for the scores and then for the
/// sums of the values. What is missing to four keys is filled with the last one, whose score is then written behind the others
/// and dropped.
/// </summary>
internal static unsafe class AttentionKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

    [MethodImpl(Hot)]
    internal static void AttendV128(AttentionRows* rows) => AttendRowsV128<float>(in *rows);

    [MethodImpl(Hot)]
    internal static void AttendHalvesV128(AttentionRows* rows) => AttendRowsV128<Half>(in *rows);

    [MethodImpl(Hot)]
    internal static void AttendV256(AttentionRows* rows) => AttendRowsV256<float>(in *rows);

    [MethodImpl(Hot)]
    internal static void AttendHalvesV256(AttentionRows* rows) => AttendRowsV256<Half>(in *rows);

    [MethodImpl(Hot)]
    internal static void AttendV512(AttentionRows* rows) => AttendRowsV512<float>(in *rows);

    [MethodImpl(Hot)]
    internal static void AttendHalvesV512(AttentionRows* rows) => AttendRowsV512<Half>(in *rows);

    [MethodImpl(Hot)]
    private static void AttendRowsV128<TNumber>(in AttentionRows a)
        where TNumber : unmanaged
    {
        int count = a.Count,
            heads = a.Heads,
            width = a.Width;
        nint scoreStride = (nint)AttentionRows.ScoreStride(count);
        float* scores = a.Scores;
        Vector128<float> scales = Vector128.Create(a.Scale);
        for (int k = 0; k < count; k += 4)
        {
            for (int row = 0; row < a.Rows; row++)
            {
                TNumber* key0 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, k));
                TNumber* key1 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 1, count - 1)));
                TNumber* key2 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 2, count - 1)));
                TNumber* key3 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 3, count - 1)));
                float* query = a.Queries + (nint)row * a.QueryStride;
                float* score = scores + (nint)row * heads * scoreStride + k;
                for (int head = 0; head < heads; head++, query += width, score += scoreStride)
                {
                    int first = a.KeyColumn(head);
                    Vector128<float> sum0 = Vector128<float>.Zero,
                        sum1 = sum0,
                        sum2 = sum0,
                        sum3 = sum0,
                        more0 = sum0,
                        more1 = sum0,
                        more2 = sum0,
                        more3 = sum0;
                    int i = 0;
                    for (; i <= width - 8; i += 8)
                    {
                        Vector128<float> q = Vector128.Load(query + i),
                            next = Vector128.Load(query + i + 4);
                        sum0 = Vector128.MultiplyAddEstimate(q, LoadV128(key0 + first + i), sum0);
                        more0 = Vector128.MultiplyAddEstimate(next, LoadV128(key0 + first + i + 4), more0);
                        sum1 = Vector128.MultiplyAddEstimate(q, LoadV128(key1 + first + i), sum1);
                        more1 = Vector128.MultiplyAddEstimate(next, LoadV128(key1 + first + i + 4), more1);
                        sum2 = Vector128.MultiplyAddEstimate(q, LoadV128(key2 + first + i), sum2);
                        more2 = Vector128.MultiplyAddEstimate(next, LoadV128(key2 + first + i + 4), more2);
                        sum3 = Vector128.MultiplyAddEstimate(q, LoadV128(key3 + first + i), sum3);
                        more3 = Vector128.MultiplyAddEstimate(next, LoadV128(key3 + first + i + 4), more3);
                    }

                    Vector128<float> sums = KernelMath.SumEachV128(sum0 + more0, sum1 + more1, sum2 + more2, sum3 + more3);
                    (sums * scales).Store(score);
                    for (; i < width; i++)
                    {
                        float x = query[i] * a.Scale;
                        score[0] += x * Number(key0 + first + i);
                        score[1] += x * Number(key1 + first + i);
                        score[2] += x * Number(key2 + first + i);
                        score[3] += x * Number(key3 + first + i);
                    }
                }
            }
        }

        int allHeads = a.Rows * heads;
        float* inverses = scores + allHeads * scoreStride;
        for (int head = 0; head < allHeads; head++)
            inverses[head] = SoftmaxV128(scores + head * scoreStride, count);

        int whole = width & -4;
        for (int k = 0; k < count; k += 4)
        {
            int keys = Math.Min(count - k, 4);
            for (int row = 0; row < a.Rows; row++)
            {
                TNumber* value0 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, k));
                TNumber* value1 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 1, count - 1)));
                TNumber* value2 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 2, count - 1)));
                TNumber* value3 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 3, count - 1)));
                float* result = a.Result + (nint)row * a.ResultStride;
                float* score = scores + (nint)row * heads * scoreStride + k;
                for (int head = 0; head < heads; head++, result += width, score += scoreStride)
                {
                    int first = a.KeyColumn(head);
                    Vector128<float> score0 = Vector128.Create(score[0]);
                    if (keys < 4)
                    {
                        for (int i = 0; i < whole; i += 4)
                        {
                            Vector128<float> sum = k == 0 ? Vector128<float>.Zero : Vector128.Load(result + i);
                            sum = Vector128.MultiplyAddEstimate(score0, LoadV128(value0 + first + i), sum);
                            if (keys > 1)
                                sum = Vector128.MultiplyAddEstimate(
                                    Vector128.Create(score[1]),
                                    LoadV128(value1 + first + i),
                                    sum
                                );
                            if (keys > 2)
                                sum = Vector128.MultiplyAddEstimate(
                                    Vector128.Create(score[2]),
                                    LoadV128(value2 + first + i),
                                    sum
                                );
                            sum.Store(result + i);
                        }

                        continue;
                    }

                    Vector128<float> score1 = Vector128.Create(score[1]),
                        score2 = Vector128.Create(score[2]),
                        score3 = Vector128.Create(score[3]);
                    for (int i = 0; i < whole; i += 4)
                    {
                        Vector128<float> sum = k == 0 ? Vector128<float>.Zero : Vector128.Load(result + i);
                        sum = Vector128.MultiplyAddEstimate(score0, LoadV128(value0 + first + i), sum);
                        sum = Vector128.MultiplyAddEstimate(score1, LoadV128(value1 + first + i), sum);
                        sum = Vector128.MultiplyAddEstimate(score2, LoadV128(value2 + first + i), sum);
                        sum = Vector128.MultiplyAddEstimate(score3, LoadV128(value3 + first + i), sum);
                        sum.Store(result + i);
                    }
                }
            }
        }

        for (int row = 0; row < a.Rows; row++)
        {
            float* result = a.Result + (nint)row * a.ResultStride;
            for (int head = 0; head < heads; head++, result += width)
            {
                nint place = (nint)row * heads + head;
                Vector128<float> factor = Vector128.Create(inverses[place]);
                for (int i = 0; i < whole; i += 4)
                    (Vector128.Load(result + i) * factor).Store(result + i);
                AddColumns<TNumber>(in a, row, head, scores + place * scoreStride, inverses[place], result, whole);
            }
        }
    }

    [MethodImpl(Hot)]
    private static void AttendRowsV256<TNumber>(in AttentionRows a)
        where TNumber : unmanaged
    {
        int count = a.Count,
            heads = a.Heads,
            width = a.Width;
        nint scoreStride = (nint)AttentionRows.ScoreStride(count);
        float* scores = a.Scores;
        Vector256<float> scales = Vector256.Create(a.Scale);
        for (int k = 0; k < count; k += 4)
        {
            for (int row = 0; row < a.Rows; row++)
            {
                TNumber* key0 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, k));
                TNumber* key1 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 1, count - 1)));
                TNumber* key2 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 2, count - 1)));
                TNumber* key3 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 3, count - 1)));
                float* query = a.Queries + (nint)row * a.QueryStride;
                float* score = scores + (nint)row * heads * scoreStride + k;
                for (int head = 0; head < heads; head++, query += width, score += scoreStride)
                {
                    int first = a.KeyColumn(head);
                    Vector256<float> sum0 = Vector256<float>.Zero,
                        sum1 = sum0,
                        sum2 = sum0,
                        sum3 = sum0,
                        more0 = sum0,
                        more1 = sum0,
                        more2 = sum0,
                        more3 = sum0;
                    int i = 0;
                    for (; i <= width - 16; i += 16)
                    {
                        Vector256<float> q = Avx.LoadVector256(query + i),
                            next = Avx.LoadVector256(query + i + 8);
                        sum0 = Fma.MultiplyAdd(q, LoadV256(key0 + first + i), sum0);
                        more0 = Fma.MultiplyAdd(next, LoadV256(key0 + first + i + 8), more0);
                        sum1 = Fma.MultiplyAdd(q, LoadV256(key1 + first + i), sum1);
                        more1 = Fma.MultiplyAdd(next, LoadV256(key1 + first + i + 8), more1);
                        sum2 = Fma.MultiplyAdd(q, LoadV256(key2 + first + i), sum2);
                        more2 = Fma.MultiplyAdd(next, LoadV256(key2 + first + i + 8), more2);
                        sum3 = Fma.MultiplyAdd(q, LoadV256(key3 + first + i), sum3);
                        more3 = Fma.MultiplyAdd(next, LoadV256(key3 + first + i + 8), more3);
                    }

                    if (i <= width - 8)
                    {
                        Vector256<float> q = Avx.LoadVector256(query + i);
                        sum0 = Fma.MultiplyAdd(q, LoadV256(key0 + first + i), sum0);
                        sum1 = Fma.MultiplyAdd(q, LoadV256(key1 + first + i), sum1);
                        sum2 = Fma.MultiplyAdd(q, LoadV256(key2 + first + i), sum2);
                        sum3 = Fma.MultiplyAdd(q, LoadV256(key3 + first + i), sum3);
                        i += 8;
                    }

                    Vector256<float> sums = KernelMath.SumEachV256(
                        Avx.Add(sum0, more0),
                        Avx.Add(sum1, more1),
                        Avx.Add(sum2, more2),
                        Avx.Add(sum3, more3)
                    );
                    KernelMath.StoreQuarterV256(Avx.Multiply(sums, scales), score);
                    for (; i < width; i++)
                    {
                        float x = query[i] * a.Scale;
                        score[0] += x * Number(key0 + first + i);
                        score[1] += x * Number(key1 + first + i);
                        score[2] += x * Number(key2 + first + i);
                        score[3] += x * Number(key3 + first + i);
                    }
                }
            }
        }

        int allHeads = a.Rows * heads;
        float* inverses = scores + allHeads * scoreStride;
        for (int head = 0; head < allHeads; head++)
            inverses[head] = SoftmaxV256(scores + head * scoreStride, count);

        int whole = width & -8;
        for (int k = 0; k < count; k += 4)
        {
            int keys = Math.Min(count - k, 4);
            for (int row = 0; row < a.Rows; row++)
            {
                TNumber* value0 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, k));
                TNumber* value1 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 1, count - 1)));
                TNumber* value2 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 2, count - 1)));
                TNumber* value3 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 3, count - 1)));
                float* result = a.Result + (nint)row * a.ResultStride;
                float* score = scores + (nint)row * heads * scoreStride + k;
                for (int head = 0; head < heads; head++, result += width, score += scoreStride)
                {
                    int first = a.KeyColumn(head);
                    Vector256<float> score0 = Vector256.Create(score[0]);
                    if (keys < 4)
                    {
                        for (int i = 0; i < whole; i += 8)
                        {
                            Vector256<float> sum = k == 0 ? Vector256<float>.Zero : Avx.LoadVector256(result + i);
                            sum = Fma.MultiplyAdd(score0, LoadV256(value0 + first + i), sum);
                            if (keys > 1)
                                sum = Fma.MultiplyAdd(Vector256.Create(score[1]), LoadV256(value1 + first + i), sum);
                            if (keys > 2)
                                sum = Fma.MultiplyAdd(Vector256.Create(score[2]), LoadV256(value2 + first + i), sum);
                            Avx.Store(result + i, sum);
                        }

                        continue;
                    }

                    Vector256<float> score1 = Vector256.Create(score[1]),
                        score2 = Vector256.Create(score[2]),
                        score3 = Vector256.Create(score[3]);
                    for (int i = 0; i < whole; i += 8)
                    {
                        Vector256<float> sum = k == 0 ? Vector256<float>.Zero : Avx.LoadVector256(result + i);
                        sum = Fma.MultiplyAdd(score0, LoadV256(value0 + first + i), sum);
                        sum = Fma.MultiplyAdd(score1, LoadV256(value1 + first + i), sum);
                        sum = Fma.MultiplyAdd(score2, LoadV256(value2 + first + i), sum);
                        sum = Fma.MultiplyAdd(score3, LoadV256(value3 + first + i), sum);
                        Avx.Store(result + i, sum);
                    }
                }
            }
        }

        for (int row = 0; row < a.Rows; row++)
        {
            float* result = a.Result + (nint)row * a.ResultStride;
            for (int head = 0; head < heads; head++, result += width)
            {
                nint place = (nint)row * heads + head;
                Vector256<float> factor = Vector256.Create(inverses[place]);
                for (int i = 0; i < whole; i += 8)
                    Avx.Store(result + i, Avx.Multiply(Avx.LoadVector256(result + i), factor));
                AddColumns<TNumber>(in a, row, head, scores + place * scoreStride, inverses[place], result, whole);
            }
        }
    }

    [MethodImpl(Hot)]
    private static void AttendRowsV512<TNumber>(in AttentionRows a)
        where TNumber : unmanaged
    {
        int count = a.Count,
            heads = a.Heads,
            width = a.Width;
        nint scoreStride = (nint)AttentionRows.ScoreStride(count);
        float* scores = a.Scores;
        Vector512<float> scales = Vector512.Create(a.Scale);
        for (int k = 0; k < count; k += 4)
        {
            for (int row = 0; row < a.Rows; row++)
            {
                TNumber* key0 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, k));
                TNumber* key1 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 1, count - 1)));
                TNumber* key2 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 2, count - 1)));
                TNumber* key3 = Row<TNumber>(a.Keys, a.KeyStride, a.KeyRow(row, Math.Min(k + 3, count - 1)));
                float* query = a.Queries + (nint)row * a.QueryStride;
                float* score = scores + (nint)row * heads * scoreStride + k;
                for (int head = 0; head < heads; head++, query += width, score += scoreStride)
                {
                    int first = a.KeyColumn(head);
                    Vector512<float> sum0 = Vector512<float>.Zero,
                        sum1 = sum0,
                        sum2 = sum0,
                        sum3 = sum0,
                        more0 = sum0,
                        more1 = sum0,
                        more2 = sum0,
                        more3 = sum0;
                    int i = 0;
                    for (; i <= width - 32; i += 32)
                    {
                        Vector512<float> q = Avx512F.LoadVector512(query + i),
                            next = Avx512F.LoadVector512(query + i + 16);
                        sum0 = Avx512F.FusedMultiplyAdd(q, LoadV512(key0 + first + i), sum0);
                        more0 = Avx512F.FusedMultiplyAdd(next, LoadV512(key0 + first + i + 16), more0);
                        sum1 = Avx512F.FusedMultiplyAdd(q, LoadV512(key1 + first + i), sum1);
                        more1 = Avx512F.FusedMultiplyAdd(next, LoadV512(key1 + first + i + 16), more1);
                        sum2 = Avx512F.FusedMultiplyAdd(q, LoadV512(key2 + first + i), sum2);
                        more2 = Avx512F.FusedMultiplyAdd(next, LoadV512(key2 + first + i + 16), more2);
                        sum3 = Avx512F.FusedMultiplyAdd(q, LoadV512(key3 + first + i), sum3);
                        more3 = Avx512F.FusedMultiplyAdd(next, LoadV512(key3 + first + i + 16), more3);
                    }

                    if (i <= width - 16)
                    {
                        Vector512<float> q = Avx512F.LoadVector512(query + i);
                        sum0 = Avx512F.FusedMultiplyAdd(q, LoadV512(key0 + first + i), sum0);
                        sum1 = Avx512F.FusedMultiplyAdd(q, LoadV512(key1 + first + i), sum1);
                        sum2 = Avx512F.FusedMultiplyAdd(q, LoadV512(key2 + first + i), sum2);
                        sum3 = Avx512F.FusedMultiplyAdd(q, LoadV512(key3 + first + i), sum3);
                        i += 16;
                    }

                    Vector512<float> sums = KernelMath.SumEachV512(
                        Avx512F.Add(sum0, more0),
                        Avx512F.Add(sum1, more1),
                        Avx512F.Add(sum2, more2),
                        Avx512F.Add(sum3, more3)
                    );
                    KernelMath.StoreQuarterV512(Avx512F.Multiply(sums, scales), score);
                    for (; i < width; i++)
                    {
                        float x = query[i] * a.Scale;
                        score[0] += x * Number(key0 + first + i);
                        score[1] += x * Number(key1 + first + i);
                        score[2] += x * Number(key2 + first + i);
                        score[3] += x * Number(key3 + first + i);
                    }
                }
            }
        }

        int allHeads = a.Rows * heads;
        float* inverses = scores + allHeads * scoreStride;
        for (int head = 0; head < allHeads; head++)
            inverses[head] = SoftmaxV512(scores + head * scoreStride, count);

        int whole = width & -16;
        for (int k = 0; k < count; k += 4)
        {
            int keys = Math.Min(count - k, 4);
            for (int row = 0; row < a.Rows; row++)
            {
                TNumber* value0 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, k));
                TNumber* value1 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 1, count - 1)));
                TNumber* value2 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 2, count - 1)));
                TNumber* value3 = Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, Math.Min(k + 3, count - 1)));
                float* result = a.Result + (nint)row * a.ResultStride;
                float* score = scores + (nint)row * heads * scoreStride + k;
                for (int head = 0; head < heads; head++, result += width, score += scoreStride)
                {
                    int first = a.KeyColumn(head);
                    Vector512<float> score0 = Vector512.Create(score[0]);
                    if (keys < 4)
                    {
                        for (int i = 0; i < whole; i += 16)
                        {
                            Vector512<float> sum = k == 0 ? Vector512<float>.Zero : Avx512F.LoadVector512(result + i);
                            sum = Avx512F.FusedMultiplyAdd(score0, LoadV512(value0 + first + i), sum);
                            if (keys > 1)
                                sum = Avx512F.FusedMultiplyAdd(Vector512.Create(score[1]), LoadV512(value1 + first + i), sum);
                            if (keys > 2)
                                sum = Avx512F.FusedMultiplyAdd(Vector512.Create(score[2]), LoadV512(value2 + first + i), sum);
                            Avx512F.Store(result + i, sum);
                        }

                        continue;
                    }

                    Vector512<float> score1 = Vector512.Create(score[1]),
                        score2 = Vector512.Create(score[2]),
                        score3 = Vector512.Create(score[3]);
                    for (int i = 0; i < whole; i += 16)
                    {
                        Vector512<float> sum = k == 0 ? Vector512<float>.Zero : Avx512F.LoadVector512(result + i);
                        sum = Avx512F.FusedMultiplyAdd(score0, LoadV512(value0 + first + i), sum);
                        sum = Avx512F.FusedMultiplyAdd(score1, LoadV512(value1 + first + i), sum);
                        sum = Avx512F.FusedMultiplyAdd(score2, LoadV512(value2 + first + i), sum);
                        sum = Avx512F.FusedMultiplyAdd(score3, LoadV512(value3 + first + i), sum);
                        Avx512F.Store(result + i, sum);
                    }
                }
            }
        }

        for (int row = 0; row < a.Rows; row++)
        {
            float* result = a.Result + (nint)row * a.ResultStride;
            for (int head = 0; head < heads; head++, result += width)
            {
                nint place = (nint)row * heads + head;
                Vector512<float> factor = Vector512.Create(inverses[place]);
                for (int i = 0; i < whole; i += 16)
                    Avx512F.Store(result + i, Avx512F.Multiply(Avx512F.LoadVector512(result + i), factor));
                AddColumns<TNumber>(in a, row, head, scores + place * scoreStride, inverses[place], result, whole);
            }
        }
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
    private static void AddColumns<TNumber>(
        in AttentionRows a,
        int row,
        int head,
        float* scores,
        float inverse,
        float* result,
        int column
    )
        where TNumber : unmanaged
    {
        int first = a.KeyColumn(head),
            count = a.Count;
        for (; column < a.Width; column++)
        {
            float sum = 0;
            for (int k = 0; k < count; k++)
                sum += scores[k] * Number(Row<TNumber>(a.Values, a.ValueStride, a.KeyRow(row, k)) + first + column);
            result[column] = sum * inverse;
        }
    }

    [MethodImpl(Inline)]
    private static TNumber* Row<TNumber>(void* rows, int stride, long row)
        where TNumber : unmanaged => (TNumber*)rows + row * stride;

    [MethodImpl(Inline)]
    private static float Number<TNumber>(TNumber* x)
        where TNumber : unmanaged => typeof(TNumber) == typeof(Half) ? (float)*(Half*)x : *(float*)x;

    [MethodImpl(Inline)]
    private static Vector128<float> LoadV128<TNumber>(TNumber* x)
        where TNumber : unmanaged =>
        typeof(TNumber) == typeof(Half) ? KernelMath.LoadHalvesV128((short*)x) : Vector128.Load((float*)x);

    [MethodImpl(Inline)]
    private static Vector256<float> LoadV256<TNumber>(TNumber* x)
        where TNumber : unmanaged =>
        typeof(TNumber) == typeof(Half) ? KernelMath.LoadHalvesV256((short*)x) : Avx.LoadVector256((float*)x);

    [MethodImpl(Inline)]
    private static Vector512<float> LoadV512<TNumber>(TNumber* x)
        where TNumber : unmanaged =>
        typeof(TNumber) == typeof(Half) ? KernelMath.LoadHalvesV512((short*)x) : Avx512F.LoadVector512((float*)x);
}
