using System.Reflection;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heif.Writing;

// HEIC output bytes are the same on every system, and so are AVIF's, whose colour conversion and container are written
// here (AvifDeterminismGuardTests holds the AV1 encoder). So the HEIC and HEIF code, with the decoder's stages the encoder
// predicts from, calls only mathematical functions whose result IEEE 754 or their definition fixes: no transcendental
// function, whose result differs between math libraries, no estimate, and no fused multiply-add, which rounds once where
// the ported C rounds twice.
public sealed class HeifDeterminismGuardTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly string[] s_namespaces = ["Darkraise.Imaging.Codecs.Heic", "Darkraise.Imaging.Codecs.Heif"];

    private static readonly HashSet<Type> s_mathTypes =
    [
        typeof(Math),
        typeof(MathF),
        typeof(double),
        typeof(float),
        typeof(Half),
    ];

    // A square root is correctly rounded everywhere.
    private static readonly HashSet<string> s_exact = new(StringComparer.Ordinal)
    {
        "Abs",
        "Clamp",
        "DivRem",
        "Floor",
        "Max",
        "Min",
        "ScaleB",
        "Sign",
        "Sqrt",
    };

    private static readonly HashSet<string> s_inexactVector = new(StringComparer.Ordinal)
    {
        "Cos",
        "Exp",
        "Hypot",
        "Log",
        "Log2",
        "Sin",
        "SinCos",
    };

    [Fact]
    public void Only_exact_functions_are_called()
    {
        Type[] types = [.. typeof(RgbToYuv).Assembly.GetTypes().Where(IsScanned)];
        Assert.Contains(typeof(RgbToYuv), types);
        Assert.Contains(typeof(HeifStillWriter), types);
        Assert.Contains(typeof(HevcCtuSearch), types);
        Assert.Contains(typeof(HevcResidualCoder), types);

        string[] convictions = [.. Convictions(types).Order(StringComparer.Ordinal)];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void The_check_catches_each_kind_of_call()
    {
        IEnumerable<string> convictions = Convictions([typeof(Probe), .. typeof(Probe).GetNestedTypes(BindingFlags.NonPublic)]);

        Assert.Equal(
            [
                "System.Double.Pow",
                "System.Math.FusedMultiplyAdd",
                "System.Math.Log",
                "System.MathF.Exp",
                "System.Runtime.Intrinsics.Vector128.FusedMultiplyAdd",
                "System.Runtime.Intrinsics.Vector128.Log",
                "System.Single.ReciprocalSqrtEstimate",
            ],
            convictions.Select(c => c.Split(" -> ")[1]).Order(StringComparer.Ordinal)
        );
    }

    private static bool IsScanned(Type type) =>
        s_namespaces.Any(n => type.Namespace == n || type.Namespace?.StartsWith($"{n}.", StringComparison.Ordinal) == true);

    private static IEnumerable<string> Convictions(IEnumerable<Type> types)
    {
        foreach (Type type in types)
        {
            IEnumerable<MethodBase> methods =
            [
                .. type.GetMethods(Declared),
                .. type.GetConstructors(Declared),
                .. type.TypeInitializer is { } initializer ? [initializer] : Array.Empty<MethodBase>(),
            ];
            foreach (MethodBase method in methods)
            {
                foreach (MethodBase callee in IlTypeReferences.Members(method).OfType<MethodBase>().Where(IsInexact))
                    yield return $"{type.FullName}.{method.Name} -> {callee.DeclaringType?.FullName}.{callee.Name}";
            }
        }
    }

    private static bool IsInexact(MethodBase callee)
    {
        if (callee.DeclaringType is not { } type)
            return false;
        if (s_mathTypes.Contains(type))
            return !s_exact.Contains(callee.Name);
        return type.Namespace?.StartsWith("System.Runtime.Intrinsics", StringComparison.Ordinal) == true
            && (
                type.Name == "Fma"
                || callee.Name.Contains("FusedMultiply", StringComparison.Ordinal)
                || callee.Name.Contains("Estimate", StringComparison.Ordinal)
                || s_inexactVector.Contains(callee.Name)
            );
    }

    private static class Probe
    {
        public static double Calls(double x, float y)
        {
            Func<double, double> lambda = v => Math.Log(v);
            Vector128<double> vector = Vector128.Create(Math.Sqrt(Math.Abs(x)));
            return MathF.Exp(y)
                + double.Pow(x, 2)
                + float.ReciprocalSqrtEstimate(y)
                + Math.FusedMultiplyAdd(x, x, x)
                + Vector128.FusedMultiplyAdd(vector, vector, vector).ToScalar()
                + Vector128.Log(vector).ToScalar()
                + lambda(x);
        }
    }
}
