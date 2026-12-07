using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class SubqueryGoldenTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Customers = "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\"";

    private const string Orders = " FROM \"Order\" AS \"t1\" WHERE \"t1\".\"CustomerId\" = \"t0\".\"Id\"";

    private static readonly string PagedOrders = string.Join(
        ", ",
        new[]
        {
            "Id",
            "At",
            "BackupId",
            "CustomerId",
            "Day",
            "LocalStamp",
            "Note",
            "PlacedOn",
            "Reference",
            "Stamped",
            "Status",
            "Total",
        }.Select((column, i) => $"\"t1\".\"{column}\" AS \"c{i}\"")
    );

    [Fact]
    public void Navigation_predicates()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal t = 100m;

        Writes(
            (Customers + " WHERE EXISTS (SELECT 1" + Orders + " AND \"t1\".\"Total\" > $1)", [100m]),
            Statement(ledger, ledger.Customers.Where(c => c.Orders.Any(o => o.Total > t)).Select(c => c.Id))
        );
        Writes(
            (Customers + " WHERE EXISTS (SELECT 1" + Orders + ")", []),
            Statement(ledger, ledger.Customers.Where(c => c.Orders.Any()).Select(c => c.Id))
        );
        Writes(
            (Customers + " WHERE NOT EXISTS (SELECT 1" + Orders + " AND NOT (\"t1\".\"Total\" > $1))", [100m]),
            Statement(ledger, ledger.Customers.Where(c => c.Orders.All(o => o.Total > t)).Select(c => c.Id))
        );

        using var blog = new Rel.BlogContext(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        string l = "news";
        (string tagged, object?[] values) = Statement(
            blog,
            blog.Set<Rel.Post>().Where(p => p.Tags.Any(tag => tag.Label == l)).Select(p => p.Id)
        );
        Assert.StartsWith("SELECT \"t0\".\"Id\" FROM \"Post\" AS \"t0\" WHERE EXISTS (SELECT 1 FROM \"", tagged);
        Assert.Contains(" INNER JOIN \"Tag\" AS \"t2\" ON ", tagged);
        Assert.EndsWith(" AND \"t2\".\"Label\" = $1)", tagged);
        Assert.Equal(["news"], values);
    }

    [Fact]
    public void Scalar_aggregates()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int n = 1;
        decimal t = 100m;

        Writes(
            (Customers + " WHERE (SELECT COUNT(*)::integer" + Orders + ") > $1", [1]),
            Statement(ledger, ledger.Customers.Where(c => c.Orders.Count() > n).Select(c => c.Id))
        );

        static string Over(int alias, string value) =>
            $"(SELECT {value} FROM \"Order\" AS \"t{alias}\" WHERE \"t{alias}\".\"CustomerId\" = \"t0\".\"Id\")";
        Writes(
            (
                "SELECT "
                    + string.Join(
                        ", ",
                        Over(1, "COUNT(*)::integer"),
                        Over(2, "COUNT(*)"),
                        Over(3, "COALESCE(SUM(\"t3\".\"Total\"), 0)::numeric"),
                        Over(4, "MAX(\"t4\".\"Total\")"),
                        Over(5, "MIN(\"t5\".\"Total\")"),
                        Over(6, "AVG(\"t6\".\"Total\")::numeric"),
                        "(SELECT COUNT(*)::integer FROM \"Order\" AS \"t7\" WHERE \"t7\".\"CustomerId\" = \"t0\".\"Id\""
                            + " AND \"t7\".\"Total\" > $1)"
                    )
                    + " FROM \"Customer\" AS \"t0\"",
                [100m]
            ),
            Statement(
                ledger,
                ledger.Customers.Select(c => new
                {
                    N = c.Orders.Count(),
                    L = c.Orders.LongCount(),
                    S = c.Orders.Sum(o => o.Total),
                    High = c.Orders.Max(o => o.Total),
                    Low = c.Orders.Min(o => o.Total),
                    Mean = c.Orders.Average(o => o.Total),
                    Over = c.Orders.Count(o => o.Total > t),
                })
            )
        );

        IQueryable<int> counted = ledger.Customers.Select(c => ledger.Orders.Where(o => o.CustomerId == c.Id).Count());
        Writes(("SELECT (SELECT COUNT(*)::integer" + Orders + ") FROM \"Customer\" AS \"t0\"", []), Statement(ledger, counted));
        QuerySplicer.Splice(
            counted.Expression,
            TerminalOperator.ToList,
            ledger.GetQueries(),
            ledger.QueryProvider,
            out QueryCache.ShapeMatch match
        );
        Assert.Single(match.SetSlots);
    }

    [Fact]
    public void Contains_over_a_subquery()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal m = 50m;

        Writes(
            (
                "SELECT \"t0\".\"Id\" FROM \"Order\" AS \"t0\" WHERE EXISTS (SELECT 1 FROM \"Customer\" AS \"t1\""
                    + " WHERE \"t1\".\"MinTotal\" > $1 AND \"t1\".\"Id\" = \"t0\".\"CustomerId\")",
                [50m]
            ),
            Statement(
                ledger,
                ledger
                    .Orders.Where(o => ledger.Customers.Where(c => c.MinTotal > m).Select(c => (int?)c.Id).Contains(o.CustomerId))
                    .Select(o => o.Id)
            )
        );

        int?[] ids = [1, 2];
        (string array, _) = Statement(ledger, ledger.Orders.Where(o => ids.Contains(o.CustomerId)).Select(o => o.Id));
        Assert.Contains("= ANY($1)", array, StringComparison.Ordinal);
        Assert.DoesNotContain("EXISTS", array, StringComparison.Ordinal);
    }

    [Fact]
    public void Composed_subqueries()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        Writes(
            (
                "SELECT (SELECT COALESCE(SUM(\"t2\".\"c0\"), 0)::numeric FROM (SELECT \"t1\".\"Total\" AS \"c0\""
                    + Orders
                    + " ORDER BY \"t1\".\"PlacedOn\" LIMIT $1 OFFSET $2) AS \"t2\") FROM \"Customer\" AS \"t0\"",
                [2L, 1L]
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2).Sum(o => o.Total)))
        );
        Writes(
            (
                "SELECT (SELECT COUNT(*)::integer FROM (SELECT DISTINCT \"t1\".\"Status\" AS \"c0\""
                    + Orders
                    + ") AS \"t2\") FROM \"Customer\" AS \"t0\"",
                []
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.Status).Distinct().Count()))
        );
        Writes(
            (
                "SELECT (SELECT COALESCE(SUM(\"t2\".\"Quantity\"), 0)::integer FROM \"Order\" AS \"t1\" INNER JOIN \"Line\" AS \"t2\""
                    + " ON \"t1\".\"Id\" = \"t2\".\"OrderId\" WHERE \"t1\".\"CustomerId\" = \"t0\".\"Id\") FROM \"Customer\" AS \"t0\"",
                []
            ),
            Statement(
                ledger,
                ledger.Customers.Select(c => c.Orders.Join(ledger.Lines, o => o.Id, l => l.OrderId, (o, l) => l.Quantity).Sum())
            )
        );
        Writes(
            (
                "SELECT (SELECT COUNT(*)::integer FROM (SELECT \"t1\".\"Status\" AS \"c0\""
                    + Orders
                    + " GROUP BY \"t1\".\"Status\") AS \"t2\") FROM \"Customer\" AS \"t0\"",
                []
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.GroupBy(o => o.Status).Count()))
        );
    }

    // A sequence that pages or is distinct is a derived table before All, Any, Contains or a GroupJoin group reads it, so
    // the test applies to the page, not to every row the page is cut from.
    [Fact]
    public void Wrapped_sequences()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal t = 100m;
        var order = new Led.Order { Id = 9 };
        Led.OrderStatus s = Led.OrderStatus.Paid;
        string page = " FROM (SELECT " + PagedOrders + Orders + " ORDER BY \"t1\".\"Id\" LIMIT $1) AS \"t2\"";

        Writes(
            (Customers + " WHERE NOT EXISTS (SELECT 1" + page + " WHERE NOT (\"t2\".\"c11\" > $2))", [1L, 100m]),
            Statement(
                ledger,
                ledger.Customers.Where(c => c.Orders.OrderBy(o => o.Id).Take(1).All(o => o.Total > t)).Select(c => c.Id)
            )
        );
        Writes(
            (Customers + " WHERE EXISTS (SELECT 1" + page + " WHERE \"t2\".\"c11\" > $2)", [2L, 100m]),
            Statement(
                ledger,
                ledger.Customers.Where(c => c.Orders.OrderBy(o => o.Id).Take(2).Any(o => o.Total > t)).Select(c => c.Id)
            )
        );
        Writes(
            (Customers + " WHERE EXISTS (SELECT 1" + page + " WHERE \"t2\".\"c0\" = $2)", [2L, 9]),
            Statement(ledger, ledger.Customers.Where(c => c.Orders.OrderBy(o => o.Id).Take(2).Contains(order)).Select(c => c.Id))
        );
        Writes(
            (
                Customers
                    + " WHERE EXISTS (SELECT 1 FROM (SELECT DISTINCT \"t1\".\"Status\" AS \"c0\""
                    + Orders
                    + ") AS \"t2\" WHERE \"t2\".\"c0\" = $1)",
                [1]
            ),
            Statement(
                ledger,
                ledger.Customers.Where(c => c.Orders.Select(o => o.Status).Distinct().Contains(s)).Select(c => c.Id)
            )
        );
        Writes(
            (
                "SELECT \"t0\".\"Id\" FROM \"Order\" AS \"t0\" WHERE EXISTS (SELECT 1 FROM (SELECT \"t1\".\"Id\" AS \"c0\""
                    + " FROM \"Customer\" AS \"t1\" ORDER BY \"t1\".\"Id\" LIMIT $1) AS \"t2\" WHERE \"t2\".\"c0\" = \"t0\".\"CustomerId\")",
                [2L]
            ),
            Statement(
                ledger,
                ledger
                    .Orders.Where(o => ledger.Customers.OrderBy(c => c.Id).Take(2).Select(c => (int?)c.Id).Contains(o.CustomerId))
                    .Select(o => o.Id)
            )
        );
        Writes(
            (
                "SELECT \"t0\".\"Name\", (SELECT COUNT(*)::integer FROM (SELECT "
                    + PagedOrders
                    + " FROM \"Order\" AS \"t1\" ORDER BY \"t1\".\"Id\" LIMIT $1) AS \"t2\" WHERE \"t2\".\"c3\" = \"t0\".\"Id\")"
                    + " FROM \"Customer\" AS \"t0\"",
                [3L]
            ),
            Statement(
                ledger,
                ledger.Customers.GroupJoin(
                    ledger.Orders.OrderBy(o => o.Id).Take(3),
                    c => c.Id,
                    o => o.CustomerId,
                    (c, g) => new { c.Name, N = g.Count() }
                )
            )
        );
    }

    [Fact]
    public void Contains_null()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        Led.Order? none = null;

        Writes(
            (Customers + " WHERE EXISTS (SELECT 1" + Orders + " AND \"t1\".\"Id\" IS NULL)", []),
            Statement(ledger, ledger.Customers.Where(c => c.Orders.Contains(none!)).Select(c => c.Id))
        );
    }

    [Fact]
    public void First_as_a_value()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal t = 100m;
        static string Each(string value) => "SELECT " + value + " FROM \"Customer\" AS \"t0\"";

        Writes(
            (Each("COALESCE((SELECT \"t1\".\"Total\"" + Orders + " ORDER BY \"t1\".\"PlacedOn\" DESC LIMIT 1), 0)"), []),
            Statement(
                ledger,
                ledger.Customers.Select(c => c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault())
            )
        );
        Writes(
            (Each("(SELECT \"t1\".\"Total\"" + Orders + " ORDER BY \"t1\".\"Id\" LIMIT 1)"), []),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.OrderBy(o => o.Id).First().Total))
        );
        Writes(
            (Each("(SELECT \"t1\".\"Reference\"" + Orders + " LIMIT 1)"), []),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Select(o => (Guid?)o.Reference).FirstOrDefault()))
        );
        Writes(
            (Each("COALESCE((SELECT \"t1\".\"Total\" > $1" + Orders + " LIMIT 1), FALSE)"), [100m]),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.Total > t).FirstOrDefault()))
        );
        Writes(
            (
                Each(
                    "(SELECT \"t2\".\"Name\" FROM \"Order\" AS \"t1\" LEFT JOIN \"Customer\" AS \"t2\" ON \"t1\".\"CustomerId\" = \"t2\".\"Id\""
                        + " WHERE \"t1\".\"CustomerId\" = \"t0\".\"Id\" LIMIT 1)"
                ),
                []
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.First().Customer!.Name))
        );
        Writes(
            (Each("(SELECT \"t1\".\"Id\"" + Orders + " AND \"t1\".\"Total\" > $1 LIMIT 1)"), [100m]),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.First(o => o.Total > t).Id))
        );
    }

    [Fact]
    public void Single_as_a_value()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        const string Single = "(SELECT \"t1\".\"Total\"" + Orders + ")";

        Writes(
            ("SELECT " + Single + " FROM \"Customer\" AS \"t0\"", []),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.OrderBy(o => o.Id).Select(o => o.Total).Single()))
        );
        Writes(
            ("SELECT COALESCE(" + Single + ", 0) FROM \"Customer\" AS \"t0\"", []),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.Total).SingleOrDefault()))
        );
    }

    [Fact]
    public void First_refusals()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        static string Default(string call, string type) =>
            $": {call} of a non-nullable {type} has no SQL default; select its nullable form, for example (Guid?)o.Id.";
        Assert.EndsWith(
            Default("FirstOrDefault", "Guid"),
            Refused(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.Reference).FirstOrDefault())).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            Default("FirstOrDefault", "DateTime"),
            Refused(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.PlacedOn).FirstOrDefault())).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            Default("SingleOrDefault", "OrderStatus"),
            Refused(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.Status).SingleOrDefault())).Message,
            StringComparison.Ordinal
        );
        Refused(ledger, ledger.Customers.Where(c => c.Orders.First() != null));
    }

    [Fact]
    public void Aliases_follow_outer_joins()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal t = 100m;
        static string Joined(int alias) =>
            $"SELECT \"t0\".\"Id\" FROM \"Order\" AS \"t0\" LEFT JOIN \"Customer\" AS \"t{alias}\" ON \"t0\".\"CustomerId\" = \"t{alias}\".\"Id\"";

        Writes(
            (
                Joined(1)
                    + " WHERE EXISTS (SELECT 1 FROM \"Order\" AS \"t2\" WHERE \"t2\".\"CustomerId\" = \"t1\".\"Id\" AND \"t2\".\"Total\" > $1)",
                [100m]
            ),
            Statement(ledger, ledger.Orders.Where(o => o.Customer!.Orders.Any(x => x.Total > t)).Select(o => o.Id))
        );
        Writes(
            (Joined(2) + " WHERE EXISTS (SELECT 1 FROM \"Customer\" AS \"t1\" WHERE \"t1\".\"Name\" = \"t2\".\"Name\")", []),
            Statement(
                ledger,
                ledger.Orders.Where(o => ledger.Customers.Select(c => c.Name).Contains(o.Customer!.Name)).Select(o => o.Id)
            )
        );
    }

    [Fact]
    public void GroupJoin_groups()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        static string Over(int alias, string value) =>
            $"(SELECT {value} FROM \"Order\" AS \"t{alias}\" WHERE \"t{alias}\".\"CustomerId\" = \"t0\".\"Id\")";
        Writes(
            (
                "SELECT \"t0\".\"Name\", "
                    + Over(1, "COUNT(*)::integer")
                    + ", "
                    + Over(2, "COALESCE(SUM(\"t2\".\"Total\"), 0)::numeric")
                    + " FROM \"Customer\" AS \"t0\"",
                []
            ),
            Statement(
                ledger,
                ledger.Customers.GroupJoin(
                    ledger.Orders,
                    c => c.Id,
                    o => o.CustomerId,
                    (c, g) =>
                        new
                        {
                            c.Name,
                            N = g.Count(),
                            Total = g.Sum(o => o.Total),
                        }
                )
            )
        );

        var carried = ledger.Customers.GroupJoin(ledger.Orders, c => c.Id, o => o.CustomerId, (c, g) => new { c, g });
        Writes(
            ("SELECT \"t0\".\"Name\" FROM \"Customer\" AS \"t0\" WHERE EXISTS (SELECT 1" + Orders + ")", []),
            Statement(ledger, carried.Where(x => x.g.Any()).Select(x => x.c.Name))
        );
        Writes(
            (
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\" FROM \"Customer\" AS \"t0\""
                    + " LEFT JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\"",
                []
            ),
            Statement(ledger, carried.SelectMany(x => x.g.DefaultIfEmpty(), (x, o) => new { x.c.Name, o!.Id }))
        );
        Writes(
            (
                "SELECT \"t1\".\"Id\" FROM \"Customer\" AS \"t0\""
                    + " INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\"",
                []
            ),
            Statement(ledger, carried.SelectMany(x => x.c.Orders, (x, o) => o.Id))
        );

        Assert.EndsWith(
            ": the groups of a GroupJoin cannot be part of a query's result.",
            Refused(ledger, carried).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ": the groups of a GroupJoin cannot be part of a query's result.",
            Refused(ledger, carried.Where(x => x.c.Id > 0)).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Refusals()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        Writes(
            ("SELECT (SELECT COUNT(*)::integer" + Orders + ") FROM \"Customer\" AS \"t0\"", []),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.AsQueryable().Include(o => o.Lines).Count()))
        );

        NotSupportedException fromSql = Assert.Throws<NotSupportedException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Customer, Led.Customer>(
                ledger
                    .Customers.Where(c => ledger.Orders.FromSql($"SELECT * FROM \"Order\"").Any(o => o.CustomerId == c.Id))
                    .Expression,
                TerminalOperator.ToList,
                out _
            )
        );
        Assert.EndsWith(
            ": build the FromSql query outside the lambda and capture it.",
            fromSql.Message,
            StringComparison.Ordinal
        );
    }

    private static NotSupportedException Refused(DbContext context, IQueryable query) =>
        Assert.Throws<NotSupportedException>(() =>
            context.QueryProvider.Executor.Prepare<object, object>(query.Expression, TerminalOperator.ToList, out _)
        );

    private static (string Sql, object?[] Values) Statement(DbContext context, IQueryable query)
    {
        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(query.Expression, TerminalOperator.ToList)
        );
        return (sql, [.. values]);
    }

    // A tuple compares its object?[] by reference, so the text and the values are asserted apart.
    private static void Writes((string Sql, object?[] Values) expected, (string Sql, object?[] Values) actual)
    {
        Assert.Equal(expected.Sql, actual.Sql);
        Assert.Equal(expected.Values, actual.Values);
    }
}
