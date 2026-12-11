// The cases feed xUnit the edge inputs its analyzers steer callers away from: that is what they compare.
#pragma warning disable xUnit2000, xUnit2002, xUnit2003, xUnit2005, xUnit2016, xUnit2020
using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

internal static partial class DifferentialCases
{
    private const string Composed = "é";
    private const string Decomposed = "é";
    private static readonly DateTime Noon = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset NoonUtc = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<DifferentialCase> Equality =>
        field ??= [
            .. GenericEqual(),
            .. ValueTypeEqual(),
            .. GenericNotEqual(),
            .. StringEqual(),
            .. NumericEqual(),
            .. DateEqual(),
        ];

    private static IEnumerable<DifferentialCase> GenericEqual()
    {
        const string o = "Assert.Equal<T>(T, T)";
        yield return Case(o, "equal ints", true, () => X.Equal(1, 1), () => D.Equal(1, 1));
        yield return Case(o, "different ints", false, () => X.Equal(1, 2), () => D.Equal(1, 2));
        yield return Case(o, "null and an object", false, () => X.Equal<object?>(null, "a"), () => D.Equal<object?>(null, "a"));
        yield return Case(o, "an object and null", false, () => X.Equal<object?>("a", null), () => D.Equal<object?>("a", null));
        yield return Case(
            o,
            "two nulls",
            true,
            () => X.Equal((object?)null, (object?)null),
            () => D.Equal((object?)null, (object?)null)
        );
        yield return Case(o, "boxed int and long", false, () => X.Equal<object>(1, 1L), () => D.Equal<object>(1, 1L));
        yield return Case(o, "boxed equal ints", true, () => X.Equal<object>(1, 1), () => D.Equal<object>(1, 1));
        yield return Case(
            o,
            "NaN against itself",
            true,
            () => X.Equal(double.NaN, double.NaN),
            () => D.Equal(double.NaN, double.NaN)
        );
        yield return Case(
            o,
            "equal records",
            true,
            () => X.Equal(new Point(1, 2), new Point(1, 2)),
            () => D.Equal(new Point(1, 2), new Point(1, 2))
        );
        yield return Case(
            o,
            "different records",
            false,
            () => X.Equal(new Point(1, 2), new Point(2, 1)),
            () => D.Equal(new Point(1, 2), new Point(2, 1))
        );

        const string c = "Assert.Equal<T>(T, T, System.Collections.Generic.IEqualityComparer<T>)";
        IEqualityComparer<string> ignoreCase = StringComparer.OrdinalIgnoreCase;
        yield return Case(
            c,
            "comparer finds equal",
            true,
            () => X.Equal("a", "A", ignoreCase),
            () => D.Equal("a", "A", ignoreCase)
        );
        yield return Case(
            c,
            "comparer finds different",
            false,
            () => X.Equal("a", "b", ignoreCase),
            () => D.Equal("a", "b", ignoreCase)
        );
    }

