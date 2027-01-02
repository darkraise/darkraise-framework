using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;

namespace Darkraise.Tests.Inference.Cpu.Kernels;

/// <summary>
/// The kernels of every width that this processor has. That each gives what the scalar one gives is held by the
/// <c>simd</c> checks of <c>Darkraise.AotTests</c>; here they run in whole graphs and are compared with exact mathematics.
/// </summary>
public sealed unsafe class CpuKernelsTests
{
    private static CpuKernels[] All =>
        [.. Enum.GetValues<CpuTier>().Where(tier => tier <= CpuFeatures.Best).Select(CpuKernels.For)];

    [Fact]
    public void For_EveryTier_GivesItsKernels_AndBestIsTheWidest()
    {
        foreach (CpuTier tier in Enum.GetValues<CpuTier>())
            Assert.Equal(tier, CpuKernels.For(tier).Tier);

        Assert.Equal(CpuFeatures.Best, CpuKernels.Best.Tier);
        using CpuBackend backend = new(1);
        Assert.Same(CpuKernels.Best, backend.Kernels);
        Assert.StartsWith(CpuFeatures.Describe(CpuFeatures.Best, 1), backend.Device.Details);
    }

    [Fact]
    public void ATranslatorsLayer_AtEveryWidth_EqualsPlainLoops()
    {
        foreach (CpuKernels kernels in All)
        {
            foreach (TensorType type in new[] { TensorType.I8Row, TensorType.F32 })
            {
                using CpuModel model = new(kernels: kernels);
                GraphBuilder builder = model.Builder;
                const int width = 72,
                    heads = 3;
                GraphAxis tokens = builder.Axis("tokens", 21);
                GraphValue ids = builder.Input("ids", TensorType.I32, tokens, 1),
                    ranges = builder.Input("ranges", TensorType.I32, tokens, 2),
                    targets = builder.Input("targets", TensorType.I32, tokens, 1);
                GraphValue gamma = model.Weight("gamma", TensorType.F32, 1, width),
                    beta = model.Weight("beta", TensorType.F32, 1, width);
                GraphValue x = builder.GetRows("embedding", model.Weight("embedding", type, 50, width), ids, 3);
                GraphValue fused = builder.Product("qkv", x, model.Weight("qkv", type, 3 * width, width));
                // Nothing computed is rounded to F16 or to bytes: at a boundary the last bit of a float decides there, and
                // a correct kernel would differ by a whole step.
                GraphValue keys = model.State("k", TensorType.F32, 30, width),
                    values = model.State("v", TensorType.F32, 30, width);
                builder.StoreRows("k", keys, builder.Slice("k", fused, width, width), targets);
                builder.StoreRows("v", values, builder.Slice("v", fused, 2 * width, width), targets);
                GraphValue q = builder.Slice("q", fused, 0, width);
                GraphValue y = builder.Attention("attention", q, keys, values, ranges, null, heads, heads, width / heads, 0.001f);
                y = builder.AddNormalize("norm", y, x, gamma, beta, 1e-5f);
                GraphValue bias = model.Weight("bias", TensorType.F32, 1, 200);
                builder.Output(
                    builder.Product("ffn", y, model.Weight("ffn", TensorType.F32, 200, width), bias, Activation.Swish)
                );
                model.Compile();
                model.Set(ids, [.. Enumerable.Range(0, 21).Select(i => i * 11 % 50)]);
                model.Set(targets, [.. Enumerable.Range(0, 21).Select(i => i + 5)]);
                model.Set(ranges, [.. Enumerable.Range(0, 21).SelectMany(i => new[] { 5, i + 1 })]);

                model.RunBoth(new AxisCount(tokens, 21));
            }
        }
    }

    [Fact]
    public void FloatProduct_ARowAloneAndAmongFour_HasTheSameBits()
    {
        Random random = new(3);
        const int columns = 77,
            count = 7,
            sumStride = count * 16;
        float[] rows = Numbers(random, 4 * columns),
            panels = Numbers(random, count * columns * 16);
        foreach (CpuKernels kernels in All)
        {
            float[] together = new float[4 * sumStride],
                alone = new float[4 * sumStride];
            fixed (
                float* x = rows,
                    w = panels,
                    a = together,
                    b = alone
            )
            {
                kernels.MultiplyFourFloatRows(x, columns, w, columns, count, a, sumStride);
                // A row is also cut into other groups of panels when it has a tile of its own.
                for (int row = 0; row < 4; row++)
                {
                    kernels.MultiplyFloatRow(x + row * columns, w, columns, 5, b + row * sumStride);
                    kernels.MultiplyFloatRow(x + row * columns, w + 5 * columns * 16, columns, 2, b + row * sumStride + 5 * 16);
                }
            }

            Assert.True(together.AsSpan().SequenceEqual(alone), $"{kernels.Tier}");
        }
    }

