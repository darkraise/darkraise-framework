using System.Reflection;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class ColorRowsTests
{
    // Signed zeros, NaNs with two payloads and both signs, infinities, and ordinary values: every case
    // where Math.Max, Math.Min and Math.Clamp are defined by more than an ordinary comparison.
    internal static readonly float[] Specials =
    [
        0f,
        -0f,
        1f,
        -1f,
        0.5f,
        -0.5f,
        2f,
        float.Epsilon,
        -float.Epsilon,
        1e-6f,
        1e-7f,
        float.PositiveInfinity,
        float.NegativeInfinity,
        float.NaN,
        BitConverter.Int32BitsToSingle(0x7FC00001),
        BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00002)),
    ];

    internal static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

    /// <summary><paramref name="f"/> over every value, eight at a time, padding the last vector with zeros.</summary>
    internal static float[] Lanewise(float[] values, Func<Vector256<float>, Vector256<float>> f)
    {
        var padded = new float[(values.Length + 7) / 8 * 8];
        values.CopyTo(padded, 0);
        var output = new float[padded.Length];
        for (int i = 0; i < padded.Length; i += 8)
            f(Vector256.Create((ReadOnlySpan<float>)padded.AsSpan(i, 8))).CopyTo(output.AsSpan(i, 8));
        return output[..values.Length];
    }

    internal static void SameBits(float[] inputs, float[] expected, float[] actual, string what)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                Bits(expected[i]) == Bits(actual[i]),
                $"{what} of 0x{Bits(inputs[i]):X8} ({inputs[i]}): 0x{Bits(actual[i]):X8} where the scalar gives 0x{Bits(expected[i]):X8}"
            );
    }

    private static float[] Pairwise(float[] xs, float[] ys, Func<Vector256<float>, Vector256<float>, Vector256<float>> f)
    {
        var output = new float[xs.Length];
        for (int i = 0; i < xs.Length; i += 8)
            f(Vector256.Create((ReadOnlySpan<float>)xs.AsSpan(i, 8)), Vector256.Create((ReadOnlySpan<float>)ys.AsSpan(i, 8)))
                .CopyTo(output.AsSpan(i, 8));
        return output;
    }

    // IEEE 754:2019 maximum and minimum returning one operand's bits unchanged: a NaN wins, x when both are; of
    // +0 and -0 the maximum is +0 and the minimum -0.
    private static float Rule(float x, float y, bool max)
    {
        if (float.IsNaN(x))
            return x;
        if (float.IsNaN(y))
            return y;
        if (x == 0f && y == 0f && Bits(x) != Bits(y))
            return max ? 0f : -0f;
        if (max)
            return y > x ? y : x;
        return y < x ? y : x;
    }

    [Fact]
    public void MaxAndMin_FollowTheIeeeMaximumAndMinimum()
    {
        var xs = Specials.SelectMany(x => Specials.Select(_ => x)).ToArray();
        var ys = Specials.SelectMany(_ => Specials).ToArray();
        var max = Pairwise(xs, ys, ColorRows.Max);
        var min = Pairwise(xs, ys, ColorRows.Min);
        for (int i = 0; i < xs.Length; i++)
        {
            string pair = $"(0x{Bits(xs[i]):X8}, 0x{Bits(ys[i]):X8})";
            int expectedMax = Bits(Rule(xs[i], ys[i], max: true));
            int expectedMin = Bits(Rule(xs[i], ys[i], max: false));
            Assert.True(expectedMax == Bits(ColorRows.MaxScalar(xs[i], ys[i])), $"MaxScalar{pair}");
            Assert.True(expectedMax == Bits(max[i]), $"Max{pair} gave 0x{Bits(max[i]):X8}");
            Assert.True(expectedMin == Bits(ColorRows.MinScalar(xs[i], ys[i])), $"MinScalar{pair}");
            Assert.True(expectedMin == Bits(min[i]), $"Min{pair} gave 0x{Bits(min[i]):X8}");
        }
    }

    [Fact]
    public void The_scalar_stages_use_the_rule()
    {
        MethodInfo[] forbidden =
        [
            typeof(Math).GetMethod(nameof(Math.Max), [typeof(float), typeof(float)])!,
            typeof(Math).GetMethod(nameof(Math.Min), [typeof(float), typeof(float)])!,
            typeof(MathF).GetMethod(nameof(MathF.Max), [typeof(float), typeof(float)])!,
            typeof(MathF).GetMethod(nameof(MathF.Min), [typeof(float), typeof(float)])!,
        ];
        Type[] owners = [typeof(CompiledDevelopPlan), typeof(DehazeOp), typeof(ClarityOp)];
        List<string> calls = [];
        foreach (Type owner in owners.SelectMany(WithNested))
        foreach (MethodBase method in owner.GetMethods(Declared).Cast<MethodBase>().Concat(owner.GetConstructors(Declared)))
        foreach (MemberInfo member in IlTypeReferences.Members(method))
            if (member is MethodInfo called && forbidden.Contains(called))
                calls.Add($"{owner.Name}.{method.Name} calls {called.DeclaringType!.Name}.{called.Name}");
        Assert.True(calls.Count == 0, string.Join("\n", calls));
    }

    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static IEnumerable<Type> WithNested(Type type) =>
        type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(WithNested).Prepend(type);

    [Fact]
    public void Clamp_MirrorsMathClamp()
    {
        var zero = Vector256<float>.Zero;
        var one = Vector256.Create(1f);
        var actual = Lanewise(Specials, v => ColorRows.Clamp(v, zero, one));
        SameBits(Specials, [.. Specials.Select(v => Math.Clamp(v, 0f, 1f))], actual, "Clamp");
    }

    [Fact]
    public void Gather_ReadsEachLanesIndex()
    {
        var table = Enumerable.Range(0, 100).Select(k => k * 0.5f + 0.25f).ToArray();
        int[] index = [0, 99, 5, 17, 42, 1, 98, 63];
        var gathered = ColorRows.Gather(table, Vector256.Create((ReadOnlySpan<int>)index));
        for (int k = 0; k < 8; k++)
            Assert.Equal(table[index[k]], gathered.GetElement(k));
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(17)]
    public void SampleUnitLut_MirrorsTheScalarSampler(int size)
    {
        var rng = new Random(size);
        var lut = Enumerable.Range(0, size).Select(_ => (float)rng.NextDouble()).ToArray();
        var inputs = new List<float>();
        for (int k = 0; k < size; k++)
        {
            float v = k / (float)(size - 1);
            inputs.AddRange([v, MathF.BitDecrement(v), MathF.BitIncrement(v)]);
        }
        inputs.AddRange(Specials);
        for (int k = 0; k < 2000; k++)
            inputs.Add((float)(rng.NextDouble() * 1.6 - 0.3));
        float[] values = [.. inputs];

        var actual = Lanewise(values, v => ColorRows.SampleUnitLut(lut, v));
        SameBits(values, [.. values.Select(v => CompiledDevelopPlan.SampleUnitLut(lut, v))], actual, "SampleUnitLut");
    }

    [Fact]
    public void PerLane_AppliesTheFunctionToEachLane()
    {
        var actual = Lanewise(Specials, v => ColorRows.PerLane(v, MathF.Sqrt));
        SameBits(Specials, [.. Specials.Select(MathF.Sqrt)], actual, "PerLane(Sqrt)");
    }

    [Fact]
    public void VectorApply_IsTheScalarApply_BitForBit()
    {
        var m = Matrix3.SRgbToXyz.Inverse().Multiply(Matrix3.ProPhotoToXyz);
        var rng = new Random(6);
        var inputs = new List<float>(Specials);
        for (int k = 0; k < 2000; k++)
            inputs.Add((float)(rng.NextDouble() * 2.4 - 0.7));
        float[] x = [.. inputs];
        float[] y = [.. inputs.Select((_, i) => inputs[(i * 7 + 3) % inputs.Count])];
        float[] z = [.. inputs.Select((_, i) => inputs[(i * 13 + 5) % inputs.Count])];
        int n = x.Length / 8 * 8;
        for (int i = 0; i < n; i += 8)
        {
            m.Apply(
                Vector256.Create((ReadOnlySpan<float>)x.AsSpan(i, 8)),
                Vector256.Create((ReadOnlySpan<float>)y.AsSpan(i, 8)),
                Vector256.Create((ReadOnlySpan<float>)z.AsSpan(i, 8)),
                out var ox,
                out var oy,
                out var oz
            );
            for (int k = 0; k < 8; k++)
            {
                m.Apply(x[i + k], y[i + k], z[i + k], out float ex, out float ey, out float ez);
                Assert.Equal(Bits(ex), Bits(ox.GetElement(k)));
                Assert.Equal(Bits(ey), Bits(oy.GetElement(k)));
                Assert.Equal(Bits(ez), Bits(oz.GetElement(k)));
            }
        }
    }
}
