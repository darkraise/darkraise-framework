using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class OperatorGoldenTests
{
    private const string Table = "FROM \"Patrons\" AS \"t0\"";

    // Patron's mapped columns in model order (the key, then by name), and the read casts the outermost select list writes for those the
    // driver cannot read in their store type.
    private static readonly string[] Columns =
    [
        "Id",
        "Age",
        "Alias",
        "Balance",
        "Created",
        "Day",
        "Discount",
        "Doc",
        "Email",
        "ExternalId",
        "IsActive",
        "Level",
        "Mood",
        "Name",
        "Nickname",
        "Photo",
        "Points",
        "Qty",
        "Rank",
        "Ratio",
        "Score",
        "Stamp",
        "Tier",
        "Units",
    ];

    private static readonly Dictionary<string, string> ReadCasts = new()
    {
        ["Mood"] = "text",
        ["Day"] = "timestamp without time zone",
        ["Units"] = "integer",
        ["Email"] = "text",
    };

    // Pinned from Columns, never read from the translator; the projection goldens reuse it.
    internal static readonly string Entity = string.Join(", ", Columns.Select(c => Read("t0", c, c)));

    private static readonly string Inner = string.Join(", ", Columns.Select((c, i) => $"\"t0\".\"{c}\" AS \"c{i}\""));

    private static readonly string Outer = string.Join(", ", Columns.Select((c, i) => Read("t1", c, "c" + i)));

    private static readonly Dictionary<string, Case> OperatorCases = BuildOperatorCases();

    private static readonly Dictionary<string, Case> WrappingCases = BuildWrappingCases();

    private static readonly Dictionary<string, Refusal> RefusalCases = BuildRefusalCases();

    public static TheoryData<string> OperatorNames => [.. OperatorCases.Keys];

    public static TheoryData<string> WrappingNames => [.. WrappingCases.Keys];

    public static TheoryData<string> RefusalNames => [.. RefusalCases.Keys];

    // The cases that produce SQL text, for the gate check (GateCheckTests); the refusals stay with their own theories.
    internal static IEnumerable<KeyValuePair<string, GoldenQuery>> GateQueries =>
        OperatorCases
            .Select(c => new KeyValuePair<string, GoldenQuery>(
                "Operators/" + c.Key,
                new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
            ))
            .Concat(
                WrappingCases.Select(c => new KeyValuePair<string, GoldenQuery>(
                    "Wrapping/" + c.Key,
                    new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
                ))
            );

    [Theory]
    [MemberData(nameof(OperatorNames))]
    public void Operators(string name) => AssertGolden(OperatorCases[name]);

    [Theory]
    [MemberData(nameof(WrappingNames))]
    public void Wrapping(string name) => AssertGolden(WrappingCases[name]);

    [Theory]
    [MemberData(nameof(RefusalNames))]
    public void Refusals(string name)
    {
        Refusal refusal = RefusalCases[name];
        using QueryShop shop = QueryShop.Offline();
        Expression tree = refusal.Tree(shop);

        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(tree, refusal.Terminal)
        );

        Assert.StartsWith(refusal.Printed + ": ", error.Message, StringComparison.Ordinal);
        Assert.EndsWith(refusal.Reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Negative_counts_translate_clamped()
    {
        using QueryShop shop = QueryShop.Offline();
        int minus = -1;

        (string takeSql, IReadOnlyList<object?> taken) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.OrderBy(p => p.Id).Take(minus).Expression,
            TerminalOperator.ToList
        );
        (string skipSql, IReadOnlyList<object?> skipped) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.OrderBy(p => p.Id).Skip(minus).Expression,
            TerminalOperator.ToList
        );

        Assert.Equal($"SELECT {Entity} {Table} ORDER BY \"t0\".\"Id\" LIMIT $1", takeSql);
        Assert.Equal([0L], taken);
        Assert.Equal($"SELECT {Entity} {Table} ORDER BY \"t0\".\"Id\" OFFSET $1", skipSql);
        Assert.Equal([0L], skipped);
    }

    [Fact]
    public void Printer_never_prints_values()
    {
        using QueryShop shop = QueryShop.Offline();
        Expression<Func<Patron, bool>> predicate = p => Untranslatable(p.Name, "SENTINEL-7f3a");

        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(shop.Patrons.Where(predicate).Expression, TerminalOperator.ToList)
        );

        Assert.DoesNotContain("SENTINEL-7f3a", error.Message, StringComparison.Ordinal);
        Assert.StartsWith("OperatorGoldenTests.Untranslatable(p.Name, <String>): ", error.Message, StringComparison.Ordinal);
        Assert.Equal("OperatorGoldenTests.Untranslatable(p.Name, <String>)", QueryPrinter.Print(predicate.Body, false));
        Assert.Equal(
            "OperatorGoldenTests.Untranslatable(p.Name, \"SENTINEL-7f3a\")",
            QueryPrinter.Print(predicate.Body, sensitive: true)
        );
    }

    [Theory]
    [InlineData("take", "Take without OrderBy in a query of Patron: which rows it returns is not determined.")]
    [InlineData("skip", "Skip without OrderBy in a query of Patron: which rows it returns is not determined.")]
    [InlineData("first", "First without OrderBy in a query of Patron: which rows it returns is not determined.")]
    [InlineData(
        "first-or-default",
        "FirstOrDefault without OrderBy in a query of Patron: which rows it returns is not determined."
    )]
    [InlineData("first-with-predicate", null)]
    [InlineData("single", null)]
    [InlineData("ordered-take", null)]
    [InlineData("ordered-first", null)]
    public void Paging_warning(string name, string? expected)
    {
        using QueryShop shop = QueryShop.Offline();
        int k = 3;
        (IQueryable<Patron> query, TerminalOperator terminal) = name switch
        {
            "take" => (shop.Patrons.Take(5), TerminalOperator.ToList),
            "skip" => (shop.Patrons.Skip(5), TerminalOperator.ToList),
            "first" => (shop.Patrons, TerminalOperator.First),
            "first-or-default" => (shop.Patrons, TerminalOperator.FirstOrDefault),
            "first-with-predicate" => (shop.Patrons.Where(p => p.Id == k), TerminalOperator.FirstOrDefault),
            "single" => (shop.Patrons, TerminalOperator.Single),
            "ordered-take" => (shop.Patrons.OrderBy(p => p.Id).Take(5), TerminalOperator.ToList),
            _ => (shop.Patrons.OrderBy(p => p.Name), TerminalOperator.First),
        };

        Assert.Equal(expected, Translate(shop, query.Expression, terminal).PagingWarning);
    }

    [Fact]
    public void Projection_plans_read_by_ordinal()
    {
        using QueryShop shop = QueryShop.Offline();

        TranslatedQuery entities = Translate(shop, ((IQueryable<Patron>)shop.Patrons).Expression, TerminalOperator.ToList);
        TranslatedQuery wrapped = Translate(
            shop,
            shop.Patrons.OrderBy(p => p.Name).Select(p => p.Id).Take(2).Skip(1).Expression,
            TerminalOperator.ToList
        );
        TranslatedQuery count = Translate(shop, ((IQueryable<Patron>)shop.Patrons).Expression, TerminalOperator.Count);

        EntityProjection entity = Assert.IsType<EntityProjection>(entities.Projection);
        Assert.Equal(typeof(Patron), entity.Type.ClrType);
        Assert.Equal(Enumerable.Range(0, Columns.Length), entity.Ordinals);
        ScalarProjection id = Assert.IsType<ScalarProjection>(wrapped.Projection);
        Assert.Equal((0, typeof(int)), (id.Ordinal, id.ResultType));
        ScalarProjection counted = Assert.IsType<ScalarProjection>(count.Projection);
        Assert.Equal((0, typeof(int)), (counted.Ordinal, counted.ResultType));
    }

    public static bool Untranslatable(string name, string marker) => name == marker;

    private static TranslatedQuery Translate(QueryShop shop, Expression tree, TerminalOperator terminal)
    {
        ShapeKey key = ShapeKey.Capture(tree, terminal);
        Assert.True(key.TryMatch(tree, terminal, out object?[] values));
        return QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, values),
            shop.GetModel(),
            shop.GetRowTypes(),
            PostgresSqlDialect.Instance,
            sensitive: false
        );
    }

    private static void AssertGolden(Case golden)
    {
        using QueryShop shop = QueryShop.Offline();

        (string sql, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(
            golden.Query(shop).Expression,
            golden.Terminal
        );

        Assert.Equal(golden.Sql, sql);
        Assert.Equal(golden.Values, values);
    }

    private static string Read(string table, string column, string name) =>
        ReadCasts.TryGetValue(column, out string? type)
            ? $"\"{table}\".\"{name}\"::{type} AS \"{name}\""
            : $"\"{table}\".\"{name}\"";

    private static Dictionary<string, Case> BuildOperatorCases()
    {
        int x = 30;
        int n = 5;
        int a = 2;
        int b = 3;
        return new()
        {
            ["where-count"] = new(
                s => s.Patrons.Where(p => p.Age > x && p.IsActive),
                TerminalOperator.Count,
                $"SELECT COUNT(*) {Table} WHERE \"t0\".\"Age\" > $1 AND \"t0\".\"IsActive\"",
                [x]
            ),
            ["where-list"] = new(
                s => s.Patrons.Where(p => p.Age > x).Where(p => p.IsActive || !(p.Id == n)),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} WHERE \"t0\".\"Age\" > $1 AND (\"t0\".\"IsActive\" OR NOT (\"t0\".\"Id\" = $2))",
                [x, n]
            ),
            ["order-by"] = new(
                s => s.Patrons.OrderBy(p => p.Name),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} ORDER BY \"t0\".\"Name\"",
                []
            ),
            ["order-by-descending-then-by"] = new(
                s => s.Patrons.OrderByDescending(p => p.Age).ThenBy(p => p.Name).ThenByDescending(p => p.Id),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} ORDER BY \"t0\".\"Age\" DESC, \"t0\".\"Name\", \"t0\".\"Id\" DESC",
                []
            ),
            ["order-by-nullable"] = new(
                s => s.Patrons.OrderBy(p => p.Nickname).ThenByDescending(p => p.Rank),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} ORDER BY \"t0\".\"Nickname\" NULLS FIRST, \"t0\".\"Rank\" DESC NULLS LAST",
                []
            ),
            ["skip"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Skip(n),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} ORDER BY \"t0\".\"Id\" OFFSET $1",
                [5L]
            ),
            ["take"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(n),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} ORDER BY \"t0\".\"Id\" LIMIT $1",
                [5L]
            ),
            ["skip-take"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Skip(a).Take(b),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} ORDER BY \"t0\".\"Id\" LIMIT $1 OFFSET $2",
                [3L, 2L]
            ),
            ["distinct"] = new(s => s.Patrons.Distinct(), TerminalOperator.ToList, $"SELECT DISTINCT {Entity} {Table}", []),
            ["distinct-drops-order"] = new(
                s => s.Patrons.OrderBy(p => p.Name).Distinct(),
                TerminalOperator.ToList,
                $"SELECT DISTINCT {Entity} {Table}",
                []
            ),
            ["first"] = new(
                s => s.Patrons.OrderBy(p => p.Id),
                TerminalOperator.First,
                $"SELECT {Entity} {Table} ORDER BY \"t0\".\"Id\" LIMIT 1",
                []
            ),
            ["first-or-default"] = new(
                s => s.Patrons.Where(p => p.Id == n),
                TerminalOperator.FirstOrDefault,
                $"SELECT {Entity} {Table} WHERE \"t0\".\"Id\" = $1 LIMIT 1",
                [n]
            ),
            ["single"] = new(s => s.Patrons, TerminalOperator.Single, $"SELECT {Entity} {Table} LIMIT 2", []),
            ["single-or-default"] = new(
                s => s.Patrons.Where(p => p.Id == n),
                TerminalOperator.SingleOrDefault,
                $"SELECT {Entity} {Table} WHERE \"t0\".\"Id\" = $1 LIMIT 2",
                [n]
            ),
            ["any"] = new(s => s.Patrons, TerminalOperator.Any, $"SELECT EXISTS (SELECT 1 {Table})", []),
            ["any-ordered-where"] = new(
                s => s.Patrons.OrderBy(p => p.Name).Where(p => p.IsActive),
                TerminalOperator.Any,
                $"SELECT EXISTS (SELECT 1 {Table} WHERE \"t0\".\"IsActive\")",
                []
            ),
            ["all"] = new(
                s => s.Patrons.Where(p => p.IsActive),
                TerminalOperator.All,
                $"SELECT NOT EXISTS (SELECT 1 {Table} WHERE NOT (\"t0\".\"IsActive\"))",
                []
            ),
            ["all-after-where"] = new(
                s => s.Patrons.Where(p => p.Age > x).Where(p => p.IsActive),
                TerminalOperator.All,
                $"SELECT NOT EXISTS (SELECT 1 {Table} WHERE \"t0\".\"Age\" > $1 AND NOT (\"t0\".\"IsActive\"))",
                [x]
            ),
            ["count"] = new(s => s.Patrons, TerminalOperator.Count, $"SELECT COUNT(*) {Table}", []),
            ["long-count"] = new(s => s.Patrons, TerminalOperator.LongCount, $"SELECT COUNT(*) {Table}", []),
            ["sum"] = new(
                s => s.Patrons.Select(p => p.Age),
                TerminalOperator.Sum,
                $"SELECT COALESCE(SUM(\"t0\".\"Age\"), 0)::integer {Table}",
                []
            ),
            ["sum-decimal"] = new(
                s => s.Patrons.Select(p => p.Balance),
                TerminalOperator.Sum,
                $"SELECT COALESCE(SUM(\"t0\".\"Balance\"), 0)::numeric {Table}",
                []
            ),
            ["average"] = new(
                s => s.Patrons.Select(p => p.Age),
                TerminalOperator.Average,
                $"SELECT AVG(\"t0\".\"Age\"::double precision) {Table}",
                []
            ),
            ["min"] = new(s => s.Patrons.Select(p => p.Age), TerminalOperator.Min, $"SELECT MIN(\"t0\".\"Age\") {Table}", []),
            ["max"] = new(s => s.Patrons.Select(p => p.Name), TerminalOperator.Max, $"SELECT MAX(\"t0\".\"Name\") {Table}", []),
            ["select-scalar"] = new(
                s => s.Patrons.Select(p => p.Id),
                TerminalOperator.ToList,
                $"SELECT \"t0\".\"Id\" {Table}",
                []
            ),
            ["as-no-tracking"] = new(
                s => s.Patrons.AsNoTracking().Where(p => p.IsActive),
                TerminalOperator.ToList,
                $"SELECT {Entity} {Table} WHERE \"t0\".\"IsActive\"",
                []
            ),
        };
    }

    private static Dictionary<string, Case> BuildWrappingCases()
    {
        int x = 30;
        int n = 5;
        int a = 2;
        int b = 3;
        const string limited = "ORDER BY \"t0\".\"Id\" LIMIT $1) AS \"t1\"";
        return new()
        {
            ["take-where"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(n).Where(p => p.Age > x),
                TerminalOperator.ToList,
                $"SELECT {Outer} FROM (SELECT {Inner} {Table} {limited} WHERE \"t1\".\"c1\" > $2 ORDER BY \"t1\".\"c0\"",
                [5L, x]
            ),
            ["distinct-count"] = new(
                s => s.Patrons.Distinct(),
                TerminalOperator.Count,
                $"SELECT COUNT(*) FROM (SELECT DISTINCT {Inner} {Table}) AS \"t1\"",
                []
            ),
            ["skip-count"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Skip(n),
                TerminalOperator.Count,
                $"SELECT COUNT(*) FROM (SELECT {Inner} {Table} ORDER BY \"t0\".\"Id\" OFFSET $1) AS \"t1\"",
                [5L]
            ),
            ["select-distinct-order-by"] = new(
                s => s.Patrons.Select(p => p.Name).Distinct().OrderBy(name => name),
                TerminalOperator.ToList,
                $"SELECT \"t1\".\"c0\" FROM (SELECT DISTINCT \"t0\".\"Name\" AS \"c0\" {Table}) AS \"t1\" ORDER BY \"t1\".\"c0\"",
                []
            ),
            ["take-skip"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(a).Skip(b),
                TerminalOperator.ToList,
                $"SELECT {Outer} FROM (SELECT {Inner} {Table} {limited} ORDER BY \"t1\".\"c0\" OFFSET $2",
                [2L, 3L]
            ),
            ["skip-skip"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Skip(a).Skip(b),
                TerminalOperator.ToList,
                $"SELECT {Outer} FROM (SELECT {Inner} {Table} ORDER BY \"t0\".\"Id\" OFFSET $1) AS \"t1\" ORDER BY \"t1\".\"c0\" OFFSET $2",
                [2L, 3L]
            ),
            ["take-take"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(a).Take(b),
                TerminalOperator.ToList,
                $"SELECT {Outer} FROM (SELECT {Inner} {Table} {limited} ORDER BY \"t1\".\"c0\" LIMIT $2",
                [2L, 3L]
            ),
            ["take-first"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(n),
                TerminalOperator.First,
                $"SELECT {Outer} FROM (SELECT {Inner} {Table} {limited} ORDER BY \"t1\".\"c0\" LIMIT 1",
                [5L]
            ),
            ["take-any"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(n),
                TerminalOperator.Any,
                $"SELECT EXISTS (SELECT 1 FROM (SELECT {Inner} {Table} {limited})",
                [5L]
            ),
            ["take-order-by"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(n).OrderBy(p => p.Name),
                TerminalOperator.ToList,
                $"SELECT {Outer} FROM (SELECT {Inner} {Table} {limited} ORDER BY \"t1\".\"c13\"",
                [5L]
            ),
            ["take-distinct"] = new(
                s => s.Patrons.OrderBy(p => p.Id).Take(n).Distinct(),
                TerminalOperator.ToList,
                $"SELECT DISTINCT {Outer} FROM (SELECT {Inner} {Table} {limited}",
                [5L]
            ),
            ["hidden-ordering-skip"] = new(
                s => s.Patrons.OrderBy(p => p.Name).Select(p => p.Id).Take(a).Skip(b),
                TerminalOperator.ToList,
                "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" "
                    + $"{Table} ORDER BY \"t0\".\"Name\" LIMIT $1) AS \"t1\" ORDER BY \"t1\".\"c1\" OFFSET $2",
                [2L, 3L]
            ),
            ["hidden-ordering-where"] = new(
                s => s.Patrons.OrderBy(p => p.Name).Select(p => p.Id).Take(n).Where(id => id > x),
                TerminalOperator.ToList,
                "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" "
                    + $"{Table} ORDER BY \"t0\".\"Name\" LIMIT $1) AS \"t1\" WHERE \"t1\".\"c0\" > $2 ORDER BY \"t1\".\"c1\"",
                [5L, x]
            ),
            ["order-by-count"] = new(s => s.Patrons.OrderBy(p => p.Name), TerminalOperator.Count, $"SELECT COUNT(*) {Table}", []),
            ["distinct-sum"] = new(
                s => s.Patrons.Select(p => p.Age).Distinct(),
                TerminalOperator.Sum,
                $"SELECT COALESCE(SUM(\"t1\".\"c0\"), 0)::integer FROM (SELECT DISTINCT \"t0\".\"Age\" AS \"c0\" {Table}) AS \"t1\"",
                []
            ),
        };
    }

    private static Dictionary<string, Refusal> BuildRefusalCases()
    {
        const string unsupported = " is not supported by Darkraise.Data queries.";
        const string overload = "the overload taking an index, a comparer or a Range is not supported.";
        const string subquery = "a query reads one set; subqueries arrive with epic 17.";
        IQueryable<Patron> Patrons(QueryShop s) => s.Patrons;
        return new()
        {
            ["group-by"] = new(
                s => Patrons(s).GroupBy(p => p.Age).Expression,
                TerminalOperator.ToList,
                "Patron.GroupBy(p => p.Age)",
                "GroupBy" + unsupported
            ),
            ["join"] = new(
                s => Patrons(s).Join(s.Visits, p => p.Id, v => v.PatronId, (p, v) => p).Expression,
                TerminalOperator.ToList,
                "Patron.Join(Visit, p => p.Id, v => v.PatronId, (p, v) => p)",
                "Join" + unsupported
            ),
            ["last"] = new(
                s => Expression.Call(typeof(Queryable), nameof(Queryable.Last), [typeof(Patron)], Patrons(s).Expression),
                TerminalOperator.ToList,
                "Patron.Last()",
                "Last" + unsupported
            ),
            ["reverse"] = new(
                s => Patrons(s).Reverse().Expression,
                TerminalOperator.ToList,
                "Patron.Reverse()",
                "Reverse" + unsupported
            ),
            ["element-at"] = new(
                s =>
                    Expression.Call(
                        typeof(Queryable),
                        nameof(Queryable.ElementAt),
                        [typeof(Patron)],
                        Patrons(s).Expression,
                        Expression.Constant(1)
                    ),
                TerminalOperator.ToList,
                "Patron.ElementAt(<Int32>)",
                "ElementAt" + unsupported
            ),
            ["indexed-where"] = new(
                s => Patrons(s).Where((p, i) => i > 1).Expression,
                TerminalOperator.ToList,
                "Patron.Where((p, i) => i > <Int32>)",
                overload
            ),
            ["comparer-order-by"] = new(
                s => Patrons(s).OrderBy(p => p.Name, StringComparer.Ordinal).Expression,
                TerminalOperator.ToList,
                "Patron.OrderBy(p => p.Name, <IComparer<String>>)",
                overload
            ),
            ["then-by-after-take"] = new(
                s =>
                    Expression.Call(
                        typeof(Queryable),
                        nameof(Queryable.ThenBy),
                        [typeof(Patron), typeof(string)],
                        Expression.Convert(Patrons(s).OrderBy(p => p.Id).Take(5).Expression, typeof(IOrderedQueryable<Patron>)),
                        Expression.Quote((Expression<Func<Patron, string>>)(p => p.Name))
                    ),
                TerminalOperator.ToList,
                "((IOrderedQueryable<Patron>)Patron.OrderBy(p => p.Id).Take(<Int32>)).ThenBy(p => p.Name)",
                "ThenBy applies only directly after OrderBy, OrderByDescending, ThenBy or ThenByDescending."
            ),
            ["second-set"] = new(
                s => Patrons(s).Where(p => s.Visits.Any(v => v.PatronId == p.Id)).Expression,
                TerminalOperator.ToList,
                "s.Visits",
                subquery
            ),
            ["captured-queryable"] = new(
                s =>
                {
                    IQueryable<Visit> visits = s.Visits.Where(v => v.Id > 0);
                    return Patrons(s).Where(p => visits.Any(v => v.PatronId == p.Id)).Expression;
                },
                TerminalOperator.ToList,
                "visits",
                subquery
            ),
        };
    }

    private sealed record Case(Func<QueryShop, IQueryable> Query, TerminalOperator Terminal, string Sql, object?[] Values);

    private sealed record Refusal(Func<QueryShop, Expression> Tree, TerminalOperator Terminal, string Printed, string Reason);
}
