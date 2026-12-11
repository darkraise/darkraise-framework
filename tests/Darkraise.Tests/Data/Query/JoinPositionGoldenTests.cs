using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class JoinPositionGoldenTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Selected =
        "SELECT \"t2\".\"c0\", \"t2\".\"c1\", \"t2\".\"c2\", \"t2\".\"c3\", \"t2\".\"c4\", \"t2\".\"c5\", \"t2\".\"c6\","
        + " \"t2\".\"c7\", \"t2\".\"c8\", \"t2\".\"c9\", \"t2\".\"c10\", \"t2\".\"c11\" FROM \"Customer\" AS \"t0\" ";

    private const string OrderColumns =
        "SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"At\" AS \"c1\", \"t1\".\"BackupId\" AS \"c2\", \"t1\".\"CustomerId\" AS \"c3\","
        + " \"t1\".\"Day\" AS \"c4\", \"t1\".\"LocalStamp\" AS \"c5\", \"t1\".\"Note\" AS \"c6\", \"t1\".\"PlacedOn\" AS \"c7\","
        + " \"t1\".\"Reference\" AS \"c8\", \"t1\".\"Stamped\" AS \"c9\", \"t1\".\"Status\" AS \"c10\", \"t1\".\"Total\" AS \"c11\"";

    // The orders numbered within their customer by the orderings, then the key, joined on the customer's key.
    private static string Numbered(string join, string orderings, string where, string range) =>
        Selected
        + join
        + " ("
        + OrderColumns
        + ", ROW_NUMBER() OVER (PARTITION BY \"t1\".\"CustomerId\" ORDER BY "
        + orderings
        + ", \"t1\".\"Id\") AS \"rn\" FROM \"Order\" AS \"t1\""
        + where
        + ") AS \"t2\" ON \"t0\".\"Id\" = \"t2\".\"c3\" AND "
        + range;

    [Fact]
    public void Paged_SelectMany_inner()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int n = 2;
        int s = 1;
        decimal t = 100m;
        const string latest = "\"t1\".\"PlacedOn\" DESC";

        Writes(
            (Numbered("INNER JOIN", latest, "", "\"t2\".\"rn\" <= $1"), [2L]),
            Statement(ledger, ledger.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(n)))
        );
        Writes(
            (Numbered("INNER JOIN", latest, "", "\"t2\".\"rn\" > $1 AND \"t2\".\"rn\" <= $1 + $2"), [1L, 2L]),
            Statement(ledger, ledger.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Skip(s).Take(n)))
        );
        Writes(
            (Numbered("LEFT JOIN", latest, "", "\"t2\".\"rn\" <= $1"), [2L]),
            Statement(
                ledger,
                ledger.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(n).DefaultIfEmpty())
            )
        );
        Writes(
            (Numbered("INNER JOIN", "\"t1\".\"Id\"", " WHERE \"t1\".\"Total\" > $1", "\"t2\".\"rn\" <= $2"), [100m, 2L]),
            Statement(ledger, ledger.Customers.SelectMany(c => c.Orders.Where(o => o.Total > t).OrderBy(o => o.Id).Take(n)))
        );
        Writes(
            (
                Selected + "CROSS JOIN (" + OrderColumns + " FROM \"Order\" AS \"t1\" ORDER BY \"t1\".\"Id\" LIMIT $1) AS \"t2\"",
                [2L]
            ),
            Statement(ledger, ledger.Customers.SelectMany(c => ledger.Orders.OrderBy(o => o.Id).Take(n)))
        );

        using var blog = new Rel.BlogContext(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        Writes(
            (
                "SELECT \"t3\".\"c0\", \"t3\".\"c1\" FROM \"Post\" AS \"t0\" INNER JOIN (SELECT \"t2\".\"Id\" AS \"c0\","
                    + " \"t2\".\"Label\" AS \"c1\", \"t1\".\"PostsId\" AS \"c2\", \"t1\".\"TagsId\" AS \"c3\","
                    + " ROW_NUMBER() OVER (PARTITION BY \"t1\".\"PostsId\" ORDER BY \"t2\".\"Label\", \"t2\".\"Id\") AS \"rn\""
                    + " FROM \"PostTag\" AS \"t1\" INNER JOIN \"Tag\" AS \"t2\" ON \"t1\".\"TagsId\" = \"t2\".\"Id\") AS \"t3\""
                    + " ON \"t0\".\"Id\" = \"t3\".\"c2\" AND \"t3\".\"rn\" <= $1",
                [2L]
            ),
            Statement(blog, blog.Set<Rel.Post>().SelectMany(p => p.Tags.OrderBy(tag => tag.Label).Take(n)))
        );
    }

    [Fact]
    public void Inner_refusals()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        const string lateral = ": a paged sequence that reads the outer row needs LATERAL, which this module does not write.";

        Assert.EndsWith(
            ": order the result after the SelectMany.",
            Refused(ledger, ledger.Customers.SelectMany(c => c.Orders.OrderBy(o => o.PlacedOn))).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            lateral,
            Refused(ledger, ledger.Customers.SelectMany(c => ledger.Orders.Where(o => o.CustomerId == c.Id).Take(2))).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            lateral,
            Refused(ledger, ledger.Customers.SelectMany(c => c.Orders.Where(o => o.Total > c.MinTotal).Take(3))).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ": a paged sequence composes only Where, then OrderBy or OrderByDescending with ThenBy or ThenByDescending, then"
                + " Skip, then Take, then one Select.",
            Refused(ledger, ledger.Customers.SelectMany(c => c.Orders.Take(2).Where(o => o.Total > 1m))).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ": a paged SelectMany inner selects its element in the SelectMany's result selector.",
            Refused(ledger, ledger.Customers.SelectMany(c => c.Orders.OrderBy(o => o.Id).Take(2).Select(o => o.Total))).Message,
            StringComparison.Ordinal
        );
    }

    // A tuple compares its object?[] by reference, so the text and the values are asserted apart.
    private static void Writes((string Sql, object?[] Values) expected, (string Sql, object?[] Values) actual)
    {
        Assert.Equal(expected.Sql, actual.Sql);
        Assert.Equal(expected.Values, actual.Values);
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
}
