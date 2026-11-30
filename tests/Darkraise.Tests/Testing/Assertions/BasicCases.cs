// The cases feed xUnit the edge inputs its analyzers steer callers away from: that is what they compare.
#pragma warning disable xUnit2000, xUnit2002, xUnit2003, xUnit2005, xUnit2016, xUnit2020
using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

internal static partial class DifferentialCases
{
    private static readonly object Instance = new();
    private static readonly object Other = new();

    public static IReadOnlyList<DifferentialCase> Basic =>
        field ??= [
            Case("Assert.True(bool)", "true", true, () => X.True(true), () => D.True(true)),
            Case("Assert.True(bool)", "false", false, () => X.True(false), () => D.True(false)),
            Case("Assert.True(bool, string)", "true", true, () => X.True(true, "m"), () => D.True(true, "m")),
            Case("Assert.True(bool, string)", "false", false, () => X.True(false, "m"), () => D.True(false, "m")),
            Case("Assert.True(bool?)", "true", true, () => X.True((bool?)true), () => D.True((bool?)true)),
            Case("Assert.True(bool?)", "false", false, () => X.True((bool?)false), () => D.True((bool?)false)),
            Case("Assert.True(bool?)", "null", false, () => X.True((bool?)null), () => D.True((bool?)null)),
            Case("Assert.False(bool)", "false", true, () => X.False(false), () => D.False(false)),
            Case("Assert.False(bool)", "true", false, () => X.False(true), () => D.False(true)),
            Case("Assert.False(bool, string)", "false", true, () => X.False(false, "m"), () => D.False(false, "m")),
            Case("Assert.False(bool, string)", "true", false, () => X.False(true, "m"), () => D.False(true, "m")),
            Case("Assert.False(bool?)", "false", true, () => X.False((bool?)false), () => D.False((bool?)false)),
            Case("Assert.False(bool?)", "true", false, () => X.False((bool?)true), () => D.False((bool?)true)),
            Case("Assert.False(bool?)", "null", false, () => X.False((bool?)null), () => D.False((bool?)null)),
            Case("Assert.Null(object)", "null", true, () => X.Null((object?)null), () => D.Null((object?)null)),
            Case("Assert.Null(object)", "object", false, () => X.Null(Instance), () => D.Null(Instance)),
            Case("Assert.Null<T>(T?)", "no value", true, () => X.Null((int?)null), () => D.Null((int?)null)),
            Case("Assert.Null<T>(T?)", "a value", false, () => X.Null((int?)1), () => D.Null((int?)1)),
            Case("Assert.NotNull(object)", "object", true, () => X.NotNull(Instance), () => D.NotNull(Instance)),
            Case("Assert.NotNull(object)", "null", false, () => X.NotNull((object?)null), () => D.NotNull((object?)null)),
            Case(
                "Assert.NotNull<T>(T?)",
                "a value",
                true,
                () => X.Equal(3, X.NotNull((int?)3)),
                () => X.Equal(3, D.NotNull((int?)3))
            ),
            Case("Assert.NotNull<T>(T?)", "no value", false, () => X.NotNull((int?)null), () => D.NotNull((int?)null)),
            Case(
                "Assert.Same(object, object)",
                "one instance",
                true,
                () => X.Same(Instance, Instance),
                () => D.Same(Instance, Instance)
            ),
            Case(
                "Assert.Same(object, object)",
                "two instances",
                false,
                () => X.Same(Instance, Other),
                () => D.Same(Instance, Other)
            ),
            Case("Assert.Same(object, object)", "two nulls", true, () => X.Same(null, null), () => D.Same(null, null)),
            Case(
                "Assert.Same(object, object)",
                "equal boxed values",
                false,
                () => X.Same((object)1, (object)1),
                () => D.Same((object)1, (object)1)
            ),
            Case(
                "Assert.NotSame(object, object)",
                "two instances",
                true,
                () => X.NotSame(Instance, Other),
                () => D.NotSame(Instance, Other)
            ),
            Case(
                "Assert.NotSame(object, object)",
                "one instance",
                false,
                () => X.NotSame(Instance, Instance),
                () => D.NotSame(Instance, Instance)
            ),
            Case("Assert.Fail(string)", "a message", false, () => X.Fail("m"), () => D.Fail("m")),
        ];
}
