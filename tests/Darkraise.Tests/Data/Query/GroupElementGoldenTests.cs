using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Tests.Data.Query;

public sealed class GroupElementGoldenTests
{
    private const string Groups = "\"t1\".\"c0\" IS NULL AND ";

    private static readonly string[] OrderColumns =
    [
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
    ];

    [Fact]
    public void Top_per_group()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        IQueryable query = ledger
            .Orders.GroupBy(o => o.CustomerId)
            .Select(g => new
            {
                g.Key,
                N = g.Count(),
                Top = g.OrderByDescending(o => o.Total).Take(2).ToList(),
                Best = g.OrderByDescending(o => o.Total).First(),
                BestTotal = g.OrderByDescending(o => o.Total).First().Total,
            });

        Writes(
            (
                "SELECT \"t1\".\"c0\", \"t1\".\"c1\", "
                    + Columns("t4", 12)
                    + ", \"t4\".\"rn\", "
                    + Columns("t6", 12)
                    + ", \"t6\".\"rn\", (SELECT \"t2\".\"Total\" FROM \"Order\" AS \"t2\" WHERE \"t2\".\"CustomerId\" = \"t1\".\"c0\""
                    + " OR \"t2\".\"CustomerId\" IS NULL AND \"t1\".\"c0\" IS NULL ORDER BY \"t2\".\"Total\" DESC LIMIT 1), \"t1\".\"c0\""
                    + " FROM (SELECT \"t0\".\"CustomerId\" AS \"c0\", COUNT(*)::integer AS \"c1\" FROM \"Order\" AS \"t0\""
                    + " GROUP BY \"t0\".\"CustomerId\") AS \"t1\" LEFT JOIN (SELECT "
                    + Aliased("t3")
                    + ", ROW_NUMBER() OVER (PARTITION BY \"t3\".\"CustomerId\" ORDER BY \"t3\".\"Total\" DESC, \"t3\".\"Id\") AS \"rn\""
                    + " FROM \"Order\" AS \"t3\") AS \"t4\" ON (\"t1\".\"c0\" = \"t4\".\"c3\" OR "
                    + Groups
                    + "\"t4\".\"c3\" IS NULL) AND \"t4\".\"rn\" <= $1 LEFT JOIN (SELECT "
                    + Aliased("t5")
                    + ", ROW_NUMBER() OVER (PARTITION BY \"t5\".\"CustomerId\" ORDER BY \"t5\".\"Total\" DESC, \"t5\".\"Id\") AS \"rn\""
                    + " FROM \"Order\" AS \"t5\") AS \"t6\" ON (\"t1\".\"c0\" = \"t6\".\"c3\" OR "
                    + Groups
                    + "\"t6\".\"c3\" IS NULL) AND \"t6\".\"rn\" <= 1 ORDER BY \"t1\".\"c0\" NULLS FIRST, \"t4\".\"rn\"",
                [2L]
            ),
            Statement(ledger, query)
        );

