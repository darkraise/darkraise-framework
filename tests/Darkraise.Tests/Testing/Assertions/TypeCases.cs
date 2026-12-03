// The cases feed xUnit the edge inputs its analyzers steer callers away from: that is what they compare.
#pragma warning disable xUnit2007, xUnit2018, xUnit2032
using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

internal static partial class DifferentialCases
{
    public static IReadOnlyList<DifferentialCase> Types => field ??= [.. ExactTypes(), .. AssignableTypes()];

    private static IEnumerable<DifferentialCase> ExactTypes()
    {
        const string exact = "Assert.IsType<T>(object)";
        const string chosen = "Assert.IsType<T>(object, bool)";
        object argument = new ArgumentException("a");
        object derived = new ArgumentNullException("p");
        object unrelated = new InvalidOperationException("x");
        yield return Case(
            exact,
            "exact type",
            true,
            () => X.IsType<ArgumentException>(argument),
            () => D.IsType<ArgumentException>(argument)
        );
        yield return Case(
            exact,
            "derived type",
            false,
            () => X.IsType<ArgumentException>(derived),
            () => D.IsType<ArgumentException>(derived)
        );
        yield return Case(
            exact,
            "unrelated type",
            false,
            () => X.IsType<ArgumentException>(unrelated),
            () => D.IsType<ArgumentException>(unrelated)
        );
        yield return Case(exact, "null", false, () => X.IsType<ArgumentException>(null), () => D.IsType<ArgumentException>(null));
        yield return Case(exact, "boxed int", true, () => X.IsType<int>(5), () => D.IsType<int>(5));
        yield return Case(exact, "boxed int as int?", false, () => X.IsType<int?>(5), () => D.IsType<int?>(5));
        yield return Case(exact, "interface", false, () => X.IsType<IComparable>(5), () => D.IsType<IComparable>(5));
        yield return Case(
            chosen,
            "exact type, exact match",
            true,
            () => X.IsType<ArgumentException>(argument, true),
            () => D.IsType<ArgumentException>(argument, true)
        );
        yield return Case(
            chosen,
            "derived type, exact match",
            false,
            () => X.IsType<ArgumentException>(derived, true),
            () => D.IsType<ArgumentException>(derived, true)
        );
        yield return Case(
            chosen,
            "derived type, compatible match",
            true,
            () => X.IsType<ArgumentException>(derived, false),
            () => D.IsType<ArgumentException>(derived, false)
        );
        yield return Case(
            chosen,
            "unrelated type, compatible match",
            false,
            () => X.IsType<ArgumentException>(unrelated, false),
            () => D.IsType<ArgumentException>(unrelated, false)
        );
        yield return Case(
            chosen,
            "null, compatible match",
            false,
            () => X.IsType<ArgumentException>(null, false),
            () => D.IsType<ArgumentException>(null, false)
        );
        yield return Case(
            chosen,
            "interface, compatible match",
            true,
            () => X.IsType<IComparable>(5, false),
            () => D.IsType<IComparable>(5, false)
        );
    }

    private static IEnumerable<DifferentialCase> AssignableTypes()
    {
        const string assignable = "Assert.IsAssignableFrom<T>(object)";
        object derived = new ArgumentNullException("p");
        yield return Case(
            assignable,
            "exact type",
            true,
            () => X.IsAssignableFrom<ArgumentException>(new ArgumentException("a")),
            () => D.IsAssignableFrom<ArgumentException>(new ArgumentException("a"))
        );
        yield return Case(
            assignable,
            "derived type",
            true,
            () => X.IsAssignableFrom<ArgumentException>(derived),
            () => D.IsAssignableFrom<ArgumentException>(derived)
        );
        yield return Case(
            assignable,
            "interface",
            true,
            () => X.IsAssignableFrom<IComparable>(5),
            () => D.IsAssignableFrom<IComparable>(5)
        );
        yield return Case(
            assignable,
            "base type",
            false,
            () => X.IsAssignableFrom<ArgumentNullException>(new ArgumentException("a")),
            () => D.IsAssignableFrom<ArgumentNullException>(new ArgumentException("a"))
        );
        yield return Case(
            assignable,
            "unrelated type",
            false,
            () => X.IsAssignableFrom<ArgumentException>(new InvalidOperationException("x")),
            () => D.IsAssignableFrom<ArgumentException>(new InvalidOperationException("x"))
        );
        yield return Case(
            assignable,
            "null",
            false,
            () => X.IsAssignableFrom<ArgumentException>(null),
            () => D.IsAssignableFrom<ArgumentException>(null)
        );
        yield return Case(
            assignable,
            "boxed int as int?",
            true,
            () => X.IsAssignableFrom<int?>(5),
            () => D.IsAssignableFrom<int?>(5)
        );
    }
}
