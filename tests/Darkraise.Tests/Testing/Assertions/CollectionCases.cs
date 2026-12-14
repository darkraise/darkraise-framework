// The cases feed xUnit the edge inputs its analyzers steer callers away from: that is what they compare.
#pragma warning disable xUnit2000, xUnit2002, xUnit2003, xUnit2005, xUnit2016, xUnit2020, xUnit2023
using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

internal static partial class DifferentialCases
{
    private static readonly int[] OneTwoThree = [1, 2, 3];
    private static readonly byte[] Ab = [0x61, 0x62];

    public static IReadOnlyList<DifferentialCase> Collections =>
        field ??= [
            .. Inspections(),
            .. Containment(),
            .. Emptiness(),
            .. Singles(),
            .. SequenceEqual(),
            .. ValueLists(),
            .. SpanAndArrayEqual(),
        ];

    private static HashSet<int> Set(params int[] items) => [.. items];

    private static Dictionary<string, int> Pairs(params (string Key, int Value)[] pairs)
    {
        Dictionary<string, int> dictionary = [];
        foreach ((string key, int value) in pairs)
            dictionary.Add(key, value);
        return dictionary;
    }

    private static IEnumerable<DifferentialCase> Inspections()
    {
        const string all = "Assert.All<T>(System.Collections.Generic.IEnumerable<T>, System.Action<T>)";
        yield return Case(
            all,
            "every item passes",
            true,
            () => X.All(OneTwoThree, x => X.True(x > 0)),
            () => D.All(OneTwoThree, x => D.True(x > 0))
        );
        yield return Case(
            all,
            "one item fails",
            false,
            () => X.All(OneTwoThree, x => X.True(x != 2)),
            () => D.All(OneTwoThree, x => D.True(x != 2))
        );
        yield return Case(
            all,
            "an empty collection",
            true,
            () => X.All(Array.Empty<int>(), x => X.Fail("m")),
            () => D.All(Array.Empty<int>(), x => D.Fail("m"))
        );

        const string collection = "Assert.Collection<T>(System.Collections.Generic.IEnumerable<T>, params System.Action<T>[])";
        yield return Case(
            collection,
            "one inspector per item",
            true,
            () => X.Collection(OneTwoThree, x => X.Equal(1, x), x => X.Equal(2, x), x => X.Equal(3, x)),
            () => D.Collection(OneTwoThree, x => D.Equal(1, x), x => D.Equal(2, x), x => D.Equal(3, x))
        );
        yield return Case(
            collection,
            "an inspector fails",
            false,
            () => X.Collection(OneTwoThree, x => X.Equal(1, x), x => X.Equal(9, x), x => X.Equal(3, x)),
            () => D.Collection(OneTwoThree, x => D.Equal(1, x), x => D.Equal(9, x), x => D.Equal(3, x))
        );
        yield return Case(
            collection,
            "fewer inspectors than items",
            false,
            () => X.Collection(OneTwoThree, x => X.Equal(1, x)),
            () => D.Collection(OneTwoThree, x => D.Equal(1, x))
        );
        yield return Case(
            collection,
            "more inspectors than items",
            false,
            () => X.Collection(new[] { 1 }, x => X.Equal(1, x), x => X.Equal(2, x)),
            () => D.Collection(new[] { 1 }, x => D.Equal(1, x), x => D.Equal(2, x))
        );
    }

