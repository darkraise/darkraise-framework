using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Tests.Data.Query;

public sealed class EntityEqualityGoldenTests
{
    private const string Orders = "SELECT \"t0\".\"Id\" FROM \"Order\" AS \"t0\"";

    private const string Customers = "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\"";

    [Fact]
    public void Compared_with_a_value()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        var customer = new Led.Customer { Id = 7, Name = "Ada" };

        Writes(
            (Orders + " WHERE \"t0\".\"CustomerId\" = $1", [7]),
            Statement(ledger, ledger.Orders.Where(o => o.Customer == customer).Select(o => o.Id))
        );
        Writes(
            (Orders + " WHERE \"t0\".\"CustomerId\" <> $1 OR \"t0\".\"CustomerId\" IS NULL", [7]),
            Statement(ledger, ledger.Orders.Where(o => o.Customer != customer).Select(o => o.Id))
        );
        Writes(
            (Orders + " WHERE \"t0\".\"CustomerId\" = $1", [7]),
            Statement(ledger, ledger.Orders.Where(o => o.Customer!.Equals(customer)).Select(o => o.Id))
        );
        Writes(
            (Customers + " WHERE \"t0\".\"Id\" = $1", [7]),
            Statement(ledger, ledger.Customers.Where(c => c == customer).Select(c => c.Id))
        );

        Led.Customer? nobody = null;
        Writes(
            (Orders + " WHERE \"t0\".\"CustomerId\" IS NULL", []),
            Statement(ledger, ledger.Orders.Where(o => o.Customer == nobody).Select(o => o.Id))
        );

        TranslatedQuery translated = Translate(ledger, ledger.Orders.Where(o => o.Customer == customer).Expression);
        Assert.Equal(1, Assert.Single(translated.Parameters).Key.Part);

        // The entity type is known from the column side; the value's runtime type is checked before any I/O, and the
        // message names no key value.
        object other = new Led.Order { Id = 4711 };
        InvalidOperationException mismatch = Assert.Throws<InvalidOperationException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Customer, List<Led.Customer>>(
                ledger.Customers.Where(c => (object)c == other).Expression,
                TerminalOperator.ToList,
                out _
            )
        );
        Assert.DoesNotContain("4711", mismatch.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compared_with_an_entity()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();

        Writes(
            (
                Orders
                    + " WHERE \"t0\".\"CustomerId\" = \"t0\".\"BackupId\" OR \"t0\".\"CustomerId\" IS NULL AND \"t0\".\"BackupId\" IS NULL",
                []
            ),
            Statement(ledger, ledger.Orders.Where(o => o.Customer == o.Backup).Select(o => o.Id))
        );
        (string different, _) = Statement(ledger, ledger.Orders.Where(o => o.Customer != o.Backup).Select(o => o.Id));
        Assert.DoesNotContain("JOIN", different, StringComparison.Ordinal);
        Assert.Equal(
            Orders
                + " WHERE (\"t0\".\"CustomerId\" <> \"t0\".\"BackupId\" OR \"t0\".\"CustomerId\" IS NULL OR \"t0\".\"BackupId\" IS NULL) AND NOT (\"t0\".\"CustomerId\" IS NULL AND \"t0\".\"BackupId\" IS NULL)",
            different
        );
    }

    [Fact]
    public void Contains_an_entity()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        var order = new Led.Order { Id = 9 };
        decimal t = 100m;

        Writes(
            (
                Customers
                    + " WHERE EXISTS (SELECT 1 FROM \"Order\" AS \"t1\" WHERE \"t1\".\"CustomerId\" = \"t0\".\"Id\" AND \"t1\".\"Id\" = $1)",
                [9]
            ),
            Statement(ledger, ledger.Customers.Where(c => c.Orders.Contains(order)).Select(c => c.Id))
        );
        Writes(
            (
                Customers
                    + " WHERE EXISTS (SELECT 1 FROM \"Order\" AS \"t1\" WHERE \"t1\".\"Total\" > $1 AND \"t1\".\"Id\" = $2)",
                [100m, 9]
            ),
            Statement(
                ledger,
                ledger.Customers.Where(c => ledger.Orders.Where(o => o.Total > t).Contains(order)).Select(c => c.Id)
            )
        );
    }

    [Fact]
    public void Refusals()
    {
        using Led.LedgerContext ledger = LedgerOf<EntityEqualityGoldenTests>.Offline();
        var line = new Led.Line { Id = 3 };
        var view = new Led.OrderView { Id = 3 };
        List<Led.Customer> list = [new Led.Customer { Id = 7 }];
        IReadOnlyList<int> shapes = [.. ledger.GetQueries().TextsPerShape()];

        Assert.EndsWith(
            ": operands of different entity types are never equal; compare entities of one type.",
            Refused(ledger, ledger.Lines.Where(l => (object)l.Order == (object)l.Order.Customer!)).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ": operands of different entity types are never equal; compare entities of one type.",
            Refused(ledger, ledger.Orders.Where(o => (object)o.Customer! == (object)line)).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ": the entity type OrderView has no key, so its entities cannot be compared.",
            Refused(ledger, ledger.OrderViews.Where(v => v == view)).Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            "o.Customer: an entity cannot be used as a value.",
            Refused(ledger, ledger.Orders.Where(o => list.Contains(o.Customer!))).Message
        );
        Assert.Equal(
            "o.Customer: an entity cannot be used as a value.",
            Refused(ledger, ledger.Orders.OrderBy(o => o.Customer)).Message
        );
        Assert.Equal(
            "o.Customer: an entity cannot be used as a value.",
            Refused(ledger, ledger.Orders.Join(ledger.Customers, o => o.Customer, c => c, (o, c) => o.Id)).Message
        );

        object held = line;
        Assert.Throws<InvalidOperationException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Order, List<Led.Order>>(
                ledger.Orders.Where(o => (object)o.Customer! == held).Expression,
                TerminalOperator.ToList,
                out _
            )
        );

        Assert.Equal(shapes, ledger.GetQueries().TextsPerShape());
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
