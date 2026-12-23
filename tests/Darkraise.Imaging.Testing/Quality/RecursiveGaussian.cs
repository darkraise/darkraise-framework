// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/tools/gauss_blur.cc, lib/jxl/base/matrix_ops.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Testing.Quality;

// "Recursive Implementation of the Gaussian Filter Using Truncated Cosine Functions" by Charalampidis (2016) at sigma
// 1.5; the numbers in brackets are its equations. Samples outside the plane are zeros, so a border darkens: a
// convolution with a clamped or renormalised border gives another score. The multiply-adds round once, as the released
// tool's do where the processor can: rounding twice can move the score of two nearly equal pictures by 1.
internal sealed class RecursiveGaussian(PlaneSize largest)
{
    private const double Sigma = 1.5;
    private const int Radius = 5;

    // The horizontal pass takes four columns at a time from here on; rounding depends on where a run of four starts.
    private const int FirstRun = 8;

    private static readonly Cosine[] Cosines = CreateCosines();

    private readonly float[] _rows = new float[largest.Stride * largest.Height];

    // Per cosine the last two outputs of every column; the row of n - 2 is overwritten with the one of n.
    private readonly Vector256<float>[] _state = new Vector256<float>[6 * largest.Stride / PlaneSize.Lanes];

    private readonly float[] _outside = new float[largest.Stride];
    private readonly float[] _discarded = new float[largest.Stride];

    public void Blur(float[] input, float[] output, PlaneSize size)
    {
        for (int y = 0; y < size.Height; y++)
        {
            Horizontal(size.Row(input, y), size.Row(_rows, y));
        }

        Vertical(_rows, output, size);
    }

    private static void Horizontal(ReadOnlySpan<float> input, Span<float> output)
    {
        Cosine first = Cosines[0],
            third = Cosines[1],
            fifth = Cosines[2];
        State state1 = default,
            state3 = default,
            state5 = default;
        int width = input.Length;
        int n = 1 - Radius;
        for (; n < Math.Min(FirstRun, width); n++)
        {
            float sum = BoundedSum(input, n);
            float value = One(first, sum, ref state1) + (One(third, sum, ref state3) + One(fifth, sum, ref state5));
            if (n >= 0)
            {
                output[n] = value;
            }
        }

        for (; n < width - Radius - 2; n += 4)
        {
            Vector128<float> sum =
                Vector128.Create(input.Slice(n - Radius - 1, 4)) + Vector128.Create(input.Slice(n + Radius - 1, 4));
            Vector128<float> value = Four(first, sum, ref state1) + (Four(third, sum, ref state3) + Four(fifth, sum, ref state5));
            value.CopyTo(output[n..]);
        }

        for (; n < width; n++)
        {
            float sum = BoundedSum(input, n);
            output[n] = One(first, sum, ref state1) + (One(third, sum, ref state3) + One(fifth, sum, ref state5));
        }
    }

