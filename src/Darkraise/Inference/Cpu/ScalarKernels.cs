using System.Runtime.CompilerServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// The kernels without vectors, which define what those with vectors have to give. <see cref="CpuKernels"/> describes the
/// parameters.
/// </summary>
internal static unsafe class ScalarKernels
{
    // Without it the runtime begins with unoptimized code and leaves these long loops in it.
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;

    private const int PanelRows = CpuWeight.PanelRows;

    // The signs are the quantized values themselves.
    [MethodImpl(Hot)]
    internal static float Quantize(float* x, int columns, byte* magnitudes, sbyte* signs)
    {
        float largest = 0;
        for (int i = 0; i < columns; i++)
            largest = MathF.Max(largest, MathF.Abs(x[i]));
        if (!float.IsFinite(largest))
            return float.NaN;

        float scale = 127 / largest;
        // Also when the row is so near to zero that no scale reaches 127.
        if (!float.IsFinite(scale))
            scale = 1;
        for (int i = 0; i < columns; i++)
        {
            float shifted = x[i] * scale + 128;
            int q = (int)MathF.Round(shifted, MidpointRounding.ToEven) - 128;
            magnitudes[i] = (byte)Math.Abs(q);
            signs[i] = (sbyte)q;
        }

        int padding = -columns & 63;
        new Span<byte>(magnitudes + columns, padding).Clear();
        new Span<sbyte>(signs + columns, padding).Clear();
        return 1 / scale;
    }

    internal static void MultiplyFourRows(
        byte* magnitudes,
        sbyte* signs,
        int stride,
        sbyte* panels,
        int lines,
        int count,
        int* sums,
        int sumStride
    )
    {
        for (int row = 0; row < 4; row++)
            MultiplyRow(
                magnitudes + (long)row * stride,
                signs + (long)row * stride,
                panels,
                lines,
                count,
                sums + row * sumStride
            );
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRow(byte* magnitudes, sbyte* signs, sbyte* panels, int lines, int count, int* sums)
    {
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<int>(sums, PanelRows).Clear();
            for (int line = 0; line < lines; line++, panels += BytePanels.LineBytes)
            {
                sbyte* q = signs + (long)line * BytePanels.LineColumns;
                for (int row = 0; row < PanelRows; row++)
                {
                    sbyte* w = panels + row * BytePanels.LineColumns;
                    sums[row] += q[0] * w[0] + q[1] * w[1] + q[2] * w[2] + q[3] * w[3];
                }
            }
        }
    }

    [MethodImpl(Hot)]
    internal static void FinishSums(
        int* sums,
        float inverse,
        float* scales,
        float* bias,
        Activation activation,
        float* result,
        int columns
    )
    {
        for (int i = 0; i < columns; i++)
        {
            float y = sums[i] * inverse / scales[i];
            result[i] = Activate(bias is null ? y : y + bias[i], activation);
        }
    }

    internal static void MultiplyFourFloatRows(
        float* rows,
        int stride,
        float* panels,
        int columns,
        int count,
        float* sums,
        int sumStride
    )
    {
        for (int row = 0; row < 4; row++)
            MultiplyFloatRow(rows + (long)row * stride, panels, columns, count, sums + row * sumStride);
    }