    private static IEnumerable<DifferentialCase> Containment()
    {
        const string inSequence = "Assert.Contains<T>(T, System.Collections.Generic.IEnumerable<T>)";
        yield return Case(
            inSequence,
            "present",
            true,
            () => X.Contains(2, new List<int> { 1, 2 }),
            () => D.Contains(2, new List<int> { 1, 2 })
        );
        yield return Case(
            inSequence,
            "absent",
            false,
            () => X.Contains(5, new List<int> { 1, 2 }),
            () => D.Contains(5, new List<int> { 1, 2 })
        );
        yield return Case(
            inSequence,
            "an array equal by content",
            true,
            () => X.Contains(new[] { 1 }, new List<int[]> { new[] { 1 } }),
            () => D.Contains(new[] { 1 }, new List<int[]> { new[] { 1 } })
        );
        yield return Case(
            inSequence,
            "a set with its own comparer",
            true,
            () => X.Contains("A", (IEnumerable<string>)new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a" }),
            () => D.Contains("A", (IEnumerable<string>)new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a" })
        );
        yield return Case(
            inSequence,
            "a null collection",
            false,
            () => X.Contains(1, (List<int>)null!),
            () => D.Contains(1, (List<int>)null!)
        );

        const string matching = "Assert.Contains<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)";
        yield return Case(
            matching,
            "an item matches",
            true,
            () => X.Contains(OneTwoThree, x => x == 2),
            () => D.Contains(OneTwoThree, x => x == 2)
        );
        yield return Case(
            matching,
            "no item matches",
            false,
            () => X.Contains(OneTwoThree, x => x == 9),
            () => D.Contains(OneTwoThree, x => x == 9)
        );

        const string inHashSet = "Assert.Contains<T>(T, System.Collections.Generic.HashSet<T>)";
        yield return Case(inHashSet, "present", true, () => X.Contains(2, Set(1, 2)), () => D.Contains(2, Set(1, 2)));
        yield return Case(inHashSet, "absent", false, () => X.Contains(5, Set(1, 2)), () => D.Contains(5, Set(1, 2)));
        yield return Case(
            inHashSet,
            "present under the set's comparer",
            true,
            () => X.Contains("A", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a" }),
            () => D.Contains("A", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a" })
        );

        const string inReadOnlySet = "Assert.Contains<T>(T, System.Collections.Generic.IReadOnlySet<T>)";
        yield return Case(
            inReadOnlySet,
            "present",
            true,
            () => X.Contains(2, (IReadOnlySet<int>)Set(1, 2)),
            () => D.Contains(2, (IReadOnlySet<int>)Set(1, 2))
        );
        yield return Case(
            inReadOnlySet,
            "absent",
            false,
            () => X.Contains(5, (IReadOnlySet<int>)Set(1, 2)),
            () => D.Contains(5, (IReadOnlySet<int>)Set(1, 2))
        );

        const string inSortedSet = "Assert.Contains<T>(T, System.Collections.Generic.SortedSet<T>)";
        yield return Case(
            inSortedSet,
            "present",
            true,
            () => X.Contains(2, new SortedSet<int> { 2, 1 }),
            () => D.Contains(2, new SortedSet<int> { 2, 1 })
        );
        yield return Case(
            inSortedSet,
            "absent",
            false,
            () => X.Contains(5, new SortedSet<int> { 2, 1 }),
            () => D.Contains(5, new SortedSet<int> { 2, 1 })
        );

        const string notInSequence = "Assert.DoesNotContain<T>(T, System.Collections.Generic.IEnumerable<T>)";
        yield return Case(
            notInSequence,
            "absent",
            true,
            () => X.DoesNotContain(5, new List<int> { 1, 2 }),
            () => D.DoesNotContain(5, new List<int> { 1, 2 })
        );
        yield return Case(
            notInSequence,
            "present",
            false,
            () => X.DoesNotContain(2, new List<int> { 1, 2 }),
            () => D.DoesNotContain(2, new List<int> { 1, 2 })
        );
        yield return Case(
            notInSequence,
            "an array equal by content",
            false,
            () => X.DoesNotContain(new[] { 1 }, new List<int[]> { new[] { 1 } }),
            () => D.DoesNotContain(new[] { 1 }, new List<int[]> { new[] { 1 } })
        );

        const string notMatching = "Assert.DoesNotContain<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)";
        yield return Case(
            notMatching,
            "no item matches",
            true,
            () => X.DoesNotContain(OneTwoThree, x => x == 9),
            () => D.DoesNotContain(OneTwoThree, x => x == 9)
        );
        yield return Case(
            notMatching,
            "an item matches",
            false,
            () => X.DoesNotContain(OneTwoThree, x => x == 2),
            () => D.DoesNotContain(OneTwoThree, x => x == 2)
        );

        const string notInHashSet = "Assert.DoesNotContain<T>(T, System.Collections.Generic.HashSet<T>)";
        yield return Case(
            notInHashSet,
            "absent",
            true,
            () => X.DoesNotContain(5, Set(1, 2)),
            () => D.DoesNotContain(5, Set(1, 2))
        );
        yield return Case(
            notInHashSet,
            "present",
            false,
            () => X.DoesNotContain(2, Set(1, 2)),
            () => D.DoesNotContain(2, Set(1, 2))
        );

        const string notInReadOnlySet = "Assert.DoesNotContain<T>(T, System.Collections.Generic.IReadOnlySet<T>)";
        yield return Case(
            notInReadOnlySet,
            "absent",
            true,
            () => X.DoesNotContain(5, (IReadOnlySet<int>)Set(1, 2)),
            () => D.DoesNotContain(5, (IReadOnlySet<int>)Set(1, 2))
        );
        yield return Case(
            notInReadOnlySet,
            "present",
            false,
            () => X.DoesNotContain(2, (IReadOnlySet<int>)Set(1, 2)),
            () => D.DoesNotContain(2, (IReadOnlySet<int>)Set(1, 2))
        );
    }

    private static IEnumerable<DifferentialCase> Emptiness()
    {
        const string empty = "Assert.Empty(System.Collections.IEnumerable)";
        yield return Case(empty, "an empty list", true, () => X.Empty(new List<int>()), () => D.Empty(new List<int>()));
        yield return Case(empty, "one item", false, () => X.Empty(new[] { 1 }), () => D.Empty(new[] { 1 }));
        yield return Case(empty, "null", false, () => X.Empty((List<int>)null!), () => D.Empty((List<int>)null!));

        const string emptyString = "Assert.Empty(string)";
        yield return Case(emptyString, "an empty string", true, () => X.Empty(""), () => D.Empty(""));
        yield return Case(emptyString, "a character", false, () => X.Empty("a"), () => D.Empty("a"));

        const string notEmpty = "Assert.NotEmpty(System.Collections.IEnumerable)";
        yield return Case(notEmpty, "one item", true, () => X.NotEmpty(new[] { 1 }), () => D.NotEmpty(new[] { 1 }));
        yield return Case(notEmpty, "an empty list", false, () => X.NotEmpty(new List<int>()), () => D.NotEmpty(new List<int>()));
    }

    private static IEnumerable<DifferentialCase> Singles()
    {
        const string single = "Assert.Single<T>(System.Collections.Generic.IEnumerable<T>)";
        yield return Case(single, "one item", true, () => X.Single(new[] { 7 }), () => D.Single(new[] { 7 }));
        yield return Case(single, "two items", false, () => X.Single(new[] { 1, 2 }), () => D.Single(new[] { 1, 2 }));
        yield return Case(single, "no item", false, () => X.Single(Array.Empty<int>()), () => D.Single(Array.Empty<int>()));

        const string matching = "Assert.Single<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)";
        yield return Case(
            matching,
            "one item matches",
            true,
            () => X.Single(OneTwoThree, x => x == 2),
            () => D.Single(OneTwoThree, x => x == 2)
        );
        yield return Case(
            matching,
            "two items match",
            false,
            () => X.Single(OneTwoThree, x => x > 1),
            () => D.Single(OneTwoThree, x => x > 1)
        );
        yield return Case(
            matching,
            "no item matches",
            false,
            () => X.Single(OneTwoThree, x => x > 5),
            () => D.Single(OneTwoThree, x => x > 5)
        );
    }

    private static IEnumerable<DifferentialCase> SequenceEqual()
    {
        const string o = "Assert.Equal<T>(System.Collections.Generic.IEnumerable<T>, System.Collections.Generic.IEnumerable<T>)";
        yield return Case(
            o,
            "equal contents in an array and a list",
            true,
            () => X.Equal<int>(OneTwoThree, new List<int> { 1, 2, 3 }),
            () => D.Equal<int>(OneTwoThree, new List<int> { 1, 2, 3 })
        );
        yield return Case(
            o,
            "one differing element",
            false,
            () => X.Equal<int>(OneTwoThree, new List<int> { 1, 9, 3 }),
            () => D.Equal<int>(OneTwoThree, new List<int> { 1, 9, 3 })
        );
        yield return Case(
            o,
            "a differing length",
            false,
            () => X.Equal<int>(OneTwoThree, new List<int> { 1, 2 }),
            () => D.Equal<int>(OneTwoThree, new List<int> { 1, 2 })
        );
        yield return Case(
            o,
            "null and an empty list",
            false,
            () => X.Equal<int>(null, new List<int>()),
            () => D.Equal<int>(null, new List<int>())
        );
        yield return Case(
            o,
            "an empty list and null",
            false,
            () => X.Equal<int>(new List<int>(), (List<int>?)null),
            () => D.Equal<int>(new List<int>(), (List<int>?)null)
        );
        yield return Case(
            o,
            "two nulls",
            true,
            () => X.Equal<int>((IEnumerable<int>?)null, (IEnumerable<int>?)null),
            () => D.Equal<int>((IEnumerable<int>?)null, (IEnumerable<int>?)null)
        );
        yield return Case(
            o,
            "nested sequences equal by content",
            true,
            () => X.Equal<int[]>(new int[][] { [1, 2], [3] }, new int[][] { [1, 2], [3] }),
            () => D.Equal<int[]>(new int[][] { [1, 2], [3] }, new int[][] { [1, 2], [3] })
        );
        yield return Case(
            o,
            "nested sequences differing inside",
            false,
            () => X.Equal<int[]>(new int[][] { [1, 2], [3] }, new int[][] { [1, 2], [4] }),
            () => D.Equal<int[]>(new int[][] { [1, 2], [3] }, new int[][] { [1, 2], [4] })
        );
        yield return Case(
            o,
            "two sets with the same elements added in different orders",
            true,
            () => X.Equal<int>(Set(1, 2, 3), Set(3, 2, 1)),
            () => D.Equal<int>((IEnumerable<int>)Set(1, 2, 3), Set(3, 2, 1))
        );
        yield return Case(
            o,
            "two sets differing in one element",
            false,
            () => X.Equal<int>(Set(1, 2, 3), Set(1, 2, 4)),
            () => D.Equal<int>((IEnumerable<int>)Set(1, 2, 3), Set(1, 2, 4))
        );
        yield return Case(
            o,
            "two dictionaries with the same pairs added in different orders",
            true,
            () => X.Equal<KeyValuePair<string, int>>(Pairs(("a", 1), ("b", 2)), Pairs(("b", 2), ("a", 1))),
            () => D.Equal<KeyValuePair<string, int>>(Pairs(("a", 1), ("b", 2)), Pairs(("b", 2), ("a", 1)))
        );
        yield return Case(
            o,
            "two dictionaries differing in one value",
            false,
            () => X.Equal<KeyValuePair<string, int>>(Pairs(("a", 1), ("b", 2)), Pairs(("a", 1), ("b", 3))),
            () => D.Equal<KeyValuePair<string, int>>(Pairs(("a", 1), ("b", 2)), Pairs(("a", 1), ("b", 3)))
        );
        yield return Case(
            o,
            "boxed numbers of the same types",
            true,
            () => X.Equal<object>(new object[] { 1, 2L, 3.0 }, new object[] { 1, 2L, 3.0 }),
            () => D.Equal<object>(new object[] { 1, 2L, 3.0 }, new object[] { 1, 2L, 3.0 })
        );
        yield return Case(
            o,
            "boxed numbers of different types",
            false,
            () => X.Equal<object>(new object[] { 1, 2 }, new object[] { 1, 2L }),
            () => D.Equal<object>(new object[] { 1, 2 }, new object[] { 1, 2L })
        );
        yield return Case(
            o,
            "strings in an array and a list",
            true,
            () => X.Equal<string>(new[] { "a", "b" }, new List<string> { "a", "b" }),
            () => D.Equal<string>(new[] { "a", "b" }, new List<string> { "a", "b" })
        );

        const string generic = "Assert.Equal<T>(T, T)";
        yield return Case(
            generic,
            "two equal lists",
            true,
            () => X.Equal(new List<int> { 1, 2 }, new List<int> { 1, 2 }),
            () => D.Equal(new List<int> { 1, 2 }, new List<int> { 1, 2 })
        );
        yield return Case(
            generic,
            "two differing lists",
            false,
            () => X.Equal(new List<int> { 1, 2 }, new List<int> { 2, 1 }),
            () => D.Equal(new List<int> { 1, 2 }, new List<int> { 2, 1 })
        );
        yield return Case(
            generic,
            "two string arrays",
            true,
            () => X.Equal(new[] { "a", "b" }, new[] { "a", "b" }),
            () => D.Equal(new[] { "a", "b" }, new[] { "a", "b" })
        );
        yield return Case(
            generic,
            "two dictionaries with the same pairs added in different orders",
            true,
            () => X.Equal(Pairs(("a", 1), ("b", 2)), Pairs(("b", 2), ("a", 1))),
            () => D.Equal(Pairs(("a", 1), ("b", 2)), Pairs(("b", 2), ("a", 1)))
        );
        yield return Case(
            generic,
            "nested arrays equal by content",
            true,
            () => X.Equal(new int[][] { [1], [2, 3] }, new int[][] { [1], [2, 3] }),
            () => D.Equal(new int[][] { [1], [2, 3] }, new int[][] { [1], [2, 3] })
        );
        yield return Case(
            generic,
            "a list and null as objects",
            false,
            () => X.Equal<object?>(new List<int>(), null),
            () => D.Equal<object?>(new List<int>(), null)
        );
        // ImmutableArray<T> is IEquatable by reference; the contents decide, as for any sequence.
        yield return Case(
            generic,
            "two immutable arrays with equal contents",
            true,
            () =>
                X.Equal(
                    System.Collections.Immutable.ImmutableArray.Create(1, 2),
                    System.Collections.Immutable.ImmutableArray.Create(1, 2)
                ),
            () =>
                D.Equal(
                    System.Collections.Immutable.ImmutableArray.Create(1, 2),
                    System.Collections.Immutable.ImmutableArray.Create(1, 2)
                )
        );
        yield return Case(
            generic,
            "two immutable arrays with differing contents",
            false,
            () =>
                X.Equal(
                    System.Collections.Immutable.ImmutableArray.Create(1, 2),
                    System.Collections.Immutable.ImmutableArray.Create(2, 1)
                ),
            () =>
                D.Equal(
                    System.Collections.Immutable.ImmutableArray.Create(1, 2),
                    System.Collections.Immutable.ImmutableArray.Create(2, 1)
                )
        );

        const string notGeneric = "Assert.NotEqual<T>(T, T)";
        yield return Case(
            notGeneric,
            "two lists with equal contents",
            false,
            () => X.NotEqual(new List<int> { 1, 2 }, new List<int> { 1, 2 }),
            () => D.NotEqual(new List<int> { 1, 2 }, new List<int> { 1, 2 })
        );
        yield return Case(
            notGeneric,
            "two differing lists",
            true,
            () => X.NotEqual(new List<int> { 1, 2 }, new List<int> { 1, 3 }),
            () => D.NotEqual(new List<int> { 1, 2 }, new List<int> { 1, 3 })
        );
        yield return Case(
            notGeneric,
            "two immutable arrays with equal contents",
            false,
            () =>
                X.NotEqual(
                    System.Collections.Immutable.ImmutableArray.Create(1, 2),
                    System.Collections.Immutable.ImmutableArray.Create(1, 2)
                ),
            () =>
                D.NotEqual(
                    System.Collections.Immutable.ImmutableArray.Create(1, 2),
                    System.Collections.Immutable.ImmutableArray.Create(1, 2)
                )
        );
        yield return Case(
            o,
            "a string array seen as objects and a list of objects",
            true,
            () => X.Equal<object>(new string[] { "a", "b" }, new List<object> { "a", "b" }),
            () => D.Equal<object>(new string[] { "a", "b" }, new List<object> { "a", "b" })
        );
        yield return Case(
            o,
            "a string array seen as objects and a differing list of objects",
            false,
            () => X.Equal<object>(new string[] { "a", "b" }, new List<object> { "a", "c" }),
            () => D.Equal<object>(new string[] { "a", "b" }, new List<object> { "a", "c" })
        );
        yield return Case(
            o,
            "a list subclass is read through its own enumerator",
            true,
            () => X.Equal<string>(new Backwards { "a", "b" }, new[] { "b", "a" }),
            () => D.Equal<string>(new Backwards { "a", "b" }, new[] { "b", "a" })
        );
    }

    private static IEnumerable<DifferentialCase> ValueLists()
    {
        const string generic = "Assert.Equal<T>(T, T)";
        DateTime noon = new(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        DateTimeOffset instant = new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        IEnumerable<DifferentialCase>[] perType =
        [
            ListRows("bool", false, true),
            ListRows("byte", (byte)1, (byte)2),
            ListRows("sbyte", (sbyte)-1, (sbyte)2),
            ListRows("short", (short)-1, (short)2),
            ListRows("ushort", (ushort)1, (ushort)2),
            ListRows("int", 1, 2),
            ListRows("uint", 1u, uint.MaxValue),
            ListRows("long", 1L, long.MinValue),
            ListRows("ulong", 1UL, ulong.MaxValue),
            ListRows("char", 'a', 'b'),
            ListRows("float", 1.5f, float.NaN),
            ListRows("double", 1.5, double.NaN),
            ListRows("decimal", 1.5m, 2m),
            ListRows("Guid", Guid.Empty, new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff")),
            ListRows("DateTime", noon, noon.AddTicks(1)),
            ListRows("DateTimeOffset", instant, instant.AddTicks(1)),
            ListRows("TimeSpan", TimeSpan.Zero, TimeSpan.FromTicks(1)),
            ListRows("string", "a", "b"),
            ListRows<string?>("nullable string", null, "b"),
        ];
        foreach (IEnumerable<DifferentialCase> rows in perType)
        {
            foreach (DifferentialCase row in rows)
                yield return row;
        }

        yield return Case(
            generic,
            "two lists holding a positive and a negative zero",
            true,
            () => X.Equal(new List<double> { 0.0 }, new List<double> { -0.0 }),
            () => D.Equal(new List<double> { 0.0 }, new List<double> { -0.0 })
        );
        yield return Case(
            generic,
            "two lists of decimals that differ in scale only",
            true,
            () => X.Equal(new List<decimal> { 1.0m }, new List<decimal> { 1.00m }),
            () => D.Equal(new List<decimal> { 1.0m }, new List<decimal> { 1.00m })
        );
        yield return Case(
            generic,
            "two lists of dates that differ in kind only",
            true,
            () => X.Equal(new List<DateTime> { noon }, new List<DateTime> { DateTime.SpecifyKind(noon, DateTimeKind.Local) }),
            () => D.Equal(new List<DateTime> { noon }, new List<DateTime> { DateTime.SpecifyKind(noon, DateTimeKind.Local) })
        );
        yield return Case(
            generic,
            "two lists of one instant at two offsets",
            true,
            () =>
                X.Equal(
                    new List<DateTimeOffset> { instant },
                    new List<DateTimeOffset> { instant.ToOffset(TimeSpan.FromHours(7)) }
                ),
            () =>
                D.Equal(
                    new List<DateTimeOffset> { instant },
                    new List<DateTimeOffset> { instant.ToOffset(TimeSpan.FromHours(7)) }
                )
        );
        yield return Case(
            generic,
            "a list of numbers and a subclass that enumerates backwards",
            true,
            () => X.Equal<List<int>>(new BackwardsNumbers { 1, 2 }, new List<int> { 2, 1 }),
            () => D.Equal<List<int>>(new BackwardsNumbers { 1, 2 }, new List<int> { 2, 1 })
        );
        yield return Case(
            generic,
            "a subclass that enumerates backwards and a list in its stored order",
            false,
            () => X.Equal<List<int>>(new BackwardsNumbers { 1, 2 }, new List<int> { 1, 2 }),
            () => D.Equal<List<int>>(new BackwardsNumbers { 1, 2 }, new List<int> { 1, 2 })
        );
        yield return Case(
            generic,
            "a list of ints and a list of longs as objects",
            false,
            () => X.Equal<object>(new List<int> { 1 }, new List<long> { 1 }),
            () => D.Equal<object>(new List<int> { 1 }, new List<long> { 1 })
        );
        yield return Case(
            generic,
            "a list of ints and an array of ints as objects",
            true,
            () => X.Equal<object>(new List<int> { 1, 2 }, new[] { 1, 2 }),
            () => D.Equal<object>(new List<int> { 1, 2 }, new[] { 1, 2 })
        );
        yield return Case(
            generic,
            "two lists of equal lists of numbers",
            true,
            () =>
                X.Equal(
                    new List<List<int>>
                    {
                        new() { 1, 2 },
                        new(),
                    },
                    new List<List<int>>
                    {
                        new() { 1, 2 },
                        new(),
                    }
                ),
            () =>
                D.Equal(
                    new List<List<int>>
                    {
                        new() { 1, 2 },
                        new(),
                    },
                    new List<List<int>>
                    {
                        new() { 1, 2 },
                        new(),
                    }
                )
        );
        yield return Case(
            generic,
            "two lists of differing lists of numbers",
            false,
            () =>
                X.Equal(
                    new List<List<int>>
                    {
                        new() { 1, 2 },
                    },
                    new List<List<int>>
                    {
                        new() { 1, 3 },
                    }
                ),
            () =>
                D.Equal(
                    new List<List<int>>
                    {
                        new() { 1, 2 },
                    },
                    new List<List<int>>
                    {
                        new() { 1, 3 },
                    }
                )
        );
        yield return Case(
            "Assert.NotEqual<T>(T, T)",
            "two lists of longs with equal contents",
            false,
            () => X.NotEqual(new List<long> { 1, 2 }, new List<long> { 1, 2 }),
            () => D.NotEqual(new List<long> { 1, 2 }, new List<long> { 1, 2 })
        );
    }

    private static IEnumerable<DifferentialCase> ListRows<TItem>(string type, TItem first, TItem second)
    {
        const string generic = "Assert.Equal<T>(T, T)";
        yield return Case(
            generic,
            "two equal lists of " + type,
            true,
            () => X.Equal(new List<TItem> { first, second }, new List<TItem> { first, second }),
            () => D.Equal(new List<TItem> { first, second }, new List<TItem> { first, second })
        );
        yield return Case(
            generic,
            "two lists of " + type + " that differ in the last item",
            false,
            () => X.Equal(new List<TItem> { first, second }, new List<TItem> { first, first }),
            () => D.Equal(new List<TItem> { first, second }, new List<TItem> { first, first })
        );
        yield return Case(
            generic,
            "two lists of " + type + " of differing lengths",
            false,
            () => X.Equal(new List<TItem> { first }, new List<TItem> { first, second }),
            () => D.Equal(new List<TItem> { first }, new List<TItem> { first, second })
        );
    }

    private static IEnumerable<DifferentialCase> SpanAndArrayEqual()
    {
        const string spans = "Assert.Equal<T>(System.ReadOnlySpan<T>, System.ReadOnlySpan<T>)";
        yield return Case(
            spans,
            "equal bytes",
            true,
            () => X.Equal("ab"u8, (ReadOnlySpan<byte>)Ab),
            () => D.Equal("ab"u8, (ReadOnlySpan<byte>)Ab)
        );
        yield return Case(
            spans,
            "one differing byte",
            false,
            () => X.Equal("ax"u8, (ReadOnlySpan<byte>)Ab),
            () => D.Equal("ax"u8, (ReadOnlySpan<byte>)Ab)
        );
        yield return Case(
            spans,
            "a differing length",
            false,
            () => X.Equal("abc"u8, (ReadOnlySpan<byte>)Ab),
            () => D.Equal("abc"u8, (ReadOnlySpan<byte>)Ab)
        );
        yield return Case(
            spans,
            "two empty spans",
            true,
            () => X.Equal(ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty),
            () => D.Equal(ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty)
        );

        const string spanArray = "Assert.Equal<T>(System.ReadOnlySpan<T>, T[])";
        yield return Case(
            spanArray,
            "equal contents in a span and an array",
            true,
            () => X.Equal("ab"u8, Ab),
            () => D.Equal("ab"u8, Ab)
        );
        yield return Case(spanArray, "one differing byte", false, () => X.Equal("ax"u8, Ab), () => D.Equal("ax"u8, Ab));
        yield return Case(spanArray, "a differing length", false, () => X.Equal("a"u8, Ab), () => D.Equal("a"u8, Ab));
        yield return Case(
            spanArray,
            "a span and a null array",
            false,
            () => X.Equal("ab"u8, (byte[])null!),
            () => D.Equal("ab"u8, (byte[])null!)
        );
        yield return Case(
            spanArray,
            "an empty span and a null array",
            true,
            () => X.Equal(ReadOnlySpan<byte>.Empty, (byte[])null!),
            () => D.Equal(ReadOnlySpan<byte>.Empty, (byte[])null!)
        );

        const string arrays = "Assert.Equal<T>(T[], T[])";
        yield return Case(
            arrays,
            "equal arrays",
            true,
            () => X.Equal(OneTwoThree, new[] { 1, 2, 3 }),
            () => D.Equal(OneTwoThree, new[] { 1, 2, 3 })
        );
        yield return Case(
            arrays,
            "one differing element",
            false,
            () => X.Equal(OneTwoThree, new[] { 1, 9, 3 }),
            () => D.Equal(OneTwoThree, new[] { 1, 9, 3 })
        );
        yield return Case(
            arrays,
            "a differing length",
            false,
            () => X.Equal(OneTwoThree, new[] { 1, 2 }),
            () => D.Equal(OneTwoThree, new[] { 1, 2 })
        );
        yield return Case(
            arrays,
            "null and an empty array",
            false,
            () => X.Equal(null, Array.Empty<int>()),
            () => D.Equal(null, Array.Empty<int>())
        );
        yield return Case(
            arrays,
            "two nulls",
            true,
            () => X.Equal((int[]?)null, (int[]?)null),
            () => D.Equal((int[]?)null, (int[]?)null)
        );
        yield return Case(
            arrays,
            "not-a-number in both",
            true,
            () => X.Equal(new[] { double.NaN }, new[] { double.NaN }),
            () => D.Equal(new[] { double.NaN }, new[] { double.NaN })
        );

        const string notArrays = "Assert.NotEqual<T>(T[], T[])";
        yield return Case(
            notArrays,
            "equal arrays",
            false,
            () => X.NotEqual(OneTwoThree, new[] { 1, 2, 3 }),
            () => D.NotEqual(OneTwoThree, new[] { 1, 2, 3 })
        );
        yield return Case(
            notArrays,
            "one differing element",
            true,
            () => X.NotEqual(OneTwoThree, new[] { 1, 9, 3 }),
            () => D.NotEqual(OneTwoThree, new[] { 1, 9, 3 })
        );
        yield return Case(
            notArrays,
            "a differing length",
            true,
            () => X.NotEqual(OneTwoThree, new[] { 1, 2 }),
            () => D.NotEqual(OneTwoThree, new[] { 1, 2 })
        );
        yield return Case(
            notArrays,
            "two nulls",
            false,
            () => X.NotEqual((int[]?)null, (int[]?)null),
            () => D.NotEqual((int[]?)null, (int[]?)null)
        );
        yield return Case(
            notArrays,
            "null and an empty array",
            true,
            () => X.NotEqual(null, Array.Empty<int>()),
            () => D.NotEqual(null, Array.Empty<int>())
        );
    }

    private sealed class BackwardsNumbers : List<int>, IEnumerable<int>
    {
        IEnumerator<int> IEnumerable<int>.GetEnumerator()
        {
            for (int index = Count - 1; index >= 0; index--)
                yield return this[index];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => ((IEnumerable<int>)this).GetEnumerator();
    }

    private sealed class Backwards : List<string>, IEnumerable<string>
    {
        IEnumerator<string> IEnumerable<string>.GetEnumerator()
        {
            for (int index = Count - 1; index >= 0; index--)
                yield return this[index];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            ((IEnumerable<string>)this).GetEnumerator();
    }
}
