using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

internal static partial class DifferentialCases
{
    public static IReadOnlyList<DifferentialCase> Ranges => field ??= [.. InsideRange(), .. OutsideRange()];

    private static IEnumerable<DifferentialCase> InsideRange()
    {
        const string inRange = "Assert.InRange<T>(T, T, T)";
        yield return Case(inRange, "inside", true, () => X.InRange(5, 1, 10), () => D.InRange(5, 1, 10));
        yield return Case(inRange, "on the low bound", true, () => X.InRange(1, 1, 10), () => D.InRange(1, 1, 10));
        yield return Case(inRange, "on the high bound", true, () => X.InRange(10, 1, 10), () => D.InRange(10, 1, 10));
        yield return Case(inRange, "below", false, () => X.InRange(0, 1, 10), () => D.InRange(0, 1, 10));
        yield return Case(inRange, "above", false, () => X.InRange(11, 1, 10), () => D.InRange(11, 1, 10));
        yield return Case(inRange, "bounds reversed", false, () => X.InRange(5, 10, 1), () => D.InRange(5, 10, 1));
        yield return Case(inRange, "doubles inside", true, () => X.InRange(0.5, 0.0, 1.0), () => D.InRange(0.5, 0.0, 1.0));
        yield return Case(inRange, "NaN", false, () => X.InRange(double.NaN, 0.0, 1.0), () => D.InRange(double.NaN, 0.0, 1.0));
        yield return Case(inRange, "strings inside", true, () => X.InRange("b", "a", "c"), () => D.InRange("b", "a", "c"));
        yield return Case(inRange, "strings above", false, () => X.InRange("d", "a", "c"), () => D.InRange("d", "a", "c"));
        yield return Case(
            inRange,
            "null value",
            false,
            () => X.InRange<string>(null!, "a", "c"),
            () => D.InRange<string>(null!, "a", "c")
        );
        yield return Case(
            inRange,
            "runtime types differ",
            true,
            () => X.InRange<IComparable>(100, 0L, 2L),
            () => D.InRange<IComparable>(100, 0L, 2L)
        );
    }

    private static IEnumerable<DifferentialCase> OutsideRange()
    {
        const string notInRange = "Assert.NotInRange<T>(T, T, T)";
        yield return Case(notInRange, "below", true, () => X.NotInRange(0, 1, 10), () => D.NotInRange(0, 1, 10));
        yield return Case(notInRange, "above", true, () => X.NotInRange(11, 1, 10), () => D.NotInRange(11, 1, 10));
        yield return Case(notInRange, "inside", false, () => X.NotInRange(5, 1, 10), () => D.NotInRange(5, 1, 10));
        yield return Case(notInRange, "on the low bound", false, () => X.NotInRange(1, 1, 10), () => D.NotInRange(1, 1, 10));
        yield return Case(notInRange, "on the high bound", false, () => X.NotInRange(10, 1, 10), () => D.NotInRange(10, 1, 10));
        yield return Case(notInRange, "bounds reversed", true, () => X.NotInRange(5, 10, 1), () => D.NotInRange(5, 10, 1));
        yield return Case(
            notInRange,
            "null bound",
            false,
            () => X.NotInRange<string>("b", null!, "c"),
            () => D.NotInRange<string>("b", null!, "c")
        );
    }
}