    [MethodImpl(Hot)]
    internal static void MultiplyFloatRow(float* row, float* panels, int columns, int count, float* sums)
    {
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int c = 0; c < columns; c++, panels += PanelRows)
            {
                float x = row[c];
                for (int i = 0; i < PanelRows; i++)
                    sums[i] += x * panels[i];
            }
        }
    }

    [MethodImpl(Hot)]
    internal static void FinishFloatSums(float* sums, float* bias, Activation activation, float* result, int columns)
    {
        for (int i = 0; i < columns; i++)
            result[i] = Activate(bias is null ? sums[i] : sums[i] + bias[i], activation);
    }

    [MethodImpl(Hot)]
    internal static bool AreFinite(float* x, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (!float.IsFinite(x[i]))
                return false;
        }

        return true;
    }

    [MethodImpl(Hot)]
    internal static void AddNormalize(float* x, float* y, float* gamma, float* beta, float epsilon, float* result, int columns)
    {
        double sum = 0;
        for (int i = 0; i < columns; i++)
        {
            result[i] = x[i] + y[i];
            sum += result[i];
        }

        double mean = sum / columns,
            squares = 0;
        for (int i = 0; i < columns; i++)
        {
            double off = result[i] - mean;
            squares += off * off;
        }

        double factor = 1 / Math.Sqrt(squares / columns + epsilon);
        for (int i = 0; i < columns; i++)
            result[i] = (float)((result[i] - mean) * factor * gamma[i] + beta[i]);
    }

    [MethodImpl(Hot)]
    internal static void Normalize(float* x, float* weight, float epsilon, float* result, int columns)
    {
        double squares = 0;
        for (int i = 0; i < columns; i++)
            squares += (double)x[i] * x[i];
        double factor = 1 / Math.Sqrt(squares / columns + epsilon);
        for (int i = 0; i < columns; i++)
            result[i] = (float)(x[i] * factor * weight[i]);
    }

    [MethodImpl(Hot)]
    internal static void Multiply(float* a, float* b, float* result, int columns)
    {
        for (int i = 0; i < columns; i++)
            result[i] = a[i] * b[i];
    }

    [MethodImpl(Hot)]
    internal static void Apply(float* x, UnaryKind kind, float* result, int columns)
    {
        for (int i = 0; i < columns; i++)
        {
            result[i] = kind switch
            {
                UnaryKind.Swish => Activate(x[i], Activation.Swish),
                UnaryKind.Gelu => Activate(x[i], Activation.Gelu),
                UnaryKind.GeluTanh => Activate(x[i], Activation.GeluTanh),
                UnaryKind.Sigmoid => Activate(x[i], Activation.Sigmoid),
                _ => MathF.Tanh(x[i]),
            };
        }
    }

    [MethodImpl(Hot)]
    internal static void Rotate(float* x, float* cosines, float* sines, float* result, int pairs)
    {
        for (int i = 0; i < pairs; i++)
        {
            float a = x[i],
                b = x[i + pairs];
            result[i] = a * cosines[i] - b * sines[i];
            result[i + pairs] = b * cosines[i] + a * sines[i];
        }
    }

    [MethodImpl(Hot)]
    internal static void Add(float* a, float* b, float* result, int columns)
    {
        for (int i = 0; i < columns; i++)
            result[i] = a[i] + b[i];
    }

    [MethodImpl(Hot)]
    internal static void ReadByteRow(sbyte* first, int columns, float scale, float factor, float* result)
    {
        for (int i = 0; i < columns; i++)
        {
            int line = i / BytePanels.LineColumns;
            result[i] = first[(long)line * BytePanels.LineBytes + i % BytePanels.LineColumns] / scale * factor;
        }
    }

    [MethodImpl(Hot)]
    internal static void ReadFloatRow(float* first, int columns, float factor, float* result)
    {
        for (int i = 0; i < columns; i++)
            result[i] = first[(long)i * PanelRows] * factor;
    }

    [MethodImpl(Hot)]
    internal static void Attend(AttentionRows* rows)
    {
        ref readonly AttentionRows a = ref *rows;
        float* scores = a.Scores;
        for (int row = 0; row < a.Rows; row++)
        {
            float* query = a.Queries + (long)row * a.QueryStride;
            float* result = a.Result + (long)row * a.ResultStride;
            for (int head = 0; head < a.Heads; head++, query += a.Width, result += a.Width)
            {
                int first = a.KeyColumn(head);
                for (int k = 0; k < a.Count; k++)
                {
                    float* key = (float*)a.Keys + a.KeyRow(row, k) * a.KeyStride + first;
                    float sum = 0;
                    for (int i = 0; i < a.Width; i++)
                        sum += query[i] * key[i];
                    scores[k] = sum * a.Scale;
                }

                Softmax(scores, a.Count);
                new Span<float>(result, a.Width).Clear();
                for (int k = 0; k < a.Count; k++)
                {
                    float* value = (float*)a.Values + a.KeyRow(row, k) * a.ValueStride + first;
                    for (int i = 0; i < a.Width; i++)
                        result[i] += scores[k] * value[i];
                }
            }
        }
    }

    [MethodImpl(Hot)]
    internal static void AttendHalves(AttentionRows* rows)
    {
        ref readonly AttentionRows a = ref *rows;
        float* scores = a.Scores;
        for (int row = 0; row < a.Rows; row++)
        {
            float* query = a.Queries + (long)row * a.QueryStride;
            float* result = a.Result + (long)row * a.ResultStride;
            for (int head = 0; head < a.Heads; head++, query += a.Width, result += a.Width)
            {
                int first = a.KeyColumn(head);
                for (int k = 0; k < a.Count; k++)
                {
                    Half* key = (Half*)a.Keys + a.KeyRow(row, k) * a.KeyStride + first;
                    float sum = 0;
                    for (int i = 0; i < a.Width; i++)
                        sum += query[i] * (float)key[i];
                    scores[k] = sum * a.Scale;
                }

                Softmax(scores, a.Count);
                new Span<float>(result, a.Width).Clear();
                for (int k = 0; k < a.Count; k++)
                {
                    Half* value = (Half*)a.Values + a.KeyRow(row, k) * a.ValueStride + first;
                    for (int i = 0; i < a.Width; i++)
                        result[i] += scores[k] * (float)value[i];
                }
            }
        }
    }

    [MethodImpl(Hot)]
    internal static void ToHalves(float* x, Half* result, int count)
    {
        for (int i = 0; i < count; i++)
            result[i] = (Half)x[i];
    }

    [MethodImpl(Hot)]
    internal static float LogSum(float* x, int count)
    {
        float most = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
            most = MathF.Max(most, x[i]);
        if (float.IsNegativeInfinity(most))
            return most;
        double sum = 0;
        for (int i = 0; i < count; i++)
            sum += MathF.Exp(x[i] - most);
        return (float)(most + Math.Log(sum));
    }

    [MethodImpl(Hot)]
    internal static int FindAbove(float* x, int start, int count, float bound)
    {
        for (int i = start; i < count; i++)
        {
            if (x[i] > bound)
                return i;
        }

        return count;
    }

    internal static void Convolve(float** rows, float* panels, int taps, float* result, int columns) =>
        ConvolveFrom(0, rows, panels, taps, result, columns);

    /// <summary><see cref="Convolve"/> without the columns before the first one.</summary>
    [MethodImpl(Hot)]
    internal static void ConvolveFrom(int first, float** rows, float* panels, int taps, float* result, int columns)
    {
        for (int c = first; c < columns; c++)
        {
            float* weight = panels + (long)(c / PanelRows) * PanelRows * taps + c % PanelRows;
            float sum = 0;
            for (int j = 0; j < taps; j++)
                sum += weight[j * PanelRows] * rows[j][c];
            result[c] = sum;
        }
    }

    [MethodImpl(Hot)]
    internal static void LearnDeltas(DeltaRows* rows)
    {
        ref readonly DeltaRows a = ref *rows;
        int columns = a.Columns;
        float* predicted = stackalloc float[DeltaRows.MostColumns],
            errors = stackalloc float[DeltaRows.MostColumns];
        float* source = a.Source;
        for (int row = 0; row < a.Rows; row++)
        {
            float* query = a.Queries + (long)row * a.QueryStride,
                key = a.Keys + (long)row * a.KeyStride,
                value = a.Values + (long)row * a.ValueStride,
                result = a.Result + (long)row * a.ResultStride;
            float factor = a.Factors[(long)row * a.FactorStride],
                write = a.Writes[(long)row * a.WriteStride];
            new Span<float>(predicted, columns).Clear();
            for (int i = 0; i < a.Width; i++)
            {
                for (int c = 0; c < columns; c++)
                    predicted[c] += source[i * columns + c] * key[i];
            }

            for (int c = 0; c < columns; c++)
                errors[c] = write * (value[c] - factor * predicted[c]);
            new Span<float>(result, columns).Clear();
            for (int i = 0; i < a.Width; i++)
            {
                for (int c = 0; c < columns; c++)
                {
                    float number = source[i * columns + c] * factor + key[i] * errors[c];
                    a.Target[i * columns + c] = number;
                    result[c] += number * query[i];
                }
            }

            source = a.Target;
        }
    }

    [MethodImpl(Hot)]
    private static void Softmax(float* scores, int count)
    {
        float largest = scores[0];
        for (int i = 1; i < count; i++)
            largest = MathF.Max(largest, scores[i]);
        float sum = 0;
        for (int i = 0; i < count; i++)
        {
            scores[i] = MathF.Exp(scores[i] - largest);
            sum += scores[i];
        }

        for (int i = 0; i < count; i++)
            scores[i] /= sum;
    }

    private static float Activate(float x, Activation activation) =>
        activation switch
        {
            Activation.Relu => MathF.Max(x, 0),
            Activation.Swish => x / (1 + MathF.Exp(-x)),
            Activation.Gelu => Gelu(x),
            // (1 + tanh(u)) / 2 is 1 / (1 + e^-2u), in which nothing cancels out.
            Activation.GeluTanh => x / (1 + MathF.Exp(-x * (0.07135482f * x * x + 1.5957691f))),
            Activation.Sigmoid => 1 / (1 + MathF.Exp(-x)),
            _ => x,
        };

    // The normal distribution by formula 7.1.26 of Abramowitz and Stegun, with an error of 1.5e-7 at most. The small tail is
    // what is calculated, so that nothing cancels out far below zero.
    private static float Gelu(float x)
    {
        float z = MathF.Abs(x) * 0.70710678f;
        float t = 1 / (1 + 0.3275911f * z);
        float polynomial = ((((1.061405429f * t - 1.453152027f) * t + 1.421413741f) * t - 0.284496736f) * t + 0.254829592f) * t;
        float tail = 0.5f * polynomial * MathF.Exp(-z * z) * MathF.Abs(x);
        return x < 0 ? -tail : x - tail;
    }
}
