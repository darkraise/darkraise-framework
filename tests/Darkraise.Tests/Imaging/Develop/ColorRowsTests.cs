using System.Reflection;
using System.Runtime.Intrinsics;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class ColorRowsTests
{
    private static float[] Specials => SimdChecks.Specials;

    internal static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

    private static float[] Pairwise(float[] xs, float[] ys, Func<Vector256<float>, Vector256<float>, Vector256<float>> f)
    {
        var output = new float[xs.Length];
        for (int i = 0; i < xs.Length; i += 8)
            f(Vector256.Create((ReadOnlySpan<float>)xs.AsSpan(i, 8)), Vector256.Create((ReadOnlySpan<float>)ys.AsSpan(i, 8)))
                .CopyTo(output.AsSpan(i, 8));
        return output;
    }

    private static float[] Pairwise(float[] xs, float[] ys, Func<Vector128<float>, Vector128<float>, Vector128<float>> f)
    {
        var output = new float[xs.Length];
        for (int i = 0; i < xs.Length; i += 4)
            f(Vector128.Create((ReadOnlySpan<float>)xs.AsSpan(i, 4)), Vector128.Create((ReadOnlySpan<float>)ys.AsSpan(i, 4)))
                .CopyTo(output.AsSpan(i, 4));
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
        var max = Pairwise(xs, ys, (Func<Vector256<float>, Vector256<float>, Vector256<float>>)ColorRows.Max);
        var min = Pairwise(xs, ys, (Func<Vector256<float>, Vector256<float>, Vector256<float>>)ColorRows.Min);
        var max128 = Pairwise(xs, ys, (Func<Vector128<float>, Vector128<float>, Vector128<float>>)ColorRows.Max);
        var min128 = Pairwise(xs, ys, (Func<Vector128<float>, Vector128<float>, Vector128<float>>)ColorRows.Min);
        for (int i = 0; i < xs.Length; i++)
        {
            string pair = $"(0x{Bits(xs[i]):X8}, 0x{Bits(ys[i]):X8})";
            int expectedMax = Bits(Rule(xs[i], ys[i], max: true));
            int expectedMin = Bits(Rule(xs[i], ys[i], max: false));
            Assert.True(expectedMax == Bits(ColorRows.MaxScalar(xs[i], ys[i])), $"MaxScalar{pair}");
            Assert.True(expectedMax == Bits(max[i]), $"Max{pair} gave 0x{Bits(max[i]):X8}");
            Assert.True(expectedMin == Bits(ColorRows.MinScalar(xs[i], ys[i])), $"MinScalar{pair}");
            Assert.True(expectedMin == Bits(min[i]), $"Min{pair} gave 0x{Bits(min[i]):X8}");
            Assert.True(expectedMax == Bits(max128[i]), $"Max128{pair} gave 0x{Bits(max128[i]):X8}");
            Assert.True(expectedMin == Bits(min128[i]), $"Min128{pair} gave 0x{Bits(min128[i]):X8}");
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
}
