using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Tests.Data.Query;

public sealed class GroupingGoldenTests
{
    private const string From = " FROM \"Order\" AS \"t0\"";

    private const string ByCustomer = From + " GROUP BY \"t0\".\"CustomerId\"";

    private const string Year = "EXTRACT(YEAR FROM \"t0\".\"PlacedOn\" AT TIME ZONE 'UTC')::integer";

    [Fact]
    public void Aggregates()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        Writes(
            (
                "SELECT \"t0\".\"CustomerId\", COUNT(*)::integer, COALESCE(SUM(\"t0\".\"Total\"), 0)::numeric,"
                    + " MIN(\"t0\".\"Total\"), MAX(\"t0\".\"Total\"), AVG(\"t0\".\"Total\")::numeric"
                    + ByCustomer,
                []
            ),
            Statement(
                ledger,
                ledger
                    .Orders.GroupBy(o => o.CustomerId)
                    .Select(g => new
                    {
                        g.Key,
                        N = g.Count(),
                        Total = g.Sum(o => o.Total),
                        Low = g.Min(o => o.Total),
                        High = g.Max(o => o.Total),
                        Mean = g.Average(o => o.Total),
                    })
            )
        );
        Writes(
            ("SELECT COUNT(*)" + ByCustomer, []),
            Statement(ledger, ledger.Orders.GroupBy(o => o.CustomerId).Select(g => g.LongCount()))
        );
        Writes(
            ("SELECT AVG(\"t0\".\"Quantity\"::double precision) FROM \"Line\" AS \"t0\" GROUP BY \"t0\".\"OrderId\"", []),
            Statement(ledger, ledger.Lines.GroupBy(l => l.OrderId).Select(g => g.Average(l => l.Quantity)))
        );
    }

    [Fact]
    public void Keys()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal t = 100m;
        const string counted = "SELECT \"t0\".\"CustomerId\", COUNT(*)::integer" + ByCustomer;

        Writes(
            (
                "SELECT \"t0\".\"CustomerId\", "
                    + Year
                    + ", COUNT(*)::integer"
                    + From
                    + " GROUP BY \"t0\".\"CustomerId\", "
                    + Year,
                []
            ),
            Statement(
                ledger,
                ledger
                    .Orders.GroupBy(o => new { o.CustomerId, o.PlacedOn.Year })
                    .Select(g => new
                    {
                        g.Key.CustomerId,
                        g.Key.Year,
                        N = g.Count(),
                    })
            )
        );
        Writes(
            ("SELECT \"t0\".\"Total\" > $1, COUNT(*)::integer" + From + " GROUP BY \"t0\".\"Total\" > $1", [100m]),
            Statement(ledger, ledger.Orders.GroupBy(o => o.Total > t).Select(g => new { g.Key, N = g.Count() }))
        );
        Writes(
            ("SELECT $1, COUNT(*)::integer" + From + " GROUP BY $1", [1]),
            Statement(ledger, ledger.Orders.GroupBy(o => 1).Select(g => new { g.Key, N = g.Count() }))
        );
        Writes(
            ("SELECT \"t0\".\"CustomerId\", COALESCE(SUM(\"t0\".\"Total\"), 0)::numeric" + ByCustomer, []),
            Statement(ledger, ledger.Orders.GroupBy(o => o.CustomerId, o => o.Total).Select(g => new { g.Key, Sum = g.Sum() }))
        );
        Writes(
            (counted, []),
            Statement(ledger, ledger.Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count() }))
        );
        Writes(
            (counted, []),
            Statement(ledger, ledger.Orders.GroupBy(o => o.CustomerId, (k, g) => new { Key = k, N = g.Count() }))
        );
        Writes(
            ("SELECT \"t0\".\"CustomerId\", COALESCE(SUM(\"t0\".\"Total\"), 0)::numeric" + ByCustomer, []),
            Statement(
                ledger,
                ledger.Orders.GroupBy(o => o.CustomerId, o => o.Total, (k, totals) => new { Key = k, Sum = totals.Sum() })
            )
        );
        Writes(
            (
                "SELECT \"t1\".\"Name\", COUNT(*)::integer"
                    + From
                    + " LEFT JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\" GROUP BY \"t1\".\"Name\"",
                []
            ),
            Statement(ledger, ledger.Orders.GroupBy(o => o.Customer!.Name).Select(g => new { g.Key, N = g.Count() }))
        );
        const string day = "date_trunc('day', \"t0\".\"PlacedOn\", 'UTC')";
        Writes(
            ("SELECT " + day + ", COUNT(*)::integer" + From + " GROUP BY " + day, []),
            Statement(ledger, ledger.Orders.GroupBy(o => o.PlacedOn.Date).Select(g => new { g.Key, N = g.Count() }))
        );
    }

    [Fact]
    public void Filtered_and_distinct()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal t = 100m;
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        const string countOver = "SELECT COUNT(CASE WHEN \"t0\".\"Total\" > $1 THEN 1 END)::integer" + ByCustomer;
        (string Sql, object?[] Values)[] written =
        [
            Statement(ledger, groups.Select(g => g.Count(o => o.Total > t))),
            Statement(ledger, groups.Select(g => g.Where(o => o.Total > t).Count())),
            Statement(ledger, groups.Select(g => g.Where(o => o.Total > t).Sum(o => o.Total))),
            Statement(ledger, groups.Select(g => g.Select(o => o.Note).Distinct().Count())),
            Statement(ledger, groups.Select(g => g.Select(o => o.Total).Distinct().Count())),
            Statement(ledger, groups.Select(g => g.Select(o => o.Total).Distinct().Sum())),
            Statement(ledger, groups.Select(g => g.Select(o => o.Total).Distinct().Max())),
            Statement(ledger, groups.Select(g => g.Where(o => o.Total > t).Where(o => o.Note != null).Count())),
        ];

        (string Sql, object?[] Values)[] expected =
        [
            (countOver, [100m]),
            (countOver, [100m]),
            ("SELECT COALESCE(SUM(CASE WHEN \"t0\".\"Total\" > $1 THEN \"t0\".\"Total\" END), 0)::numeric" + ByCustomer, [100m]),
            (
                "SELECT (COUNT(DISTINCT \"t0\".\"Note\") + COALESCE(MAX(CASE WHEN \"t0\".\"Note\" IS NULL THEN 1 ELSE 0 END), 0))::integer"
                    + ByCustomer,
                []
            ),
            ("SELECT COUNT(DISTINCT \"t0\".\"Total\")::integer" + ByCustomer, []),
            ("SELECT COALESCE(SUM(DISTINCT \"t0\".\"Total\"), 0)::numeric" + ByCustomer, []),
            ("SELECT MAX(\"t0\".\"Total\")" + ByCustomer, []),
            (
                "SELECT COUNT(CASE WHEN \"t0\".\"Total\" > $1 AND \"t0\".\"Note\" IS NOT NULL THEN 1 END)::integer" + ByCustomer,
                [100m]
            ),
        ];
        Assert.Equal(expected.Length, written.Length);
        for (int i = 0; i < expected.Length; i++)
            Writes(expected[i], written[i]);
        Assert.All(written, statement => Assert.DoesNotContain("FILTER", statement.Sql, StringComparison.Ordinal));
    }

    [Fact]
    public void Refused_group_reads()
    {
        using Led.LedgerContext ledger = LedgerOf<GroupingGoldenTests>.Offline();
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        QueryCache cache = ledger.GetQueries();
        IReadOnlyList<int> before = cache.TextsPerShape();

        NotSupportedException paged = Refused(ledger, groups.Select(g => g.OrderBy(o => o.Total).Take(2).Sum(o => o.Total)));
        Assert.EndsWith(
            ": between a group and its aggregate only Where, Select and Distinct translate, in that order.",
            paged.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            "g.Select(o => new { Id = o.Id, Total = o.Total }).Distinct().Count(): Distinct().Count() of a group counts one scalar: select it first.",
            Refused(ledger, groups.Select(g => g.Select(o => new { o.Id, o.Total }).Distinct().Count())).Message
        );
        Assert.Equal(
            "Order.GroupBy(o => o.Note, <IEqualityComparer<String>>): the overload taking an index, a comparer or a Range is not supported.",
            Refused(ledger, ledger.Orders.GroupBy(o => o.Note, StringComparer.Ordinal).Select(g => g.Count())).Message
        );
        Assert.Equal(
            "o.Customer: a GroupBy key is a scalar or an object of scalars; group by the entity's key instead.",
            Refused(ledger, ledger.Orders.GroupBy(o => o.Customer).Select(g => g.Count())).Message
        );
        Assert.Equal(
            "g.Min(o => o.Status): Min of an enum is not supported.",
            Refused(ledger, groups.Select(g => g.Min(o => o.Status))).Message
        );

        Assert.Equal(before, cache.TextsPerShape());
    }

    [Fact]
    public void A_query_returning_groups_is_refused()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        NotSupportedException error = Refused(ledger, ledger.Orders.GroupBy(o => o.CustomerId));

        Assert.Equal(
            "Order.GroupBy(o => o.CustomerId): a GroupBy must be followed by a Select of each group's Key, aggregates or elements.",
            error.Message
        );
    }

    [Fact]
    public void Grouping_a_paged_select()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int n = 5;

        Writes(
            (
                "SELECT \"t1\".\"c3\", COUNT(*)::integer FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"At\" AS \"c1\","
                    + " \"t0\".\"BackupId\" AS \"c2\", \"t0\".\"CustomerId\" AS \"c3\", \"t0\".\"Day\" AS \"c4\","
                    + " \"t0\".\"LocalStamp\" AS \"c5\", \"t0\".\"Note\" AS \"c6\", \"t0\".\"PlacedOn\" AS \"c7\","
                    + " \"t0\".\"Reference\" AS \"c8\", \"t0\".\"Stamped\" AS \"c9\", \"t0\".\"Status\" AS \"c10\","
                    + " \"t0\".\"Total\" AS \"c11\""
                    + From
                    + " ORDER BY \"t0\".\"Id\" LIMIT $1) AS \"t1\" GROUP BY \"t1\".\"c3\"",
                [5L]
            ),
            Statement(
                ledger,
                ledger.Orders.OrderBy(o => o.Id).Take(n).GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count() })
            )
        );

        Writes(
            (
                "SELECT \"t1\".\"c0\", COALESCE(SUM(\"t1\".\"c1\"), 0)::numeric FROM (SELECT DISTINCT \"t0\".\"CustomerId\" AS \"c0\","
                    + " \"t0\".\"Total\" AS \"c1\""
                    + From
                    + ") AS \"t1\" GROUP BY \"t1\".\"c0\"",
                []
            ),
            Statement(
                ledger,
                ledger
                    .Orders.Select(o => new { o.CustomerId, o.Total })
                    .Distinct()
                    .GroupBy(x => x.CustomerId)
                    .Select(g => new { g.Key, Sum = g.Sum(x => x.Total) })
            )
        );
    }

    [Fact]
    public void Having()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int n = 1;
        decimal t = 100m;
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        const string select = "SELECT \"t0\".\"CustomerId\", COALESCE(SUM(\"t0\".\"Total\"), 0)::numeric" + ByCustomer;

        Writes(
            (select + " HAVING COUNT(*)::integer > $1", [1]),
            Statement(ledger, groups.Where(g => g.Count() > n).Select(g => new { g.Key, Total = g.Sum(o => o.Total) }))
        );
        Writes(
            (select + " HAVING COALESCE(SUM(\"t0\".\"Total\"), 0)::numeric > $1", [100m]),
            Statement(ledger, groups.Select(g => new { g.Key, Total = g.Sum(o => o.Total) }).Where(x => x.Total > t))
        );
        Writes(
            (select + " HAVING COUNT(*)::integer > $1 AND COALESCE(SUM(\"t0\".\"Total\"), 0)::numeric > $2", [1, 100m]),
            Statement(
                ledger,
                groups.Where(g => g.Count() > n).Select(g => new { g.Key, Total = g.Sum(o => o.Total) }).Where(x => x.Total > t)
            )
        );
    }

    [Fact]
    public void Ordering_and_paging_groups()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int a = 1;
        int b = 2;
        decimal t = 100m;
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        const string sum = "COALESCE(SUM(\"t0\".\"Total\"), 0)::numeric";

        Writes(
            ("SELECT \"t0\".\"CustomerId\", " + sum + ByCustomer + " ORDER BY " + sum + " LIMIT $1 OFFSET $2", [2L, 1L]),
            Statement(
                ledger,
                groups.Select(g => new { g.Key, Total = g.Sum(o => o.Total) }).OrderBy(x => x.Total).Skip(a).Take(b)
            )
        );
        Writes(
            (
                "SELECT \"t1\".\"c0\", \"t1\".\"c1\" FROM (SELECT \"t0\".\"CustomerId\" AS \"c0\", "
                    + sum
                    + " AS \"c1\""
                    + ByCustomer
                    + " ORDER BY "
                    + sum
                    + " LIMIT $1) AS \"t1\" WHERE \"t1\".\"c1\" > $2 ORDER BY \"t1\".\"c1\"",
                [2L, 100m]
            ),
            Statement(
                ledger,
                groups
                    .Select(g => new { g.Key, Total = g.Sum(o => o.Total) })
                    .OrderBy(x => x.Total)
                    .Take(b)
                    .Where(x => x.Total > t)
            )
        );
    }

    [Fact]
    public void Terminals_over_groups()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int n = 1;
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        const string keys = "(SELECT \"t0\".\"CustomerId\" AS \"c0\"" + ByCustomer;

        Writes(
            (
                "SELECT COUNT(*) FROM (SELECT \"t0\".\"CustomerId\" AS \"c0\", COUNT(*)::integer AS \"c1\""
                    + ByCustomer
                    + ") AS \"t1\"",
                []
            ),
            Statement(ledger, groups.Select(g => new { g.Key, N = g.Count() }), TerminalOperator.Count)
        );
        Writes(("SELECT COUNT(*) FROM " + keys + ") AS \"t1\"", []), Statement(ledger, groups, TerminalOperator.Count));
        Writes(("SELECT COUNT(*) FROM " + keys + ") AS \"t1\"", []), Statement(ledger, groups, TerminalOperator.LongCount));
        Writes(("SELECT EXISTS (SELECT 1 FROM " + keys + ") AS \"t1\")", []), Statement(ledger, groups, TerminalOperator.Any));
        Writes(
            ("SELECT NOT EXISTS (SELECT 1 FROM " + keys + " HAVING NOT (COUNT(*)::integer > $1)) AS \"t1\")", [1]),
            Statement(ledger, groups.Where(g => g.Count() > n), TerminalOperator.All)
        );
        Writes(
            ("SELECT COUNT(*) FROM " + keys + " HAVING COUNT(*)::integer > $1) AS \"t1\"", [1]),
            Statement(ledger, groups.Where(g => g.Count() > n), TerminalOperator.Count)
        );
    }

    [Fact]
    public void Wrapped_before_composition()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        const string counted =
            "(SELECT \"t0\".\"CustomerId\" AS \"c0\", COUNT(*)::integer AS \"c1\"" + ByCustomer + ") AS \"t1\"";

        Writes(
            (
                "SELECT \"t2\".\"Name\", \"t1\".\"c1\" FROM "
                    + counted
                    + " INNER JOIN \"Customer\" AS \"t2\" ON \"t1\".\"c0\" = \"t2\".\"Id\"",
                []
            ),
            Statement(
                ledger,
                groups
                    .Select(g => new { g.Key, N = g.Count() })
                    .Join(ledger.Customers, x => x.Key, c => (int?)c.Id, (x, c) => new { c.Name, x.N })
            )
        );
        Writes(
            (
                "SELECT \"t0\".\"Name\", \"t2\".\"c1\" FROM \"Customer\" AS \"t0\" INNER JOIN (SELECT \"t1\".\"CustomerId\" AS \"c0\","
                    + " COUNT(*)::integer AS \"c1\" FROM \"Order\" AS \"t1\" GROUP BY \"t1\".\"CustomerId\") AS \"t2\""
                    + " ON \"t0\".\"Id\" = \"t2\".\"c0\"",
                []
            ),
            Statement(
                ledger,
                ledger.Customers.Join(
                    groups.Select(g => new { g.Key, N = g.Count() }),
                    c => (int?)c.Id,
                    x => x.Key,
                    (c, x) => new { c.Name, x.N }
                )
            )
        );
        Writes(
            ("SELECT \"t1\".\"c1\", COUNT(*)::integer FROM " + counted + " GROUP BY \"t1\".\"c1\"", []),
            Statement(
                ledger,
                groups.Select(g => new { g.Key, N = g.Count() }).GroupBy(x => x.N).Select(g => new { g.Key, C = g.Count() })
            )
        );
        Writes(
            (
                "SELECT \"t2\".\"Name\", \"t1\".\"c1\" FROM "
                    + counted
                    + " INNER JOIN \"Customer\" AS \"t2\" ON \"t2\".\"Id\" = \"t1\".\"c0\"",
                []
            ),
            Statement(
                ledger,
                groups
                    .Select(g => new { g.Key, N = g.Count() })
                    .SelectMany(x => ledger.Customers.Where(c => c.Id == x.Key), (x, c) => new { c.Name, x.N })
            )
        );
    }

    [Fact]
    public void Subquery_over_groups()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        IQueryable<IGrouping<int, Led.Order>> years = ledger.Orders.GroupBy(o => o.PlacedOn.Year);
        int n = 2;
        const string others =
            "(SELECT COUNT(*)::integer FROM \"Order\" AS \"t2\""
            + " WHERE EXTRACT(YEAR FROM \"t2\".\"PlacedOn\" AT TIME ZONE 'UTC')::integer = \"t1\".\"c0\")";

        Writes(
            (
                "SELECT \"t1\".\"c0\", \"t1\".\"c1\", "
                    + others
                    + " FROM (SELECT "
                    + Year
                    + " AS \"c0\", COUNT(*)::integer AS \"c1\""
                    + From
                    + " GROUP BY "
                    + Year
                    + ") AS \"t1\"",
                []
            ),
            Statement(
                ledger,
                years.Select(g => new
                {
                    g.Key,
                    N = g.Count(),
                    Others = ledger.Orders.Count(o => o.PlacedOn.Year == g.Key),
                })
            )
        );
        Writes(
            (
                "SELECT \"t1\".\"c0\" FROM (SELECT "
                    + Year
                    + " AS \"c0\""
                    + From
                    + " GROUP BY "
                    + Year
                    + ") AS \"t1\" WHERE "
                    + others
                    + " > $1",
                [2]
            ),
            Statement(ledger, years.Where(g => ledger.Orders.Count(o => o.PlacedOn.Year == g.Key) > n).Select(g => g.Key))
        );
        // A later lambda over the same groups adds its aggregates to the derived table.
        Writes(
            (
                "SELECT \"t1\".\"c0\", \"t1\".\"c1\" FROM (SELECT "
                    + Year
                    + " AS \"c0\", COUNT(*)::integer AS \"c1\""
                    + From
                    + " GROUP BY "
                    + Year
                    + ") AS \"t1\" WHERE "
                    + others
                    + " > $1",
                [2]
            ),
            Statement(
                ledger,
                years.Where(g => ledger.Orders.Count(o => o.PlacedOn.Year == g.Key) > n).Select(g => new { g.Key, N = g.Count() })
            )
        );
    }

    [Fact]
    public void Final_groups_refused()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        const string reason = ": a GroupBy must be followed by a Select of each group's Key, aggregates or elements.";

        foreach (TerminalOperator terminal in new[] { TerminalOperator.ToList, TerminalOperator.First, TerminalOperator.Stream })
            Assert.EndsWith(reason, Refused(ledger, groups, terminal).Message, StringComparison.Ordinal);
        Assert.EndsWith(reason, Refused(ledger, groups.Take(2).Select(g => g.Key)).Message, StringComparison.Ordinal);
    }

    private static (string Sql, object?[] Values) Statement(
        Led.LedgerContext ledger,
        IQueryable query,
        TerminalOperator terminal = TerminalOperator.ToList
    )
    {
        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            ledger.QueryProvider.StatementsForTest(query.Expression, terminal)
        );
        return (sql, [.. values]);
    }

    // A tuple compares its object?[] by reference, so the text and the values are asserted apart.
    private static void Writes((string Sql, object?[] Values) expected, (string Sql, object?[] Values) actual)
    {
        Assert.Equal(expected.Sql, actual.Sql);
        Assert.Equal(expected.Values, actual.Values);
    }

    private static NotSupportedException Refused(
        Led.LedgerContext ledger,
        IQueryable query,
        TerminalOperator terminal = TerminalOperator.ToList
    ) =>
        Assert.Throws<NotSupportedException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Order, object>(query.Expression, terminal, out _)
        );
}
