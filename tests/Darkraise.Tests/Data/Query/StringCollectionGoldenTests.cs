// The lambdas are translated to SQL, never run, and the culture-less forms are what the translator takes.
#pragma warning disable CA1304, CA1311, CA1862
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class StringCollectionGoldenTests
{
    private const string Count = "SELECT COUNT(*) FROM \"Patrons\" AS \"t0\" WHERE ";

    private const string Overloads = "overloads taking a char, a StringComparison or a CultureInfo do not translate.";

    private static readonly string Whitespace = BuildWhitespace();

    private static readonly Dictionary<string, Case> StringCases = BuildStringCases();

    private static readonly Dictionary<string, Case> CollectionCases = BuildCollectionCases();

    private static readonly Dictionary<string, Refusal> RefusalCases = BuildRefusalCases();

    public static TheoryData<string> StringNames => [.. StringCases.Keys];

    public static TheoryData<string> CollectionNames => [.. CollectionCases.Keys];

    public static TheoryData<string> RefusalNames => [.. RefusalCases.Keys];

    // The cases that produce SQL text, for the gate check (GateCheckTests); the refusals stay with their own theories.
    internal static IEnumerable<KeyValuePair<string, GoldenQuery>> GateQueries =>
        StringCases
            .Select(c => new KeyValuePair<string, GoldenQuery>(
                "Strings/" + c.Key,
                new GoldenQuery(shop => shop.Patrons.Where(c.Value.Predicate).Expression, TerminalOperator.Count)
            ))
            .Concat(
                CollectionCases.Select(c => new KeyValuePair<string, GoldenQuery>(
                    "Collections/" + c.Key,
                    new GoldenQuery(shop => shop.Patrons.Where(c.Value.Predicate).Expression, TerminalOperator.Count)
                ))
            );

    [Theory]
    [MemberData(nameof(StringNames))]
    public void Strings(string name) => AssertGolden(StringCases[name]);

    [Theory]
    [MemberData(nameof(CollectionNames))]
    public void Collections(string name) => AssertGolden(CollectionCases[name]);

    [Theory]
    [MemberData(nameof(RefusalNames))]
    public void Refusals(string name)
    {
        Refusal refusal = RefusalCases[name];
        using QueryShop shop = QueryShop.Offline();

        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(shop.Patrons.Where(refusal.Predicate).Expression, TerminalOperator.Count)
        );

        Assert.Equal(refusal.Printed + ": " + refusal.Reason, error.Message);
    }

    [Fact]
    public void Trim_whitespace_set_is_every_char_IsWhiteSpace_accepts()
    {
        Assert.Contains('\t', Whitespace);
        Assert.Contains('\n', Whitespace);
        Assert.Contains('　', Whitespace);
        Assert.Contains(' ', Whitespace);
        Assert.DoesNotContain('a', Whitespace);
    }

    [Fact]
    public void Null_collection_is_refused_naming_the_expression()
    {
        using QueryShop shop = QueryShop.Offline();
        int[]? missing = null;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            shop.QueryProvider.TranslateForTest(
                shop.Patrons.Where(p => missing!.Contains(p.Id)).Expression,
                TerminalOperator.Count
            )
        );

        Assert.Equal("missing: the collection is null, so Contains cannot be translated.", error.Message);
    }

    [Fact]
    public void Comparer_cases_bind_the_span_overload()
    {
        Status[] statuses = [Status.Gold];
        IEqualityComparer<Status> comparer = EqualityComparer<Status>.Default;
        Expression<Func<Patron, bool>> withNull = p => statuses.Contains(p.Level);
        Expression<Func<Patron, bool>> withComparer = p => statuses.Contains(p.Level, comparer);

        var nullCall = (MethodCallExpression)withNull.Body;
        var comparerCall = (MethodCallExpression)withComparer.Body;

        Assert.Equal(typeof(MemoryExtensions), nullCall.Method.DeclaringType);
        Assert.Equal(ExpressionType.Constant, nullCall.Arguments[2].NodeType);
        Assert.Equal(typeof(MemoryExtensions), comparerCall.Method.DeclaringType);
    }

    private static void AssertGolden(Case golden)
    {
        using QueryShop shop = QueryShop.Offline();
        Expression tree = shop.Patrons.Where(golden.Predicate).Expression;

        (string sql, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(tree, TerminalOperator.Count);

        Assert.Equal(Count + golden.Sql, sql);
        Assert.Equal(golden.Values, values);
    }

    private static Dictionary<string, Case> BuildStringCases()
    {
        string s = "a%_\\b";
        int n = 3;
        return new()
        {
            ["contains-parameter"] = new(p => p.Name.Contains(s), "strpos(\"t0\".\"Name\", $1) > 0", s),
            ["contains-column"] = new(p => p.Name.Contains(p.Nickname!), "strpos(\"t0\".\"Name\", \"t0\".\"Nickname\") > 0"),
            ["starts-with-parameter"] = new(p => p.Name.StartsWith(s), "\"t0\".\"Name\" LIKE $1", "a\\%\\_\\\\b%"),
            ["ends-with-parameter"] = new(p => p.Name.EndsWith(s), "\"t0\".\"Name\" LIKE $1", "%a\\%\\_\\\\b"),
            ["starts-with-column"] = new(
                p => p.Name.StartsWith(p.Nickname!),
                "starts_with(\"t0\".\"Name\", \"t0\".\"Nickname\")"
            ),
            ["ends-with-column"] = new(
                p => p.Name.EndsWith(p.Nickname!),
                "right(\"t0\".\"Name\", length(\"t0\".\"Nickname\")) = \"t0\".\"Nickname\""
            ),
            ["length"] = new(p => p.Name.Length > n, "length(\"t0\".\"Name\") > $1", n),
            ["to-lower"] = new(p => p.Name.ToLower() == s, "lower(\"t0\".\"Name\") = $1", s),
            ["to-upper"] = new(p => p.Name.ToUpper() == s, "upper(\"t0\".\"Name\") = $1", s),
            ["trim"] = new(p => p.Name.Trim() == s, "btrim(\"t0\".\"Name\", $1) = $2", Whitespace, s),
            ["trim-twice-shares-the-module-parameter"] = new(
                p => p.Name.Trim() == p.Nickname!.Trim(),
                "btrim(\"t0\".\"Name\", $1) = btrim(\"t0\".\"Nickname\", $1)",
                Whitespace
            ),
            ["raw-and-pattern"] = new(
                p => p.Name == s || p.Name.StartsWith(s),
                "\"t0\".\"Name\" = $1 OR \"t0\".\"Name\" LIKE $2",
                s,
                "a\\%\\_\\\\b%"
            ),
        };
    }

    private static Dictionary<string, Case> BuildCollectionCases()
    {
        int[] ids = [1, 2];
        List<int> list = [1, 2];
        HashSet<int> set = [1, 2];
        IEnumerable<int> sequence = ids;
        ImmutableArray<int> immutable = [1, 2];
        Status[] statuses = [Status.Gold, Status.Bronze];
        Status?[] ranks = [Status.Gold, null];
        int?[] maybe = [1, null];
        string?[] names = ["Ann", null];
        int[] none = [];
        return new()
        {
            ["int-array"] = new(p => ids.Contains(p.Id), "\"t0\".\"Id\" = ANY($1)", new[] { 1, 2 }),
            ["list"] = new(p => list.Contains(p.Id), "\"t0\".\"Id\" = ANY($1)", new[] { 1, 2 }),
            ["hash-set"] = new(p => set.Contains(p.Id), "\"t0\".\"Id\" = ANY($1)", new[] { 1, 2 }),
            ["enumerable"] = new(p => sequence.Contains(p.Id), "\"t0\".\"Id\" = ANY($1)", new[] { 1, 2 }),
            ["immutable-array"] = new(p => immutable.Contains(p.Id), "\"t0\".\"Id\" = ANY($1)", new[] { 1, 2 }),
            ["enum-array-integer-column"] = new(p => statuses.Contains(p.Level), "\"t0\".\"Level\" = ANY($1)", new[] { 3, 1 }),
            ["enum-array-text-column"] = new(
                p => statuses.Contains(p.Tier),
                "\"t0\".\"Tier\" = ANY($1::character varying[])",
                (object)new[] { "Gold", "Bronze" }
            ),
            ["nullable-enum-array-with-null"] = new(
                p => ranks.Contains(p.Rank),
                "\"t0\".\"Rank\" = ANY($1) OR \"t0\".\"Rank\" IS NULL",
                new[] { 3 }
            ),
            ["nullable-array-with-null"] = new(
                p => maybe.Contains(p.Id),
                "\"t0\".\"Id\" = ANY($1) OR \"t0\".\"Id\" IS NULL",
                new[] { 1 }
            ),
            ["string-array-with-null"] = new(
                p => names.Contains(p.Nickname),
                "\"t0\".\"Nickname\" = ANY($1) OR \"t0\".\"Nickname\" IS NULL",
                (object)new[] { "Ann" }
            ),
            ["empty"] = new(p => none.Contains(p.Id), "\"t0\".\"Id\" = ANY($1)", Array.Empty<int>()),
        };
    }

    private static Dictionary<string, Refusal> BuildRefusalCases()
    {
        string s = "a";
        Collection<int> collection = [1, 2];
        Status[] statuses = [Status.Gold];
        IEqualityComparer<Status> comparer = EqualityComparer<Status>.Default;
        const string containsForms =
            "Contains translates over an array, Enumerable.Contains(IEnumerable<T>, T), or the Contains(T) of List<T>, HashSet<T>, SortedSet<T>, ICollection<T>, IReadOnlySet<T>, ImmutableArray<T>, ImmutableList<T> or ImmutableHashSet<T>.";
        return new()
        {
            ["contains-string-comparison"] = new(
                p => p.Name.Contains(s, StringComparison.Ordinal),
                "p.Name.Contains(s, <StringComparison>)",
                Overloads
            ),
            ["starts-with-char"] = new(p => p.Name.StartsWith('a'), "p.Name.StartsWith(<Char>)", Overloads),
            ["to-lower-culture"] = new(
                p => p.Name.ToLower(CultureInfo.InvariantCulture) == s,
                "p.Name.ToLower(CultureInfo.InvariantCulture)",
                Overloads
            ),
            ["collection-of-t"] = new(p => collection.Contains(p.Id), "collection.Contains(p.Id)", containsForms),
            ["span-with-comparer"] = new(
                p => statuses.Contains(p.Level, comparer),
                "statuses.Contains(p.Level, comparer)",
                "Contains over an array translates only with the default comparer."
            ),
        };
    }

    private static string BuildWhitespace()
    {
        var chars = new List<char>();
        for (int c = char.MinValue; c <= char.MaxValue; c++)
        {
            if (char.IsWhiteSpace((char)c))
                chars.Add((char)c);
        }
        return new string([.. chars]);
    }

    private sealed record Case(Expression<Func<Patron, bool>> Predicate, string Sql, params object?[] Values);

    private sealed record Refusal(Expression<Func<Patron, bool>> Predicate, string Printed, string Reason);
}