    private static IEnumerable<DifferentialCase> ValueTypeEqual()
    {
        const string o = "Assert.Equal<T>(T, T)";
        yield return Case(
            o,
            "equal enums",
            true,
            () => X.Equal(DayOfWeek.Friday, DayOfWeek.Friday),
            () => D.Equal(DayOfWeek.Friday, DayOfWeek.Friday)
        );
        yield return Case(
            o,
            "different enums",
            false,
            () => X.Equal(DayOfWeek.Friday, DayOfWeek.Monday),
            () => D.Equal(DayOfWeek.Friday, DayOfWeek.Monday)
        );
        yield return Case(o, "equal byte enums", true, () => X.Equal(Small.Two, Small.Two), () => D.Equal(Small.Two, Small.Two));
        yield return Case(
            o,
            "different byte enums",
            false,
            () => X.Equal(Small.One, Small.Two),
            () => D.Equal(Small.One, Small.Two)
        );
        yield return Case(o, "equal nullable ints", true, () => X.Equal<int?>(1, 1), () => D.Equal<int?>(1, 1));
        yield return Case(o, "different nullable ints", false, () => X.Equal<int?>(1, 2), () => D.Equal<int?>(1, 2));
        yield return Case(o, "a nullable int and null", false, () => X.Equal<int?>(1, null), () => D.Equal<int?>(1, null));
        yield return Case(o, "null and a nullable int", false, () => X.Equal<int?>(null, 1), () => D.Equal<int?>(null, 1));
        yield return Case(
            o,
            "equal nullable enums",
            true,
            () => X.Equal<DayOfWeek?>(DayOfWeek.Friday, DayOfWeek.Friday),
            () => D.Equal<DayOfWeek?>(DayOfWeek.Friday, DayOfWeek.Friday)
        );
        yield return Case(
            o,
            "different nullable enums",
            false,
            () => X.Equal<DayOfWeek?>(DayOfWeek.Friday, DayOfWeek.Monday),
            () => D.Equal<DayOfWeek?>(DayOfWeek.Friday, DayOfWeek.Monday)
        );
        yield return Case(
            o,
            "equal structs without an interface",
            true,
            () => X.Equal(new Plain(1), new Plain(1)),
            () => D.Equal(new Plain(1), new Plain(1))
        );
        yield return Case(
            o,
            "different structs without an interface",
            false,
            () => X.Equal(new Plain(1), new Plain(2)),
            () => D.Equal(new Plain(1), new Plain(2))
        );
        yield return Case(
            o,
            "an equatable struct answers with Equals(T)",
            true,
            () => X.Equal(new AlwaysEquatable(1), new AlwaysEquatable(2)),
            () => D.Equal(new AlwaysEquatable(1), new AlwaysEquatable(2))
        );
        yield return Case(
            o,
            "a comparable struct answers with CompareTo(T)",
            true,
            () => X.Equal(new AlwaysComparable(1), new AlwaysComparable(2)),
            () => D.Equal(new AlwaysComparable(1), new AlwaysComparable(2))
        );
        yield return Case(
            o,
            "an untyped comparable struct answers with CompareTo(object)",
            true,
            () => X.Equal(new AlwaysUntypedComparable(1), new AlwaysUntypedComparable(2)),
            () => D.Equal(new AlwaysUntypedComparable(1), new AlwaysUntypedComparable(2))
        );
        yield return Case(
            o,
            "a nullable comparable struct",
            false,
            () => X.Equal<AlwaysComparable?>(new AlwaysComparable(1), new AlwaysComparable(2)),
            () => D.Equal<AlwaysComparable?>(new AlwaysComparable(1), new AlwaysComparable(2))
        );
    }

    private static IEnumerable<DifferentialCase> GenericNotEqual()
    {
        const string o = "Assert.NotEqual<T>(T, T)";
        yield return Case(o, "different ints", true, () => X.NotEqual(1, 2), () => D.NotEqual(1, 2));
        yield return Case(o, "equal ints", false, () => X.NotEqual(1, 1), () => D.NotEqual(1, 1));
        yield return Case(
            o,
            "null and an object",
            true,
            () => X.NotEqual<object?>(null, "a"),
            () => D.NotEqual<object?>(null, "a")
        );
        yield return Case(
            o,
            "two nulls",
            false,
            () => X.NotEqual((object?)null, (object?)null),
            () => D.NotEqual((object?)null, (object?)null)
        );
        yield return Case(o, "boxed int and long", true, () => X.NotEqual<object>(1, 1L), () => D.NotEqual<object>(1, 1L));
        yield return Case(
            o,
            "NaN against itself",
            false,
            () => X.NotEqual(double.NaN, double.NaN),
            () => D.NotEqual(double.NaN, double.NaN)
        );
        yield return Case(
            o,
            "composed and decomposed",
            true,
            () => X.NotEqual(Composed, Decomposed),
            () => D.NotEqual(Composed, Decomposed)
        );
        yield return Case(o, "differing in case", true, () => X.NotEqual("a", "A"), () => D.NotEqual("a", "A"));
        yield return Case(
            o,
            "different enums",
            true,
            () => X.NotEqual(DayOfWeek.Friday, DayOfWeek.Monday),
            () => D.NotEqual(DayOfWeek.Friday, DayOfWeek.Monday)
        );
        yield return Case(
            o,
            "equal enums",
            false,
            () => X.NotEqual(DayOfWeek.Friday, DayOfWeek.Friday),
            () => D.NotEqual(DayOfWeek.Friday, DayOfWeek.Friday)
        );
    }