        NewProjection result = Assert.IsType<NewProjection>(Translate(ledger, query.Expression).Projection);
        Assert.NotNull(result.Identity);
        Assert.Equal([ScalarKind.Int32], result.Identity.Kinds);
        CollectionProjection top = Assert.IsType<CollectionProjection>(result.Arguments[2]);
        Assert.IsType<EntityProjection>(top.Element);
        Assert.Equal([ScalarKind.Int64], top.Identity.Kinds);
        Assert.True(Assert.IsType<EntityProjection>(result.Arguments[3]).Optional);
        Assert.IsType<ScalarProjection>(result.Arguments[4]);
    }

    [Fact]
    public void Expression_key()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        IQueryable byYear = ledger
            .Orders.GroupBy(o => o.PlacedOn.Year)
            .Select(g => new { g.Key, Top = g.OrderBy(o => o.Id).Take(1).ToList() });
        IQueryable all = ledger.Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, Items = g.ToList() });
        IQueryable totals = ledger
            .Orders.GroupBy(o => o.CustomerId, o => o.Total)
            .Select(g => new { g.Key, Totals = g.ToArray() });
        IQueryable selected = ledger
            .Orders.GroupBy(o => o.CustomerId)
            .Select(g => new { g.Key, Totals = g.Select(o => o.Total).ToArray() });

        const string year = "EXTRACT(YEAR FROM \"t2\".\"PlacedOn\" AT TIME ZONE 'UTC')::integer";
        Writes(
            (
                "SELECT \"t1\".\"c0\", "
                    + Columns("t3", 12)
                    + ", \"t3\".\"rn\", \"t1\".\"c0\" FROM (SELECT EXTRACT(YEAR FROM \"t0\".\"PlacedOn\" AT TIME ZONE 'UTC')::integer"
                    + " AS \"c0\" FROM \"Order\" AS \"t0\" GROUP BY EXTRACT(YEAR FROM \"t0\".\"PlacedOn\" AT TIME ZONE 'UTC')::integer)"
                    + " AS \"t1\" LEFT JOIN (SELECT "
                    + Aliased("t2")
                    + $", {year} AS \"c12\", ROW_NUMBER() OVER (PARTITION BY {year} ORDER BY \"t2\".\"Id\", \"t2\".\"Id\") AS \"rn\""
                    + " FROM \"Order\" AS \"t2\") AS \"t3\" ON \"t1\".\"c0\" = \"t3\".\"c12\" AND \"t3\".\"rn\" <= $1"
                    + " ORDER BY \"t1\".\"c0\", \"t3\".\"rn\"",
                [1L]
            ),
            Statement(ledger, byYear)
        );

        const string grouped =
            " FROM (SELECT \"t0\".\"CustomerId\" AS \"c0\" FROM \"Order\" AS \"t0\" GROUP BY \"t0\".\"CustomerId\") AS \"t1\" LEFT JOIN (SELECT ";
        Assert.Equal(
            "SELECT \"t1\".\"c0\", "
                + Columns("t3", 12)
                + ", \"t3\".\"rn\", \"t1\".\"c0\""
                + grouped
                + Aliased("t2")
                + ", ROW_NUMBER() OVER (PARTITION BY \"t2\".\"CustomerId\" ORDER BY \"t2\".\"Id\") AS \"rn\" FROM \"Order\" AS \"t2\")"
                + " AS \"t3\" ON \"t1\".\"c0\" = \"t3\".\"c3\" OR "
                + Groups
                + "\"t3\".\"c3\" IS NULL ORDER BY \"t1\".\"c0\" NULLS FIRST, \"t3\".\"rn\"",
            Statement(ledger, all).Sql
        );
        Assert.Equal(
            "SELECT \"t1\".\"c0\", \"t3\".\"c0\", \"t3\".\"rn\", \"t1\".\"c0\""
                + grouped
                + "\"t2\".\"Total\" AS \"c0\", \"t2\".\"CustomerId\" AS \"c1\", ROW_NUMBER() OVER (PARTITION BY \"t2\".\"CustomerId\")"
                + " AS \"rn\" FROM \"Order\" AS \"t2\") AS \"t3\" ON \"t1\".\"c0\" = \"t3\".\"c1\" OR "
                + Groups
                + "\"t3\".\"c1\" IS NULL ORDER BY \"t1\".\"c0\" NULLS FIRST, \"t3\".\"rn\"",
            Statement(ledger, totals).Sql
        );
        Assert.Equal(
            "SELECT \"t1\".\"c0\", \"t3\".\"c0\", \"t3\".\"rn\", \"t1\".\"c0\""
                + grouped
                + "\"t2\".\"Total\" AS \"c0\", \"t2\".\"Id\" AS \"c1\", \"t2\".\"CustomerId\" AS \"c2\", ROW_NUMBER() OVER"
                + " (PARTITION BY \"t2\".\"CustomerId\" ORDER BY \"t2\".\"Id\") AS \"rn\" FROM \"Order\" AS \"t2\") AS \"t3\""
                + " ON \"t1\".\"c0\" = \"t3\".\"c2\" OR "
                + Groups
                + "\"t3\".\"c2\" IS NULL ORDER BY \"t1\".\"c0\" NULLS FIRST, \"t3\".\"rn\"",
            Statement(ledger, selected).Sql
        );
        CollectionProjection array = Assert.IsType<CollectionProjection>(
            Assert.IsType<NewProjection>(Translate(ledger, totals.Expression).Projection).Arguments[1]
        );
        Assert.Equal(CollectionKind.Array, array.Kind);
        Assert.IsType<ScalarProjection>(array.Element);
    }

    // A result selector reads a group's elements as a Select directly over the groups does (spec §3.8).
    [Fact]
    public void Result_selector()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        Writes(
            Statement(
                ledger,
                ledger
                    .Orders.GroupBy(o => o.CustomerId)
                    .Select(g => new
                    {
                        g.Key,
                        N = g.Count(),
                        Items = g.OrderBy(o => o.Total).Take(2).ToList(),
                    })
            ),
            Statement(
                ledger,
                ledger.Orders.GroupBy(
                    o => o.CustomerId,
                    (k, g) =>
                        new
                        {
                            Key = k,
                            N = g.Count(),
                            Items = g.OrderBy(o => o.Total).Take(2).ToList(),
                        }
                )
            )
        );
        Writes(
            Statement(
                ledger,
                ledger.Orders.GroupBy(o => o.CustomerId, o => o.Total).Select(g => new { g.Key, Totals = g.ToArray() })
            ),
            Statement(
                ledger,
                ledger.Orders.GroupBy(o => o.CustomerId, o => o.Total, (k, g) => new { Key = k, Totals = g.ToArray() })
            )
        );
    }

    [Fact]
    public void After_the_Select()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int n = 1;
        IQueryable query = ledger
            .Orders.GroupBy(o => o.CustomerId)
            .Select(g => new
            {
                g.Key,
                N = g.Count(),
                Items = g.ToList(),
            })
            .Where(x => x.N > n);

        Writes(
            (
                "SELECT \"t1\".\"c0\", \"t1\".\"c1\", "
                    + Columns("t3", 12)
                    + ", \"t3\".\"rn\", \"t1\".\"c0\" FROM (SELECT \"t0\".\"CustomerId\" AS \"c0\", COUNT(*)::integer AS \"c1\""
                    + " FROM \"Order\" AS \"t0\" GROUP BY \"t0\".\"CustomerId\") AS \"t1\" LEFT JOIN (SELECT "
                    + Aliased("t2")
                    + ", ROW_NUMBER() OVER (PARTITION BY \"t2\".\"CustomerId\" ORDER BY \"t2\".\"Id\") AS \"rn\" FROM \"Order\" AS \"t2\")"
                    + " AS \"t3\" ON \"t1\".\"c0\" = \"t3\".\"c3\" OR "
                    + Groups
                    + "\"t3\".\"c3\" IS NULL WHERE \"t1\".\"c1\" > $1 ORDER BY \"t1\".\"c0\" NULLS FIRST, \"t3\".\"rn\"",
                [n]
            ),
            Statement(ledger, query)
        );
    }

    [Fact]
    public void Refusals()
    {
        using Led.LedgerContext ledger = LedgerOf<GroupElementGoldenTests>.Offline();
        QueryCache cache = ledger.GetQueries();
        IReadOnlyList<int> before = cache.TextsPerShape();
        decimal t = 10m;

        var groups = ledger.Orders.GroupBy(o => o.CustomerId);
        Assert.EndsWith(
            ": a GroupBy whose source pages cannot yield its groups' elements.",
            Refused(
                ledger,
                ledger
                    .Orders.OrderBy(o => o.Id)
                    .Take(100)
                    .GroupBy(o => o.CustomerId)
                    .Select(g => new { g.Key, Items = g.ToList() })
            ).Message,
            StringComparison.Ordinal
        );
        foreach (
            IQueryable paged in new IQueryable[]
            {
                ledger.Orders.Union(ledger.Orders.OrderBy(o => o.Id).Take(5)),
                ledger.Orders.Where(o => o.Id > 0).Concat(ledger.Orders.Skip(1)),
                ledger.Customers.Join(ledger.Orders.OrderBy(o => o.Id).Take(5), c => c.Id, o => o.CustomerId, (c, o) => o),
            }
        )
        {
            var source = (IQueryable<Led.Order>)paged;
            Assert.EndsWith(
                ": a GroupBy whose source pages cannot yield its groups' elements.",
                Refused(ledger, source.GroupBy(o => o.CustomerId).Select(g => new { g.Key, Items = g.ToList() })).Message,
                StringComparison.Ordinal
            );
        }
        Assert.Equal(
            "g: read the element in the Select, then filter.",
            Refused(ledger, groups.Where(g => g.First().Total > t).Select(g => g.Key)).Message
        );
        Assert.Equal(
            "g: read the element in the Select, then filter.",
            Refused(ledger, groups.OrderBy(g => g.First().Total).Select(g => g.Key)).Message
        );
        Assert.EndsWith(
            ": a paged sequence that reads the outer row needs LATERAL, which this module does not write.",
            Refused(
                ledger,
                groups.Select(g => new { g.Key, Top = g.Where(o => o.Total > g.Average(x => x.Total)).Take(2).ToList() })
            ).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ": a filter of a group's elements reads the element only, not its group.",
            Refused(
                ledger,
                groups.Select(g => new { g.Key, Top = g.Where(o => o.Total > g.Average(x => x.Total)).ToList() })
            ).Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            "g: a group's elements are read as a list or an array (ToList, ToArray) or by First.",
            Refused(ledger, groups.Select(g => new { g.Key, Items = g })).Message
        );
        Assert.Equal(before, cache.TextsPerShape());
    }

    private static string Aliased(string alias) =>
        string.Join(", ", OrderColumns.Select((column, i) => $"\"{alias}\".\"{column}\" AS \"c{i}\""));

    private static string Columns(string alias, int count) =>
        string.Join(", ", Enumerable.Range(0, count).Select(i => $"\"{alias}\".\"c{i}\""));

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

    private static TranslatedQuery Translate(DbContext context, Expression tree)
    {
        ShapeKey key = ShapeKey.Capture(tree, TerminalOperator.ToList);
        Assert.True(key.TryMatch(tree, TerminalOperator.ToList, out object?[] values));
        return QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, values),
            context.GetModel(),
            context.GetRowTypes(),
            PostgresSqlDialect.Instance,
            sensitive: false
        );
    }
}
