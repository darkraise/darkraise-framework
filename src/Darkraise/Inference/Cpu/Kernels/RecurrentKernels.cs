using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// What goes through a text row after row. <see cref="CpuKernels"/> describes the parameters. A text has the same bits wherever it
/// is cut: each number comes from the same steps in the same order.
/// </summary>
/// <remarks>
/// A matrix of the delta rule is read and written once for each row of the text: the pass that learns a row also makes its answer
/// and what the matrix predicts for the next one.
/// </remarks>
internal static unsafe class RecurrentKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const int PanelRows = CpuWeight.PanelRows;

    [MethodImpl(Hot)]
    internal static void ConvolveV128(float** rows, float* panels, int taps, float* result, int columns)
    {
        int c = 0;
        for (; c <= columns - PanelRows; c += PanelRows)
        {
            float* weight = panels + (long)c * taps;
            for (int part = 0; part < PanelRows; part += 4)
            {
                Vector128<float> sum = Vector128<float>.Zero;
                for (int j = 0; j < taps; j++)
                    sum = Vector128.MultiplyAddEstimate(
                        Vector128.Load(weight + j * PanelRows + part),
                        Vector128.Load(rows[j] + c + part),
                        sum
                    );
                sum.Store(result + c + part);
            }
        }

        ScalarKernels.ConvolveFrom(c, rows, panels, taps, result, columns);
    }

    [MethodImpl(Hot)]
    internal static void ConvolveV256(float** rows, float* panels, int taps, float* result, int columns)
    {
        int c = 0;
        for (; c <= columns - PanelRows; c += PanelRows)
        {
            float* weight = panels + (long)c * taps;
            for (int part = 0; part < PanelRows; part += 8)
            {
                Vector256<float> sum = Vector256<float>.Zero;
                for (int j = 0; j < taps; j++)
                    sum = Fma.MultiplyAdd(
                        Avx.LoadVector256(weight + j * PanelRows + part),
                        Avx.LoadVector256(rows[j] + c + part),
                        sum
                    );
                Avx.Store(result + c + part, sum);
            }
        }

        ScalarKernels.ConvolveFrom(c, rows, panels, taps, result, columns);
    }

    [MethodImpl(Hot)]
    internal static void ConvolveV512(float** rows, float* panels, int taps, float* result, int columns)
    {
        int c = 0;
        for (; c <= columns - PanelRows; c += PanelRows)
        {
            float* weight = panels + (long)c * taps;
            Vector512<float> sum = Vector512<float>.Zero;
            for (int j = 0; j < taps; j++)
                sum = Avx512F.FusedMultiplyAdd(
                    Avx512F.LoadVector512(weight + j * PanelRows),
                    Avx512F.LoadVector512(rows[j] + c),
                    sum
                );
            Avx512F.Store(result + c, sum);
        }

        ScalarKernels.ConvolveFrom(c, rows, panels, taps, result, columns);
    }

    [MethodImpl(Hot)]
    internal static void LearnDeltasV128(DeltaRows* rows)
    {
        ref readonly DeltaRows a = ref *rows;
        const int columns = DeltaRows.MostColumns;
        if (a.Columns != columns)
        {
            ScalarKernels.LearnDeltas(rows);
            return;
        }

        int width = a.Width;
        for (int part = 0; part < columns; part += 8)
        {
            float* source = a.Source + part,
                target = a.Target + part,
                key = a.Keys;
            Vector128<float> firstPredicted = Vector128<float>.Zero,
                secondPredicted = Vector128<float>.Zero;
            for (int i = 0; i < width; i++)
            {
                Vector128<float> k = Vector128.Create(key[i]);
                firstPredicted = Vector128.MultiplyAddEstimate(Vector128.Load(source + (long)i * columns), k, firstPredicted);
                secondPredicted = Vector128.MultiplyAddEstimate(
                    Vector128.Load(source + (long)i * columns + 4),
                    k,
                    secondPredicted
                );
            }

            for (int row = 0; row < a.Rows; row++)
            {
                float* query = a.Queries + (long)row * a.QueryStride,
                    value = a.Values + (long)row * a.ValueStride + part,
                    result = a.Result + (long)row * a.ResultStride + part,
                    next = row < a.Rows - 1 ? key + a.KeyStride : key;
                Vector128<float> factor = Vector128.Create(a.Factors[(long)row * a.FactorStride]),
                    write = Vector128.Create(a.Writes[(long)row * a.WriteStride]);
                Vector128<float> firstError = write * (Vector128.Load(value) - factor * firstPredicted),
                    secondError = write * (Vector128.Load(value + 4) - factor * secondPredicted);
                Vector128<float> firstSum = Vector128<float>.Zero,
                    secondSum = Vector128<float>.Zero;
                firstPredicted = secondPredicted = Vector128<float>.Zero;
                for (int i = 0; i < width; i++)
                {
                    Vector128<float> k = Vector128.Create(key[i]),
                        q = Vector128.Create(query[i]),
                        nextK = Vector128.Create(next[i]);
                    Vector128<float> firstNumber = Vector128.MultiplyAddEstimate(
                            k,
                            firstError,
                            Vector128.Load(source + (long)i * columns) * factor
                        ),
                        secondNumber = Vector128.MultiplyAddEstimate(
                            k,
                            secondError,
                            Vector128.Load(source + (long)i * columns + 4) * factor
                        );
                    firstNumber.Store(target + (long)i * columns);
                    secondNumber.Store(target + (long)i * columns + 4);
                    firstSum = Vector128.MultiplyAddEstimate(firstNumber, q, firstSum);
                    secondSum = Vector128.MultiplyAddEstimate(secondNumber, q, secondSum);
                    firstPredicted = Vector128.MultiplyAddEstimate(firstNumber, nextK, firstPredicted);
                    secondPredicted = Vector128.MultiplyAddEstimate(secondNumber, nextK, secondPredicted);
                }

                firstSum.Store(result);
                secondSum.Store(result + 4);
                source = target;
                key = next;
            }
        }
    }

    [MethodImpl(Hot)]
    internal static void LearnDeltasV256(DeltaRows* rows)
    {
        ref readonly DeltaRows a = ref *rows;
        const int columns = DeltaRows.MostColumns;
        if (a.Columns != columns)
        {
            ScalarKernels.LearnDeltas(rows);
            return;
        }

        int width = a.Width;
        float* source = a.Source,
            target = a.Target,
            key = a.Keys;
        Vector256<float> firstPredicted = Vector256<float>.Zero,
            secondPredicted = Vector256<float>.Zero;
        for (int i = 0; i < width; i++)
        {
            Vector256<float> k = Vector256.Create(key[i]);
            firstPredicted = Fma.MultiplyAdd(Avx.LoadVector256(source + (long)i * columns), k, firstPredicted);
            secondPredicted = Fma.MultiplyAdd(Avx.LoadVector256(source + (long)i * columns + 8), k, secondPredicted);
        }

        for (int row = 0; row < a.Rows; row++)
        {
            float* query = a.Queries + (long)row * a.QueryStride,
                value = a.Values + (long)row * a.ValueStride,
                result = a.Result + (long)row * a.ResultStride,
                next = row < a.Rows - 1 ? key + a.KeyStride : key;
            Vector256<float> factor = Vector256.Create(a.Factors[(long)row * a.FactorStride]),
                write = Vector256.Create(a.Writes[(long)row * a.WriteStride]);
            Vector256<float> firstError = Avx.Multiply(
                    write,
                    Avx.Subtract(Avx.LoadVector256(value), Avx.Multiply(factor, firstPredicted))
                ),
                secondError = Avx.Multiply(
                    write,
                    Avx.Subtract(Avx.LoadVector256(value + 8), Avx.Multiply(factor, secondPredicted))
                );
            Vector256<float> firstSum = Vector256<float>.Zero,
                secondSum = Vector256<float>.Zero;
            firstPredicted = secondPredicted = Vector256<float>.Zero;
            for (int i = 0; i < width; i++)
            {
                Vector256<float> k = Vector256.Create(key[i]),
                    q = Vector256.Create(query[i]),
                    nextK = Vector256.Create(next[i]);
                Vector256<float> firstNumber = Fma.MultiplyAdd(
                        k,
                        firstError,
                        Avx.Multiply(Avx.LoadVector256(source + (long)i * columns), factor)
                    ),
                    secondNumber = Fma.MultiplyAdd(
                        k,
                        secondError,
                        Avx.Multiply(Avx.LoadVector256(source + (long)i * columns + 8), factor)
                    );
                Avx.Store(target + (long)i * columns, firstNumber);
                Avx.Store(target + (long)i * columns + 8, secondNumber);
                firstSum = Fma.MultiplyAdd(firstNumber, q, firstSum);
                secondSum = Fma.MultiplyAdd(secondNumber, q, secondSum);
                firstPredicted = Fma.MultiplyAdd(firstNumber, nextK, firstPredicted);
                secondPredicted = Fma.MultiplyAdd(secondNumber, nextK, secondPredicted);
            }

            Avx.Store(result, firstSum);
            Avx.Store(result + 8, secondSum);
            source = target;
            key = next;
        }
    }

    [MethodImpl(Hot)]
    internal static void LearnDeltasV512(DeltaRows* rows)
    {
        ref readonly DeltaRows a = ref *rows;
        const int columns = DeltaRows.MostColumns;
        if (a.Columns != columns)
        {
            ScalarKernels.LearnDeltas(rows);
            return;
        }

        int width = a.Width;
        float* source = a.Source,
            target = a.Target,
            key = a.Keys;
        Vector512<float> predicted = Vector512<float>.Zero;
        for (int i = 0; i < width; i++)
        {
            Vector512<float> k = Vector512.Create(key[i]);
            predicted = Avx512F.FusedMultiplyAdd(Avx512F.LoadVector512(source + (long)i * columns), k, predicted);
        }

        for (int row = 0; row < a.Rows; row++)
        {
            float* query = a.Queries + (long)row * a.QueryStride,
                value = a.Values + (long)row * a.ValueStride,
                result = a.Result + (long)row * a.ResultStride,
                next = row < a.Rows - 1 ? key + a.KeyStride : key;
            Vector512<float> factor = Vector512.Create(a.Factors[(long)row * a.FactorStride]),
                write = Vector512.Create(a.Writes[(long)row * a.WriteStride]);
            Vector512<float> error = Avx512F.Multiply(
                write,
                Avx512F.Subtract(Avx512F.LoadVector512(value), Avx512F.Multiply(factor, predicted))
            );
            Vector512<float> sum = Vector512<float>.Zero;
            predicted = Vector512<float>.Zero;
            for (int i = 0; i < width; i++)
            {
                Vector512<float> k = Vector512.Create(key[i]),
                    q = Vector512.Create(query[i]),
                    nextK = Vector512.Create(next[i]);
                Vector512<float> number = Avx512F.FusedMultiplyAdd(
                    k,
                    error,
                    Avx512F.Multiply(Avx512F.LoadVector512(source + (long)i * columns), factor)
                );
                Avx512F.Store(target + (long)i * columns, number);
                sum = Avx512F.FusedMultiplyAdd(number, q, sum);
                predicted = Avx512F.FusedMultiplyAdd(number, nextK, predicted);
            }

            Avx512F.Store(result, sum);
            source = target;
            key = next;
        }
    }
}