    private static IEnumerable<DifferentialCase> StringEqual()
    {
        const string o = "Assert.Equal(string, string)";
        yield return Case(o, "equal", true, () => X.Equal("abc", "abc"), () => D.Equal("abc", "abc"));
        yield return Case(o, "different", false, () => X.Equal("abc", "abd"), () => D.Equal("abc", "abd"));
        yield return Case(o, "null and a string", false, () => X.Equal(null, "a"), () => D.Equal(null, "a"));
        yield return Case(o, "two nulls", true, () => X.Equal((string?)null, null), () => D.Equal((string?)null, null));
        yield return Case(o, "a prefix", false, () => X.Equal("ab", "abc"), () => D.Equal("ab", "abc"));
        yield return Case(
            o,
            "composed and decomposed",
            false,
            () => X.Equal(Composed, Decomposed),
            () => D.Equal(Composed, Decomposed)
        );
        yield return Case(o, "differing in case", false, () => X.Equal("a", "A"), () => D.Equal("a", "A"));

        const string w = "Assert.Equal(string, string, bool, bool, bool, bool)";
        yield return Case(
            w,
            "ignore case",
            true,
            () => X.Equal("abc", "ABC", ignoreCase: true),
            () => D.Equal("abc", "ABC", ignoreCase: true)
        );
        yield return Case(
            w,
            "case kept",
            false,
            () => X.Equal("abc", "ABC", ignoreCase: false),
            () => D.Equal("abc", "ABC", ignoreCase: false)
        );
        yield return Case(
            w,
            "composed and decomposed ignoring case",
            false,
            () => X.Equal(Composed, Decomposed, ignoreCase: true),
            () => D.Equal(Composed, Decomposed, ignoreCase: true)
        );
        yield return Case(
            w,
            "line endings ignored",
            true,
            () => X.Equal("a\r\nb\rc", "a\nb\nc", ignoreLineEndingDifferences: true),
            () => D.Equal("a\r\nb\rc", "a\nb\nc", ignoreLineEndingDifferences: true)
        );
        yield return Case(
            w,
            "line endings kept",
            false,
            () => X.Equal("a\r\nb", "a\nb", false, false, false, false),
            () => D.Equal("a\r\nb", "a\nb", false, false, false, false)
        );
        yield return Case(
            w,
            "white space differences ignored",
            true,
            () => X.Equal("a  \tb", "a b", ignoreWhiteSpaceDifferences: true),
            () => D.Equal("a  \tb", "a b", ignoreWhiteSpaceDifferences: true)
        );
        yield return Case(
            w,
            "white space against none",
            false,
            () => X.Equal("a b", "ab", ignoreWhiteSpaceDifferences: true),
            () => D.Equal("a b", "ab", ignoreWhiteSpaceDifferences: true)
        );
        yield return Case(
            w,
            "all white space ignored, trailing kept",
            false,
            () => X.Equal(" a b ", "ab", ignoreAllWhiteSpace: true),
            () => D.Equal(" a b ", "ab", ignoreAllWhiteSpace: true)
        );
        yield return Case(
            w,
            "all white space ignored, leading",
            true,
            () => X.Equal(" ab", "ab", ignoreAllWhiteSpace: true),
            () => D.Equal(" ab", "ab", ignoreAllWhiteSpace: true)
        );
        yield return Case(
            w,
            "all white space ignored, inner",
            true,
            () => X.Equal("a b", "ab", ignoreAllWhiteSpace: true),
            () => D.Equal("a b", "ab", ignoreAllWhiteSpace: true)
        );
        yield return Case(
            w,
            "all white space ignored, letters differ",
            false,
            () => X.Equal(" a b ", "ac", ignoreAllWhiteSpace: true),
            () => D.Equal(" a b ", "ac", ignoreAllWhiteSpace: true)
        );
    }