    [Fact]
    public void Activations_FromMinusFortyToForty_AreExactToTheLastDigits()
    {
        float[] sums = [.. Enumerable.Range(0, 80_000).Select(i => (i - 40_000) / 1000f)];
        float[] results = new float[sums.Length];
        foreach (CpuKernels kernels in All)
        {
            Run(kernels, Activation.Swish);
            for (int i = 0; i < sums.Length; i++)
                AssertNear(kernels, sums[i], sums[i] / (1 + Math.Exp(-(double)sums[i])), results[i], 1e-6);

            // The formula has an error of 1.5e-7 in the normal distribution, which x multiplies.
            Run(kernels, Activation.Gelu);
            double[] exact = [.. sums.Select(x => x * Normal(x))];
            for (int i = 0; i < sums.Length; i++)
                AssertNear(kernels, sums[i], exact[i], results[i], 0, 2.5e-7 * Math.Abs(sums[i]) + 1e-7 * Math.Abs(exact[i]));

            Run(kernels, Activation.GeluTanh);
            for (int i = 0; i < sums.Length; i++)
                AssertNear(kernels, sums[i], GeluTanh(sums[i]), results[i], 0, 1e-5);
            Assert.True(results.Zip(exact, (near, far) => Math.Abs(near - far)).Max() > 1e-4);

            Run(kernels, Activation.Sigmoid);
            for (int i = 0; i < sums.Length; i++)
                AssertNear(kernels, sums[i], 1 / (1 + Math.Exp(-(double)sums[i])), results[i], 1e-6);
        }

        void Run(CpuKernels kernels, Activation activation)
        {
            fixed (
                float* s = sums,
                    r = results
            )
                kernels.FinishFloatSums(s, null, activation, r, sums.Length);
        }

        static double GeluTanh(double x) => x / 2 * (1 + Math.Tanh(Math.Sqrt(2 / Math.PI) * (x + 0.044715 * x * x * x)));
    }

    [Fact]
    public void Tanh_FromMinusTwentyToTwenty_IsExactToTheLastDigits()
    {
        float[] numbers = [.. Enumerable.Range(0, 80_001).Select(i => (i - 40_000) / 2000f), 1e-30f, 88, -1e30f];
        float[] results = new float[numbers.Length];
        foreach (CpuKernels kernels in All)
        {
            fixed (
                float* x = numbers,
                    r = results
            )
                kernels.Apply(x, UnaryKind.Tanh, r, numbers.Length);
            for (int i = 0; i < numbers.Length; i++)
                AssertNear(kernels, numbers[i], Math.Tanh(numbers[i]), results[i], 3e-7);
        }
    }

    [Fact]
    public void Attend_OneScoreFarAboveTheOthers_TakesItsValueAlone()
    {
        const int width = 24,
            count = 13;
        float[] query = new float[width],
            keys = new float[count * width];
        query[0] = 1;
        for (int k = 0; k < count; k++)
            keys[k * width] = k == 6 ? 3000 : -3000 - k;
        float[] values = Numbers(new Random(4), count * width);
        foreach (CpuKernels kernels in All)
        {
            Assert.Equal(values.AsSpan(6 * width, width).ToArray(), Attend(kernels, query, keys, values, width, count));
        }
    }

    [Fact]
    public void Attend_AScoreThatIsNoNumber_ReachesTheResult()
    {
        const int width = 20;
        Random random = new(5);
        foreach (CpuKernels kernels in All)
        {
            foreach (int count in new[] { 1, 6, 18 })
            {
                for (int wrong = 0; wrong < count; wrong++)
                {
                    float[] keys = Numbers(random, count * width);
                    keys[wrong * width + wrong % width] = float.NaN;
                    float[] result = Attend(kernels, Numbers(random, width), keys, Numbers(random, count * width), width, count);
                    Assert.True(Array.TrueForAll(result, float.IsNaN), $"{kernels.Tier}: key {wrong} of {count}");
                }
            }
        }
    }

    [Fact]
    public void LogSum_ALargeVocabulary_IsExactToTheLastDigits()
    {
        Random random = new(6);
        float[] scores = [.. Enumerable.Range(0, 62_779).Select(_ => random.NextSingle() * 12 - 6)];
        double largest = scores.Max();
        double exact = largest + Math.Log(scores.Sum(s => Math.Exp(s - largest)));
        foreach (CpuKernels kernels in All)
        {
            float sum;
            fixed (float* x = scores)
                sum = kernels.LogSum(x, scores.Length);
            AssertNear(kernels, scores.Length, exact, sum, 2e-7);
        }
    }

