// CA1859: a probe is read through its IL, so its return type is whatever makes the compiler keep what the body names.
#pragma warning disable CA1859

using System.Reflection;
using System.Text;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

public sealed class IlTypeReferencesTests
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    [Fact]
    public void Members_YieldsTypeConstructorFieldAndMethodInIlOrder()
    {
        MemberInfo[] expected =
        [
            typeof(List<int>),
            typeof(StringBuilder).GetConstructor(Type.EmptyTypes)!,
            typeof(string).GetField(nameof(string.Empty))!,
            typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!,
        ];

        MemberInfo[] found = [.. IlTypeReferences.Members(Probe(nameof(OrderProbe))).Where(expected.Contains)];

        Assert.Equal(expected, found);
    }

    [Fact]
    public void Members_YieldsAMethodGroupTarget()
    {
        MethodInfo target = typeof(string).GetMethod(nameof(string.IsInterned), [typeof(string)])!;

        Assert.Contains(target, IlTypeReferences.Members(Probe(nameof(MethodGroupProbe))));
    }

    [Fact]
    public void Members_OfAMethodWithoutABody_IsEmpty()
    {
        MethodInfo dispose = typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose))!;

        Assert.Empty(IlTypeReferences.Members(dispose));
    }

    [Fact]
    public void Of_StillNamesDeclaringSignatureAndTokenTypes()
    {
        IReadOnlySet<Type> found = IlTypeReferences.Of(typeof(TypeProbe));

        Assert.Contains(typeof(string), found);
        Assert.Contains(typeof(Uri), found);
    }

    private static MethodInfo Probe(string name) => typeof(IlTypeReferencesTests).GetMethod(name, PrivateStatic)!;

    // A discarded typeof is dropped by the compiler, so the probe stores it.
    private static object OrderProbe(List<object> sink)
    {
        sink.Add(typeof(List<int>));
        var builder = new StringBuilder();
        builder.Append(string.Empty);
        sink.Add(string.Concat("a", builder.ToString()));
        return sink;
    }

    private static Func<string, string?> MethodGroupProbe()
    {
        return string.IsInterned;
    }

    private static class TypeProbe
    {
        public static Type Probe(string a, string b)
        {
            _ = string.Concat(a, b);
            return typeof(Uri);
        }
    }
}
