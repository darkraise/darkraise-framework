using System.Reflection;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// Spec 6.4: AVIF output bytes are the same on every system, so nothing under Darkraise.Imaging.Codecs.Avif calls a
// transcendental function, whose result differs between math libraries, or a fused multiply-add, which rounds once
// where the ported C rounds twice. Square roots are IEEE-exact and are taken only inside Av1Math.
public sealed class AvifDeterminismGuardTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private const string AvifNamespace = "Darkraise.Imaging.Codecs.Avif";
    private const string Av1MathName = "Darkraise.Imaging.Codecs.Avif.Av1.Rd.Av1Math";

    private static readonly HashSet<string> s_transcendental = new(StringComparer.Ordinal)
    {
        "Log",
        "Log2",
        "Log10",
        "LogP1",
        "Log2P1",
        "Log10P1",
        "Exp",
        "Exp2",
        "Exp10",
        "ExpM1",
        "Exp2M1",
        "Exp10M1",
        "Pow",
        "Sqrt",
        "Cbrt",
        "RootN",
        "Hypot",
        "Sin",
        "Cos",
        "Tan",
        "SinCos",
        "SinPi",
        "CosPi",
        "TanPi",
        "SinCosPi",
        "Asin",
        "Acos",
        "Atan",
        "Atan2",
        "AsinPi",
        "AcosPi",
        "AtanPi",
        "Atan2Pi",
        "Sinh",
        "Cosh",
        "Tanh",
        "Asinh",
        "Acosh",
        "Atanh",
    };

    [Fact]
    public void No_transcendental_calls()
    {
        Type[] avif =
        [
            .. typeof(AvifCodec)
                .Assembly.GetTypes()
                .Where(t => t.Namespace?.StartsWith(AvifNamespace, StringComparison.Ordinal) == true),
        ];
        Assert.Contains(avif, type => type.FullName == Av1MathName);

        string[] convictions = [.. Convictions(avif).Order(StringComparer.Ordinal)];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void The_check_catches_each_kind_of_call()
    {
        string[] convictions = [.. Convictions([typeof(Probe), .. typeof(Probe).GetNestedTypes(BindingFlags.NonPublic)])];

        Assert.Contains(convictions, c => c.EndsWith("-> System.Math.Log", StringComparison.Ordinal));
        Assert.Contains(convictions, c => c.EndsWith("-> System.MathF.Exp", StringComparison.Ordinal));
        Assert.Contains(convictions, c => c.EndsWith("-> System.Double.Pow", StringComparison.Ordinal));
        Assert.Contains(convictions, c => c.EndsWith("-> System.Math.Sqrt", StringComparison.Ordinal));
        Assert.Contains(convictions, c => c.EndsWith("-> System.Math.FusedMultiplyAdd", StringComparison.Ordinal));
        Assert.Contains(
            convictions,
            c => c.EndsWith("-> System.Runtime.Intrinsics.Vector128.FusedMultiplyAdd", StringComparison.Ordinal)
        );
        Assert.Contains(
            convictions,
            c => c.Contains("+<>c.", StringComparison.Ordinal) && c.EndsWith("-> System.Math.Sqrt", StringComparison.Ordinal)
        );
    }

    private static IEnumerable<string> Convictions(IEnumerable<Type> types)
    {
        foreach (Type type in types)
        {
            bool inAv1Math = type.FullName == Av1MathName || type.DeclaringType?.FullName == Av1MathName;
            IEnumerable<MethodBase> methods =
            [
                .. type.GetMethods(Declared),
                .. type.GetConstructors(Declared),
                .. type.TypeInitializer is { } initializer ? [initializer] : Array.Empty<MethodBase>(),
            ];
            foreach (MethodBase method in methods)
            {
                foreach (MethodBase callee in IlTypeReferences.Members(method).OfType<MethodBase>())
                {
                    if (Forbidden(callee, inAv1Math))
                        yield return $"{type.FullName}.{method.Name} -> {callee.DeclaringType?.FullName}.{callee.Name}";
                }
            }
        }
    }

    private static bool Forbidden(MethodBase callee, bool inAv1Math)
    {
        Type? declaring = callee.DeclaringType;
        if (
            callee.Name.Contains("FusedMultiply", StringComparison.Ordinal)
            || declaring?.FullName?.StartsWith("System.Runtime.Intrinsics.X86.Fma", StringComparison.Ordinal) == true
        )
            return true;
        bool mathType =
            declaring == typeof(Math)
            || declaring == typeof(MathF)
            || declaring == typeof(double)
            || declaring == typeof(float)
            || declaring == typeof(Half);
        if (!mathType || !s_transcendental.Contains(callee.Name))
            return false;
        return !(inAv1Math && callee.Name == "Sqrt");
    }

    private static class Probe
    {
        public static double Calls(double x, float y)
        {
            Func<double, double> lambda = v => Math.Sqrt(v);
            return Math.Log(x)
                + MathF.Exp(y)
                + double.Pow(x, 2)
                + Math.FusedMultiplyAdd(x, x, x)
                + Vector128.FusedMultiplyAdd(Vector128.Create(x), Vector128.Create(x), Vector128.Create(x)).ToScalar()
                + lambda(x);
        }
    }
}