    private static IEnumerable<DifferentialCase> NumericEqual()
    {
        const string dp = "Assert.Equal(double, double, int)";
        yield return Case(dp, "equal at 2 places", true, () => X.Equal(1.234, 1.2349, 2), () => D.Equal(1.234, 1.2349, 2));
        yield return Case(dp, "different at 3 places", false, () => X.Equal(1.234, 1.2349, 3), () => D.Equal(1.234, 1.2349, 3));
        yield return Case(
            dp,
            "NaN against itself",
            true,
            () => X.Equal(double.NaN, double.NaN, 2),
            () => D.Equal(double.NaN, double.NaN, 2)
        );
        yield return Case(dp, "precision out of range", false, () => X.Equal(1.0, 1.0, 16), () => D.Equal(1.0, 1.0, 16));

        const string dt = "Assert.Equal(double, double, double)";
        yield return Case(dt, "within tolerance", true, () => X.Equal(1.0, 1.05, 0.1), () => D.Equal(1.0, 1.05, 0.1));
        yield return Case(dt, "outside tolerance", false, () => X.Equal(1.0, 1.2, 0.1), () => D.Equal(1.0, 1.2, 0.1));
        yield return Case(
            dt,
            "NaN against itself",
            true,
            () => X.Equal(double.NaN, double.NaN, 0.1),
            () => D.Equal(double.NaN, double.NaN, 0.1)
        );
        yield return Case(dt, "negative tolerance", false, () => X.Equal(1.0, 1.0, -1.0), () => D.Equal(1.0, 1.0, -1.0));
        yield return Case(
            dt,
            "infinities",
            true,
            () => X.Equal(double.PositiveInfinity, double.PositiveInfinity, 0.1),
            () => D.Equal(double.PositiveInfinity, double.PositiveInfinity, 0.1)
        );

        const string fp = "Assert.Equal(float, float, int)";
        yield return Case(fp, "equal at 2 places", true, () => X.Equal(1.234f, 1.2349f, 2), () => D.Equal(1.234f, 1.2349f, 2));
        yield return Case(
            fp,
            "different at 3 places",
            false,
            () => X.Equal(1.234f, 1.2349f, 3),
            () => D.Equal(1.234f, 1.2349f, 3)
        );
        yield return Case(
            fp,
            "NaN against itself",
            true,
            () => X.Equal(float.NaN, float.NaN, 2),
            () => D.Equal(float.NaN, float.NaN, 2)
        );

        const string ft = "Assert.Equal(float, float, float)";
        yield return Case(ft, "within tolerance", true, () => X.Equal(1.0f, 1.05f, 0.1f), () => D.Equal(1.0f, 1.05f, 0.1f));
        yield return Case(ft, "outside tolerance", false, () => X.Equal(1.0f, 1.2f, 0.1f), () => D.Equal(1.0f, 1.2f, 0.1f));
        yield return Case(
            ft,
            "NaN against itself",
            true,
            () => X.Equal(float.NaN, float.NaN, 0.1f),
            () => D.Equal(float.NaN, float.NaN, 0.1f)
        );
        yield return Case(ft, "negative tolerance", false, () => X.Equal(1.0f, 1.0f, -1.0f), () => D.Equal(1.0f, 1.0f, -1.0f));
    }

    private static IEnumerable<DifferentialCase> DateEqual()
    {
        const string d = "Assert.Equal(System.DateTime, System.DateTime)";
        yield return Case(d, "equal", true, () => X.Equal(Noon, Noon), () => D.Equal(Noon, Noon));
        yield return Case(d, "a tick apart", false, () => X.Equal(Noon, Noon.AddTicks(1)), () => D.Equal(Noon, Noon.AddTicks(1)));
        DateTime local = DateTime.SpecifyKind(Noon, DateTimeKind.Local);
        yield return Case(d, "same ticks, other kind", true, () => X.Equal(Noon, local), () => D.Equal(Noon, local));

        const string o = "Assert.Equal(System.DateTimeOffset, System.DateTimeOffset)";
        DateTimeOffset shifted = NoonUtc.ToOffset(TimeSpan.FromHours(7));
        yield return Case(o, "equal", true, () => X.Equal(NoonUtc, NoonUtc), () => D.Equal(NoonUtc, NoonUtc));
        yield return Case(
            o,
            "a tick apart",
            false,
            () => X.Equal(NoonUtc, NoonUtc.AddTicks(1)),
            () => D.Equal(NoonUtc, NoonUtc.AddTicks(1))
        );
        yield return Case(
            o,
            "same instant, other offset",
            true,
            () => X.Equal(NoonUtc, shifted),
            () => D.Equal(NoonUtc, shifted)
        );
    }

    private sealed record Point(int X, int Y);

    private enum Small : byte
    {
        One = 1,
        Two = 2,
    }

    private readonly struct Plain(int value)
    {
        public int Value { get; } = value;
    }

    // In each of the three structs below the interface finds any two values equal and Equals(object) does not.
    private readonly struct AlwaysEquatable(int value) : IEquatable<AlwaysEquatable>
    {
        public int Value { get; } = value;

        public bool Equals(AlwaysEquatable other) => true;

        public override bool Equals(object? obj) => false;

        public override int GetHashCode() => 0;
    }

    private readonly struct AlwaysComparable(int value) : IComparable<AlwaysComparable>
    {
        public int Value { get; } = value;

        public int CompareTo(AlwaysComparable other) => 0;
    }

    private readonly struct AlwaysUntypedComparable(int value) : IComparable
    {
        public int Value { get; } = value;

        public int CompareTo(object? obj) => 0;
    }
}