    private static float BoundedSum(ReadOnlySpan<float> input, int n)
    {
        int left = n - Radius - 1,
            right = n + Radius - 1;
        return (left >= 0 ? input[left] : 0f) + (right < input.Length ? input[right] : 0f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float One(in Cosine cosine, float sum, ref State state)
    {
        float value = sum * cosine.Input0.ToScalar();
        value = MathF.FusedMultiplyAdd(cosine.BeforeLast.ToScalar(), state.BeforeLast, value);
        value = MathF.FusedMultiplyAdd(cosine.Last.ToScalar(), state.Last, value);
        state = new State(value, state.Last);
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Four(in Cosine cosine, Vector128<float> sum, ref State state)
    {
        Vector128<float> value = Vector128.Shuffle(sum, Vector128.Create(0)) * cosine.Input0;
        value = Vector128.FusedMultiplyAdd(cosine.Input1, Vector128.Shuffle(sum, Vector128.Create(1)), value);
        value = Vector128.FusedMultiplyAdd(cosine.Input2, Vector128.Shuffle(sum, Vector128.Create(2)), value);
        value = Vector128.FusedMultiplyAdd(cosine.Input3, Vector128.Shuffle(sum, Vector128.Create(3)), value);
        value = Vector128.FusedMultiplyAdd(cosine.BeforeLast, Vector128.Create(state.BeforeLast), value);
        value = Vector128.FusedMultiplyAdd(cosine.Last, Vector128.Create(state.Last), value);
        state = new State(value.GetElement(3), value.GetElement(2));
        return value;
    }

    private void Vertical(float[] input, float[] output, PlaneSize size)
    {
        Array.Clear(_state);
        int stride = _state.Length / 6;
        for (int n = 1 - Radius; n < size.Height; n++)
        {
            int top = n - Radius - 1,
                bottom = n + Radius - 1;
            ReadOnlySpan<Vector256<float>> above = top >= 0 ? size.Vectors(input, top) : size.Vectors(_outside, 0);
            ReadOnlySpan<Vector256<float>> below = bottom < size.Height ? size.Vectors(input, bottom) : size.Vectors(_outside, 0);
            Span<Vector256<float>> to = n >= 0 ? size.Vectors(output, n) : size.Vectors(_discarded, 0);
            to.Clear();
            for (int k = Cosines.Length - 1; k >= 0; k--)
            {
                var gain = Vector256.Create(Cosines[k].Gain);
                var feedback = Vector256.Create(-Cosines[k].Feedback);
                ReadOnlySpan<Vector256<float>> last = _state.AsSpan(((2 * k) + ((n - 1) & 1)) * stride, to.Length);
                Span<Vector256<float>> beforeLast = _state.AsSpan(((2 * k) + (n & 1)) * stride, to.Length);
                for (int x = 0; x < to.Length; x++)
                {
                    // (35)
                    Vector256<float> value = Vector256.FusedMultiplyAdd(feedback, last[x], -beforeLast[x]);
                    value = Vector256.FusedMultiplyAdd(gain, above[x] + below[x], value);
                    beforeLast[x] = value;
                    to[x] = value + to[x];
                }
            }
        }
    }

    private static Cosine[] CreateCosines()
    {
        // Table I, first row
        double step = Math.PI / (2.0 * Radius);
        ReadOnlySpan<double> omega = [step, 3.0 * step, 5.0 * step];

        // (37), k = 1, 3, 5
        double p1 = +1.0 / Math.Tan(0.5 * omega[0]);
        double p3 = -1.0 / Math.Tan(0.5 * omega[1]);
        double p5 = +1.0 / Math.Tan(0.5 * omega[2]);

        // (44)
        double r1 = +p1 * p1 / Math.Sin(omega[0]);
        double r3 = -p3 * p3 / Math.Sin(omega[1]);
        double r5 = +p5 * p5 / Math.Sin(omega[2]);

        // (50)
        Span<double> rho = stackalloc double[3];
        for (int i = 0; i < 3; i++)
        {
            rho[i] = Math.Exp(-0.5 * Sigma * Sigma * omega[i] * omega[i]) * (1.0 / Radius);
        }

        // (52), its second part first
        double d13 = (p1 * r3) - (r1 * p3);
        double d35 = (p3 * r5) - (r3 * p5);
        double d51 = (p5 * r1) - (r5 * p1);
        double zeta15 = d35 * (1.0 / d13);
        double zeta35 = d51 * (1.0 / d13);

        // (53) to (56)
        double[] beta = Solve(
            [p1, p3, p5, r1, r3, r5, zeta15, zeta35, 1],
            [1, (Radius * Radius) - (Sigma * Sigma), (zeta15 * rho[0]) + (zeta35 * rho[1]) + rho[2]]
        );

        var cosines = new Cosine[3];
        for (int i = 0; i < 3; i++)
        {
            // (33)
            double n = -beta[i] * Math.Cos(omega[i] * (Radius + 1.0));
            double d = -2.0 * Math.Cos(omega[i]);
            cosines[i] = new Cosine(n, d);
        }

        return cosines;
    }

    private static double[] Solve(ReadOnlySpan<double> m, ReadOnlySpan<double> right)
    {
        ReadOnlySpan<double> adjugate =
        [
            (m[4] * m[8]) - (m[5] * m[7]),
            (m[2] * m[7]) - (m[1] * m[8]),
            (m[1] * m[5]) - (m[2] * m[4]),
            (m[5] * m[6]) - (m[3] * m[8]),
            (m[0] * m[8]) - (m[2] * m[6]),
            (m[2] * m[3]) - (m[0] * m[5]),
            (m[3] * m[7]) - (m[4] * m[6]),
            (m[1] * m[6]) - (m[0] * m[7]),
            (m[0] * m[4]) - (m[1] * m[3]),
        ];
        double inverse = 1.0 / ((m[0] * adjugate[0]) + (m[1] * adjugate[3]) + (m[2] * adjugate[6]));
        double[] result = new double[3];
        for (int i = 0; i < 9; i++)
        {
            result[i / 3] += adjugate[i] * inverse * right[i % 3];
        }

        return result;
    }

    private readonly record struct State(float Last, float BeforeLast);

    // One of the filter's three terms: output(n) = Gain * sum(n) - Feedback * output(n - 1) - output(n - 2), and that
    // recurrence expanded over four outputs, each lane a sum of inputs and of the two outputs before the run.
    private readonly struct Cosine(double n, double d)
    {
        public float Gain { get; } = (float)n;

        public float Feedback { get; } = (float)d;

        public Vector128<float> Input0 { get; } =
            Vector128.Create((float)n, (float)(-d * n), (float)((d * d * n) - n), (float)((-(d * d) * d * n) + (2.0 * d * n)));

        public Vector128<float> Input1 { get; } = Vector128.Create(0f, (float)n, (float)(-d * n), (float)((d * d * n) - n));

        public Vector128<float> Input2 { get; } = Vector128.Create(0f, 0f, (float)n, (float)(-d * n));

        public Vector128<float> Input3 { get; } = Vector128.Create(0f, 0f, 0f, (float)n);

        public Vector128<float> Last { get; } =
            Vector128.Create(
                (float)-d,
                (float)((d * d) - 1.0),
                (float)((-(d * d) * d) + (2.0 * d)),
                (float)((d * d * (d * d)) - (3.0 * (d * d)) + 1.0)
            );

        public Vector128<float> BeforeLast { get; } =
            Vector128.Create(-1f, (float)d, (float)(-(d * d) + 1.0), (float)((d * d * d) - (2.0 * d)));
    }
}
