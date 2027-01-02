using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// Products with panels of F32. Every output is one sum over the columns in their order, in the kernels for one row as in those
/// for four, so a row has the same bits in both. <see cref="CpuKernels"/> describes the parameters.
/// </summary>
internal static unsafe class FloatKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const int PanelRows = CpuWeight.PanelRows;

    [MethodImpl(Hot)]
    internal static void MultiplyFourRowsV128(
        float* rows,
        int stride,
        float* panels,
        int columns,
        int count,
        float* sums,
        int sumStride
    )
    {
        nint distance = sumStride,
            nextRow = stride,
            thirdRow = 3 * nextRow;
        for (int panel = 0; panel < count; panel++, panels += (long)columns * PanelRows, sums += PanelRows)
        {
            for (int half = 0; half < PanelRows; half += 8)
            {
                Vector128<float> sum00 = Vector128<float>.Zero,
                    sum01 = sum00,
                    sum10 = sum00,
                    sum11 = sum00,
                    sum20 = sum00,
                    sum21 = sum00,
                    sum30 = sum00,
                    sum31 = sum00;
                float* w = panels + half;
                float* row = rows;
                for (int c = 0; c < columns; c++, row++, w += PanelRows)
                {
                    Vector128<float> w0 = Vector128.Load(w),
                        w1 = Vector128.Load(w + 4),
                        x = Vector128.Create(*row);
                    sum00 = Vector128.MultiplyAddEstimate(x, w0, sum00);
                    sum01 = Vector128.MultiplyAddEstimate(x, w1, sum01);
                    x = Vector128.Create(row[nextRow]);
                    sum10 = Vector128.MultiplyAddEstimate(x, w0, sum10);
                    sum11 = Vector128.MultiplyAddEstimate(x, w1, sum11);
                    x = Vector128.Create(row[2 * nextRow]);
                    sum20 = Vector128.MultiplyAddEstimate(x, w0, sum20);
                    sum21 = Vector128.MultiplyAddEstimate(x, w1, sum21);
                    x = Vector128.Create(row[thirdRow]);
                    sum30 = Vector128.MultiplyAddEstimate(x, w0, sum30);
                    sum31 = Vector128.MultiplyAddEstimate(x, w1, sum31);
                }

                float* target = sums + half;
                sum00.Store(target);
                sum01.Store(target + 4);
                sum10.Store(target + distance);
                sum11.Store(target + distance + 4);
                sum20.Store(target + 2 * distance);
                sum21.Store(target + 2 * distance + 4);
                sum30.Store(target + 3 * distance);
                sum31.Store(target + 3 * distance + 4);
            }
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyFourRowsV256(
        float* rows,
        int stride,
        float* panels,
        int columns,
        int count,
        float* sums,
        int sumStride
    )
    {
        nint distance = sumStride,
            nextRow = stride,
            thirdRow = 3 * nextRow;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            Vector256<float> sum00 = Vector256<float>.Zero,
                sum01 = sum00,
                sum10 = sum00,
                sum11 = sum00,
                sum20 = sum00,
                sum21 = sum00,
                sum30 = sum00,
                sum31 = sum00;
            float* row = rows;
            for (int c = 0; c < columns; c++, row++, panels += PanelRows)
            {
                Vector256<float> w0 = Avx.LoadVector256(panels),
                    w1 = Avx.LoadVector256(panels + 8),
                    x = Avx.BroadcastScalarToVector256(row);
                sum00 = Fma.MultiplyAdd(x, w0, sum00);
                sum01 = Fma.MultiplyAdd(x, w1, sum01);
                x = Avx.BroadcastScalarToVector256(row + nextRow);
                sum10 = Fma.MultiplyAdd(x, w0, sum10);
                sum11 = Fma.MultiplyAdd(x, w1, sum11);
                x = Avx.BroadcastScalarToVector256(row + 2 * nextRow);
                sum20 = Fma.MultiplyAdd(x, w0, sum20);
                sum21 = Fma.MultiplyAdd(x, w1, sum21);
                x = Avx.BroadcastScalarToVector256(row + thirdRow);
                sum30 = Fma.MultiplyAdd(x, w0, sum30);
                sum31 = Fma.MultiplyAdd(x, w1, sum31);
            }

            Avx.Store(sums, sum00);
            Avx.Store(sums + 8, sum01);
            Avx.Store(sums + distance, sum10);
            Avx.Store(sums + distance + 8, sum11);
            Avx.Store(sums + 2 * distance, sum20);
            Avx.Store(sums + 2 * distance + 8, sum21);
            Avx.Store(sums + 3 * distance, sum30);
            Avx.Store(sums + 3 * distance + 8, sum31);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyFourRowsV512(
        float* rows,
        int stride,
        float* panels,
        int columns,
        int count,
        float* sums,
        int sumStride
    )
    {
        nint distance = sumStride,
            nextRow = stride,
            thirdRow = 3 * nextRow,
            next = (nint)columns * PanelRows;
        int panel = 0;
        // A sum waits four cycles for the last one, so eight of them keep two units busy.
        for (; panel <= count - 2; panel += 2, panels += next, sums += 2 * PanelRows)
        {
            Vector512<float> sum00 = Vector512<float>.Zero,
                sum01 = sum00,
                sum10 = sum00,
                sum11 = sum00,
                sum20 = sum00,
                sum21 = sum00,
                sum30 = sum00,
                sum31 = sum00;
            float* row = rows;
            for (int c = 0; c < columns; c++, row++, panels += PanelRows)
            {
                Vector512<float> w0 = Avx512F.LoadVector512(panels),
                    w1 = Avx512F.LoadVector512(panels + next),
                    x = Vector512.Create(*row);
                sum00 = Avx512F.FusedMultiplyAdd(x, w0, sum00);
                sum01 = Avx512F.FusedMultiplyAdd(x, w1, sum01);
                x = Vector512.Create(row[nextRow]);
                sum10 = Avx512F.FusedMultiplyAdd(x, w0, sum10);
                sum11 = Avx512F.FusedMultiplyAdd(x, w1, sum11);
                x = Vector512.Create(row[2 * nextRow]);
                sum20 = Avx512F.FusedMultiplyAdd(x, w0, sum20);
                sum21 = Avx512F.FusedMultiplyAdd(x, w1, sum21);
                x = Vector512.Create(row[thirdRow]);
                sum30 = Avx512F.FusedMultiplyAdd(x, w0, sum30);
                sum31 = Avx512F.FusedMultiplyAdd(x, w1, sum31);
            }

            Avx512F.Store(sums, sum00);
            Avx512F.Store(sums + 16, sum01);
            Avx512F.Store(sums + distance, sum10);
            Avx512F.Store(sums + distance + 16, sum11);
            Avx512F.Store(sums + 2 * distance, sum20);
            Avx512F.Store(sums + 2 * distance + 16, sum21);
            Avx512F.Store(sums + 3 * distance, sum30);
            Avx512F.Store(sums + 3 * distance + 16, sum31);
        }

        if (panel < count)
        {
            for (int i = 0; i < 4; i++)
                MultiplyRowV512(rows + i * nextRow, panels, columns, 1, sums + i * distance);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV128(float* row, float* panels, int columns, int count, float* sums)
    {
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            Vector128<float> sum0 = Vector128<float>.Zero,
                sum1 = sum0,
                sum2 = sum0,
                sum3 = sum0;
            for (nint c = 0; c < columns; c++, panels += PanelRows)
            {
                Vector128<float> x = Vector128.Create(row[c]);
                sum0 = Vector128.MultiplyAddEstimate(x, Vector128.Load(panels), sum0);
                sum1 = Vector128.MultiplyAddEstimate(x, Vector128.Load(panels + 4), sum1);
                sum2 = Vector128.MultiplyAddEstimate(x, Vector128.Load(panels + 8), sum2);
                sum3 = Vector128.MultiplyAddEstimate(x, Vector128.Load(panels + 12), sum3);
            }

            sum0.Store(sums);
            sum1.Store(sums + 4);
            sum2.Store(sums + 8);
            sum3.Store(sums + 12);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV256(float* row, float* panels, int columns, int count, float* sums)
    {
        nint next = (nint)columns * PanelRows;
        int panel = 0;
        for (; panel <= count - 4; panel += 4, panels += 3 * next, sums += 4 * PanelRows)
        {
            Vector256<float> sum0 = Vector256<float>.Zero,
                sum1 = sum0,
                sum2 = sum0,
                sum3 = sum0,
                sum4 = sum0,
                sum5 = sum0,
                sum6 = sum0,
                sum7 = sum0;
            float* third = panels + 2 * next;
            for (nint c = 0; c < columns; c++, panels += PanelRows, third += PanelRows)
            {
                Vector256<float> x = Avx.BroadcastScalarToVector256(row + c);
                sum0 = Fma.MultiplyAdd(x, Avx.LoadVector256(panels), sum0);
                sum1 = Fma.MultiplyAdd(x, Avx.LoadVector256(panels + 8), sum1);
                sum2 = Fma.MultiplyAdd(x, Avx.LoadVector256(panels + next), sum2);
                sum3 = Fma.MultiplyAdd(x, Avx.LoadVector256(panels + next + 8), sum3);
                sum4 = Fma.MultiplyAdd(x, Avx.LoadVector256(third), sum4);
                sum5 = Fma.MultiplyAdd(x, Avx.LoadVector256(third + 8), sum5);
                sum6 = Fma.MultiplyAdd(x, Avx.LoadVector256(third + next), sum6);
                sum7 = Fma.MultiplyAdd(x, Avx.LoadVector256(third + next + 8), sum7);
            }

            Avx.Store(sums, sum0);
            Avx.Store(sums + 8, sum1);
            Avx.Store(sums + 16, sum2);
            Avx.Store(sums + 24, sum3);
            Avx.Store(sums + 32, sum4);
            Avx.Store(sums + 40, sum5);
            Avx.Store(sums + 48, sum6);
            Avx.Store(sums + 56, sum7);
        }

        for (; panel < count; panel++, sums += PanelRows)
        {
            Vector256<float> sum0 = Vector256<float>.Zero,
                sum1 = sum0;
            for (nint c = 0; c < columns; c++, panels += PanelRows)
            {
                Vector256<float> x = Avx.BroadcastScalarToVector256(row + c);
                sum0 = Fma.MultiplyAdd(x, Avx.LoadVector256(panels), sum0);
                sum1 = Fma.MultiplyAdd(x, Avx.LoadVector256(panels + 8), sum1);
            }

            Avx.Store(sums, sum0);
            Avx.Store(sums + 8, sum1);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV512(float* row, float* panels, int columns, int count, float* sums)
    {
        nint next = (nint)columns * PanelRows;
        int panel = 0;
        for (; panel <= count - 4; panel += 4, panels += 3 * next, sums += 4 * PanelRows)
        {
            Vector512<float> sum0 = Vector512<float>.Zero,
                sum1 = sum0,
                sum2 = sum0,
                sum3 = sum0;
            float* third = panels + 2 * next;
            for (nint c = 0; c < columns; c++, panels += PanelRows, third += PanelRows)
            {
                Vector512<float> x = Vector512.Create(row[c]);
                sum0 = Avx512F.FusedMultiplyAdd(x, Avx512F.LoadVector512(panels), sum0);
                sum1 = Avx512F.FusedMultiplyAdd(x, Avx512F.LoadVector512(panels + next), sum1);
                sum2 = Avx512F.FusedMultiplyAdd(x, Avx512F.LoadVector512(third), sum2);
                sum3 = Avx512F.FusedMultiplyAdd(x, Avx512F.LoadVector512(third + next), sum3);
            }

            Avx512F.Store(sums, sum0);
            Avx512F.Store(sums + 16, sum1);
            Avx512F.Store(sums + 32, sum2);
            Avx512F.Store(sums + 48, sum3);
        }

        for (; panel < count; panel++, sums += PanelRows)
        {
            Vector512<float> sum = Vector512<float>.Zero;
            for (nint c = 0; c < columns; c++, panels += PanelRows)
                sum = Avx512F.FusedMultiplyAdd(Vector512.Create(row[c]), Avx512F.LoadVector512(panels), sum);
            Avx512F.Store(sums, sum);
        }
    }

    [MethodImpl(Hot)]
    internal static void FinishSumsV128(float* sums, float* bias, Activation activation, float* result, int columns)
    {
        int whole = columns & -PanelRows;
        for (int i = 0; i < whole; i += 4)
        {
            Vector128<float> y = Vector128.Load(sums + i);
            if (bias is not null)
                y += Vector128.Load(bias + i);
            KernelMath.ActivateV128(y, activation).Store(result + i);
        }

        if (whole < columns)
            FinishRest(
                &FinishSumsV128,
                sums + whole,
                bias is null ? null : bias + whole,
                activation,
                result + whole,
                columns - whole
            );
    }

    [MethodImpl(Hot)]
    internal static void FinishSumsV256(float* sums, float* bias, Activation activation, float* result, int columns)
    {
        int whole = columns & -PanelRows;
        for (int i = 0; i < whole; i += 8)
        {
            Vector256<float> y = Avx.LoadVector256(sums + i);
            if (bias is not null)
                y = Avx.Add(y, Avx.LoadVector256(bias + i));
            Avx.Store(result + i, KernelMath.ActivateV256(y, activation));
        }

        if (whole < columns)
            FinishRest(
                &FinishSumsV256,
                sums + whole,
                bias is null ? null : bias + whole,
                activation,
                result + whole,
                columns - whole
            );
    }

    [MethodImpl(Hot)]
    internal static void FinishSumsV512(float* sums, float* bias, Activation activation, float* result, int columns)
    {
        int whole = columns & -PanelRows;
        for (int i = 0; i < whole; i += 16)
        {
            Vector512<float> y = Avx512F.LoadVector512(sums + i);
            if (bias is not null)
                y = Avx512F.Add(y, Avx512F.LoadVector512(bias + i));
            Avx512F.Store(result + i, KernelMath.ActivateV512(y, activation));
        }

        if (whole < columns)
            FinishRest(
                &FinishSumsV512,
                sums + whole,
                bias is null ? null : bias + whole,
                activation,
                result + whole,
                columns - whole
            );
    }

    // Finishes a last panel that is not full beside the result, because the bias and the result end with their columns.
    [SkipLocalsInit]
    private static void FinishRest(
        delegate* managed<float*, float*, Activation, float*, int, void> finish,
        float* sums,
        float* bias,
        Activation activation,
        float* result,
        int columns
    )
    {
        float* room = stackalloc float[2 * PanelRows];
        float* wholeBias = room + PanelRows;
        if (bias is not null)
        {
            new Span<float>(wholeBias, PanelRows).Clear();
            new ReadOnlySpan<float>(bias, columns).CopyTo(new Span<float>(wholeBias, PanelRows));
        }

        finish(sums, bias is null ? null : wholeBias, activation, room, PanelRows);
        new ReadOnlySpan<float>(room, columns).CopyTo(new Span<float>(result, columns));
    }
}
