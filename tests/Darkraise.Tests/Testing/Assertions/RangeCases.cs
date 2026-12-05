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
        yield return Case(
            inRange,
            "enum inside",
            true,
            () => X.InRange(DayOfWeek.Wednesday, DayOfWeek.Monday, DayOfWeek.Friday),
            () => D.InRange(DayOfWeek.Wednesday, DayOfWeek.Monday, DayOfWeek.Friday)
        );
        yield return Case(
            inRange,
            "enum above",
            false,
            () => X.InRange(DayOfWeek.Saturday, DayOfWeek.Monday, DayOfWeek.Friday),
            () => D.InRange(DayOfWeek.Saturday, DayOfWeek.Monday, DayOfWeek.Friday)
        );
        yield return Case(
            inRange,
            "untyped comparable struct inside",
            true,
            () => X.InRange(new Untyped(5), new Untyped(1), new Untyped(10)),
            () => D.InRange(new Untyped(5), new Untyped(1), new Untyped(10))
        );
        yield return Case(
            inRange,
            "untyped comparable struct below",
            false,
            () => X.InRange(new Untyped(0), new Untyped(1), new Untyped(10)),
            () => D.InRange(new Untyped(0), new Untyped(1), new Untyped(10))
        );
        yield return Case(
            inRange,
            "a struct comparable both ways answers with CompareTo(T)",
            true,
            () => X.InRange(new TypedFirst(0), new TypedFirst(1), new TypedFirst(10)),
            () => D.InRange(new TypedFirst(0), new TypedFirst(1), new TypedFirst(10))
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
        yield return Case(
            notInRange,
            "enum above",
            true,
            () => X.NotInRange(DayOfWeek.Saturday, DayOfWeek.Monday, DayOfWeek.Friday),
            () => D.NotInRange(DayOfWeek.Saturday, DayOfWeek.Monday, DayOfWeek.Friday)
        );
        yield return Case(
            notInRange,
            "enum inside",
            false,
            () => X.NotInRange(DayOfWeek.Wednesday, DayOfWeek.Monday, DayOfWeek.Friday),
            () => D.NotInRange(DayOfWeek.Wednesday, DayOfWeek.Monday, DayOfWeek.Friday)
        );
    }

    private readonly struct Untyped(int value) : IComparable
    {
        public int Value { get; } = value;

        public int CompareTo(object? obj) => obj is Untyped other ? Value.CompareTo(other.Value) : 1;
    }

    // CompareTo(T) finds any two values equal; CompareTo(object) orders them by value.
    private readonly struct TypedFirst(int value) : IComparable<TypedFirst>, IComparable
    {
        public int Value { get; } = value;

        public int CompareTo(TypedFirst other) => 0;

        public int CompareTo(object? obj) => obj is TypedFirst other ? Value.CompareTo(other.Value) : 1;
    }
}