    [Fact]
    public void Swish_FarBelowZero_IsZeroUnlessItIsInfinite()
    {
        float[] numbers = [-100, -1e10f, -1e37f, -3e38f, 90, 3e38f, float.NegativeInfinity, float.PositiveInfinity, float.NaN];
        foreach (CpuKernels kernels in All)
        {
            // Each in every place of a vector, and in what is left behind the vectors.
            foreach (int count in new[] { 16, 19 })
            {
                float[] x = new float[count],
                    results = new float[count];
                foreach (float number in numbers)
                {
                    Array.Fill(x, number);
                    fixed (
                        float* s = x,
                            r = results
                    )
                        kernels.Apply(s, UnaryKind.Swish, r, count);
                    foreach (float result in results)
                    {
                        if (float.IsFinite(number))
                            AssertNear(kernels, number, Math.Max(number, 0), result, 1e-6, 1e-30);
                        else
                            Assert.False(float.IsFinite(result), $"{kernels.Tier} gives {result:R} for {number}");
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(-3e19f, 3e19f)]
    [InlineData(-3e38f, 3e38f)]
    [InlineData(-1e38f, 3e38f)]
    public void Norms_OfRowsWhoseSquaresPassF32_EqualTheExactOnes(float low, float high)
    {
        foreach (CpuKernels kernels in All)
        {
            foreach (int columns in new[] { 16, 38 })
            {
                float[] x = [.. Enumerable.Range(0, columns).Select(i => i < columns / 2 ? low : high)],
                    zeros = new float[columns],
                    ones = new float[columns],
                    results = new float[columns];
                Array.Fill(ones, 1);
                double root = Math.Sqrt(((double)low * low + (double)high * high) / 2);
                fixed (
                    float* s = x,
                        z = zeros,
                        o = ones,
                        r = results
                )
                {
                    kernels.Normalize(s, o, 1e-6f, r, columns);
                    for (int i = 0; i < columns; i++)
                        AssertNear(kernels, x[i], x[i] / root, results[i], 1e-6);
                    kernels.AddNormalize(s, z, o, z, 1e-6f, r, columns);
                    for (int i = 0; i < columns; i++)
                        AssertNear(kernels, x[i], x[i] == low ? -1 : 1, results[i], 1e-6);
                }
            }
        }
    }

    private static float[] Attend(CpuKernels kernels, float[] query, float[] keys, float[] values, int width, int count)
    {
        float[] scores = new float[AttentionRows.ScoreNumbers(1, 1, count)],
            result = new float[width];
        int[] range = [0, count];
        fixed (
            float* q = query,
                k = keys,
                v = values,
                s = scores,
                r = result
        )
        fixed (int* ranges = range)
        {
            AttentionRows rows = new()
            {
                Queries = q,
                QueryStride = width,
                Rows = 1,
                Keys = k,
                Values = v,
                KeyStride = width,
                ValueStride = width,
                Ranges = ranges,
                Heads = 1,
                HeadsPerKey = 1,
                Width = width,
                Scale = 1,
                Scores = s,
                Result = r,
                ResultStride = width,
            };
            kernels.Attend(&rows);
        }

        return result;
    }

    private static void AssertNear(
        CpuKernels kernels,
        float x,
        double expected,
        float actual,
        double relative,
        double absolute = 0
    )
    {
        double tolerance = relative * Math.Abs(expected) + absolute;
        if (!(Math.Abs(expected - actual) <= tolerance))
            Assert.Fail($"{kernels.Tier} gives {actual:R} for {x:R}, expected {expected:R}");
    }

    // The integral of the normal density, by Simpson's rule from 0 on; beyond 8 what is missing is below 1e-15.
    private static double Normal(double x)
    {
        const int steps = 200;
        double end = Math.Min(Math.Abs(x), 8),
            width = end / steps,
            sum = Density(0) + Density(end);
        for (int i = 1; i < steps; i++)
            sum += Density(i * width) * (i % 2 == 0 ? 2 : 4);
        double half = sum * width / 3;
        return x < 0 ? 0.5 - half : 0.5 + half;
    }

    private static double Density(double x) => Math.Exp(-x * x / 2) / Math.Sqrt(2 * Math.PI);

    private static float[] Numbers(Random random, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => random.NextSingle() * 2 - 1)];
}
