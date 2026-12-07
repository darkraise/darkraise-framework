using Darkraise.Data;
using Darkraise.Data.Query;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class IncludeGoldenTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Customer = "\"t0\".\"Id\", \"t0\".\"Name\"";

    private const string Graph =
        ", \"t1\".\"Id\", \"t1\".\"CustomerId\", \"t1\".\"PlacedOn\", \"t1\".\"Total\", \"t2\".\"OrderId\", \"t2\".\"LineNo\","
        + " \"t2\".\"Item\", \"t3\".\"CustomerId\", \"t3\".\"Bio\" FROM \"Customer\" AS \"t0\""
        + " LEFT JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\""
        + " LEFT JOIN \"Line\" AS \"t2\" ON \"t1\".\"Id\" = \"t2\".\"OrderId\""
        + " LEFT JOIN \"Profile\" AS \"t3\" ON \"t0\".\"Id\" = \"t3\".\"CustomerId\"";

    // The root wrapped as t1, its orders t2.
    private const string WrappedOrders =
        "SELECT \"t1\".\"c0\", \"t1\".\"c1\", \"t2\".\"Id\", \"t2\".\"CustomerId\", \"t2\".\"PlacedOn\", \"t2\".\"Total\" FROM ";

    private const string OrdersOfWrapped = " AS \"t1\" LEFT JOIN \"Order\" AS \"t2\" ON \"t1\".\"c0\" = \"t2\".\"CustomerId\"";

    [Fact]
    public void One_statement()
    {
        using Rel.ShopContext shop = Shop();
        using Rel.BlogContext blog = Blog();
        IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();

        AssertGolden(
            shop,
            customers.Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Profile),
            TerminalOperator.ToList,
            "SELECT " + Customer + Graph + " ORDER BY \"t0\".\"Id\", \"t1\".\"Id\", \"t2\".\"OrderId\", \"t2\".\"LineNo\""
        );
        AssertGolden(
            shop,
            customers.Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Profile).OrderBy(c => c.Name),
            TerminalOperator.ToList,
            "SELECT "
                + Customer
                + Graph
                + " ORDER BY \"t0\".\"Name\", \"t0\".\"Id\", \"t1\".\"Id\", \"t2\".\"OrderId\", \"t2\".\"LineNo\""
        );

        // A reference include adds the navigation-access join and its columns, with no ordering.
        AssertGolden(
            shop,
            shop.Set<Rel.Order>().Include(o => o.Customer).Take(3),
            TerminalOperator.ToList,
            "SELECT \"t0\".\"Id\", \"t0\".\"CustomerId\", \"t0\".\"PlacedOn\", \"t0\".\"Total\", \"t1\".\"Id\", \"t1\".\"Name\""
                + " FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\" LIMIT $1",
            3L
        );

        // A skip navigation reaches its target through the join table, a nested INNER JOIN inside the LEFT JOIN.
        AssertGolden(
            blog,
            blog.Set<Rel.Post>().Include(p => p.Tags),
            TerminalOperator.ToList,
            "SELECT \"t0\".\"Id\", \"t0\".\"Title\", \"t2\".\"Id\", \"t2\".\"Label\", \"t1\".\"PostsId\", \"t1\".\"TagsId\""
                + " FROM \"Post\" AS \"t0\" LEFT JOIN (\"PostTag\" AS \"t1\" INNER JOIN \"Tag\" AS \"t2\" ON \"t1\".\"TagsId\" = \"t2\".\"Id\")"
                + " ON \"t0\".\"Id\" = \"t1\".\"PostsId\" ORDER BY \"t0\".\"Id\", \"t2\".\"Id\""
        );
    }

    [Fact]
    public void A_root_that_pages_is_wrapped_first()
    {
        using Rel.ShopContext shop = Shop();
        IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();

        AssertGolden(
            shop,
            customers.Include(c => c.Orders).OrderBy(c => c.Name).Skip(2).Take(3),
            TerminalOperator.ToList,
            WrappedOrders
                + "(SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t0\" ORDER BY \"t0\".\"Name\""
                + " LIMIT $1 OFFSET $2)"
                + OrdersOfWrapped
                + " ORDER BY \"t1\".\"c1\", \"t1\".\"c0\", \"t2\".\"Id\"",
            3L,
            2L
        );
        AssertGolden(
            shop,
            customers.Include(c => c.Orders).Distinct(),
            TerminalOperator.ToList,
            WrappedOrders
                + "(SELECT DISTINCT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t0\")"
                + OrdersOfWrapped
                + " ORDER BY \"t1\".\"c0\", \"t2\".\"Id\""
        );

        // First and Single limit roots, not rows (R18).
        AssertGolden(
            shop,
            customers.Include(c => c.Orders).OrderBy(c => c.Name),
            TerminalOperator.First,
            WrappedOrders
                + "(SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t0\" ORDER BY \"t0\".\"Name\" LIMIT 1)"
                + OrdersOfWrapped
                + " ORDER BY \"t1\".\"c1\", \"t1\".\"c0\", \"t2\".\"Id\""
        );
        AssertGolden(
            shop,
            customers.Include(c => c.Orders),
            TerminalOperator.SingleOrDefault,
            WrappedOrders
                + "(SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t0\" LIMIT 2)"
                + OrdersOfWrapped
                + " ORDER BY \"t1\".\"c0\", \"t2\".\"Id\""
        );
    }

    [Fact]
    public void Include_follows_the_entity_a_navigation_or_a_SelectMany_reaches()
    {
        using Rel.ShopContext shop = Shop();

        AssertGolden(
            shop,
            shop.Set<Rel.Order>().Select(o => o.Customer).Include(c => c.Profile),
            TerminalOperator.ToList,
            "SELECT \"t1\".\"Id\", \"t1\".\"Name\", \"t2\".\"CustomerId\", \"t2\".\"Bio\" FROM \"Order\" AS \"t0\""
                + " INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " LEFT JOIN \"Profile\" AS \"t2\" ON \"t1\".\"Id\" = \"t2\".\"CustomerId\""
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Customer>().SelectMany(c => c.Orders).Include(o => o.Lines),
            TerminalOperator.ToList,
            "SELECT \"t2\".\"c0\", \"t2\".\"c1\", \"t2\".\"c2\", \"t2\".\"c3\", \"t3\".\"OrderId\", \"t3\".\"LineNo\", \"t3\".\"Item\","
                + " \"t2\".\"c4\" FROM (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"CustomerId\" AS \"c1\", \"t1\".\"PlacedOn\" AS \"c2\","
                + " \"t1\".\"Total\" AS \"c3\", ROW_NUMBER() OVER () AS \"c4\" FROM \"Customer\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\""
                + " ON \"t0\".\"Id\" = \"t1\".\"CustomerId\") AS \"t2\" LEFT JOIN \"Line\" AS \"t3\" ON \"t2\".\"c0\" = \"t3\".\"OrderId\""
                + " ORDER BY \"t2\".\"c4\", \"t2\".\"c0\", \"t3\".\"OrderId\", \"t3\".\"LineNo\""
        );
        // The customer of each order repeats once per order: each occurrence is numbered and groups its own rows.
        AssertGolden(
            shop,
            shop.Set<Rel.Order>().OrderBy(o => o.Id).Select(o => o.Customer).Include(c => c.Orders),
            TerminalOperator.ToList,
            "SELECT \"t2\".\"c0\", \"t2\".\"c1\", \"t3\".\"Id\", \"t3\".\"CustomerId\", \"t3\".\"PlacedOn\", \"t3\".\"Total\","
                + " \"t2\".\"c3\" FROM (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"Name\" AS \"c1\", \"t0\".\"Id\" AS \"c2\","
                + " ROW_NUMBER() OVER (ORDER BY \"t0\".\"Id\") AS \"c3\" FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\""
                + " ON \"t0\".\"CustomerId\" = \"t1\".\"Id\") AS \"t2\" LEFT JOIN \"Order\" AS \"t3\" ON \"t2\".\"c0\" = \"t3\".\"CustomerId\""
                + " ORDER BY \"t2\".\"c2\", \"t2\".\"c3\", \"t2\".\"c0\", \"t3\".\"Id\""
        );
    }

    [Fact]
    public void Filtered()
    {
        using Rel.ShopContext shop = Shop();
        using Rel.BlogContext blog = Blog();
        IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();
        decimal t = 5m;

        // The dependents a filter keeps are a derived table t2 of the orders t1, numbered within each customer.
        AssertGolden(
            shop,
            customers.Include(c => c.Orders.Where(o => o.Total > t).OrderBy(o => o.PlacedOn).Skip(1).Take(2)),
            TerminalOperator.ToList,
            "SELECT "
                + Customer
                + ", \"t2\".\"c0\", \"t2\".\"c1\", \"t2\".\"c2\", \"t2\".\"c3\" FROM \"Customer\" AS \"t0\" LEFT JOIN"
                + " (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"CustomerId\" AS \"c1\", \"t1\".\"PlacedOn\" AS \"c2\","
                + " \"t1\".\"Total\" AS \"c3\", ROW_NUMBER() OVER (PARTITION BY \"t1\".\"CustomerId\""
                + " ORDER BY \"t1\".\"PlacedOn\", \"t1\".\"Id\") AS \"rn\" FROM \"Order\" AS \"t1\" WHERE \"t1\".\"Total\" > $1)"
                + " AS \"t2\" ON \"t0\".\"Id\" = \"t2\".\"c1\" AND \"t2\".\"rn\" > $2 AND \"t2\".\"rn\" <= $2 + $3"
                + " ORDER BY \"t0\".\"Id\", \"t2\".\"c2\", \"t2\".\"c0\"",
            5m,
            1L,
            2L
        );

        // A filter that does not page needs no row number; a descending ordering and a Take alone, then a ThenInclude.
        AssertGolden(
            shop,
            customers.Include(c => c.Orders.Where(o => o.Total > t)),
            TerminalOperator.ToList,
            "SELECT "
                + Customer
                + ", \"t2\".\"c0\", \"t2\".\"c1\", \"t2\".\"c2\", \"t2\".\"c3\" FROM \"Customer\" AS \"t0\" LEFT JOIN"
                + " (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"CustomerId\" AS \"c1\", \"t1\".\"PlacedOn\" AS \"c2\","
                + " \"t1\".\"Total\" AS \"c3\" FROM \"Order\" AS \"t1\" WHERE \"t1\".\"Total\" > $1)"
                + " AS \"t2\" ON \"t0\".\"Id\" = \"t2\".\"c1\" ORDER BY \"t0\".\"Id\", \"t2\".\"c0\"",
            5m
        );
        AssertGolden(
            shop,
            customers
                .Include(c => c.Orders.OrderByDescending(o => o.Total).ThenBy(o => o.PlacedOn).Take(3))
                    .ThenInclude(o => o.Lines),
            TerminalOperator.ToList,
            "SELECT "
                + Customer
                + ", \"t2\".\"c0\", \"t2\".\"c1\", \"t2\".\"c2\", \"t2\".\"c3\", \"t3\".\"OrderId\", \"t3\".\"LineNo\", \"t3\".\"Item\""
                + " FROM \"Customer\" AS \"t0\" LEFT JOIN"
                + " (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"CustomerId\" AS \"c1\", \"t1\".\"PlacedOn\" AS \"c2\","
                + " \"t1\".\"Total\" AS \"c3\", ROW_NUMBER() OVER (PARTITION BY \"t1\".\"CustomerId\""
                + " ORDER BY \"t1\".\"Total\" DESC, \"t1\".\"PlacedOn\", \"t1\".\"Id\") AS \"rn\" FROM \"Order\" AS \"t1\")"
                + " AS \"t2\" ON \"t0\".\"Id\" = \"t2\".\"c1\" AND \"t2\".\"rn\" <= $1"
                + " LEFT JOIN \"Line\" AS \"t3\" ON \"t2\".\"c0\" = \"t3\".\"OrderId\""
                + " ORDER BY \"t0\".\"Id\", \"t2\".\"c3\" DESC, \"t2\".\"c2\", \"t2\".\"c0\", \"t3\".\"OrderId\", \"t3\".\"LineNo\"",
            3L
        );

        // A skip navigation's derived table holds the join table and the target, numbered by the join row's key.
        AssertGolden(
            blog,
            blog.Set<Rel.Post>().Include(p => p.Tags.Where(tag => tag.Label != "x").Skip(1)),
            TerminalOperator.ToList,
            "SELECT \"t0\".\"Id\", \"t0\".\"Title\", \"t3\".\"c0\", \"t3\".\"c1\", \"t3\".\"c2\", \"t3\".\"c3\""
                + " FROM \"Post\" AS \"t0\" LEFT JOIN (SELECT \"t2\".\"Id\" AS \"c0\", \"t2\".\"Label\" AS \"c1\","
                + " \"t1\".\"PostsId\" AS \"c2\", \"t1\".\"TagsId\" AS \"c3\", ROW_NUMBER() OVER (PARTITION BY \"t1\".\"PostsId\""
                + " ORDER BY \"t2\".\"Id\") AS \"rn\" FROM \"PostTag\" AS \"t1\" INNER JOIN \"Tag\" AS \"t2\""
                + " ON \"t1\".\"TagsId\" = \"t2\".\"Id\" WHERE \"t2\".\"Label\" <> $1)"
                + " AS \"t3\" ON \"t0\".\"Id\" = \"t3\".\"c2\" AND \"t3\".\"rn\" > $2 ORDER BY \"t0\".\"Id\", \"t3\".\"c0\"",
            "x",
            1L
        );
    }

    [Fact]
    public async Task A_filter_out_of_order_is_refused()
    {
        using Rel.ShopContext shop = Shop();
        IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();
        const string Order =
            ": a filtered Include composes Where, then OrderBy or OrderByDescending with ThenBy or ThenByDescending, then"
            + " Skip, then Take.";

        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            customers.Include(c => c.Orders.Skip(1).Where(o => o.Total > 1m)).ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.EndsWith(Order, error.Message);
        error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            customers.Include(c => c.Orders.Take(2).Skip(1)).ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.EndsWith(Order, error.Message);
        error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            customers.Include(c => c.Orders.Skip(1).OrderBy(o => o.PlacedOn)).ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.EndsWith(Order, error.Message);
        error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            customers
                .Include(c => c.Orders.Where(o => o.Total > 1m).Take(1).Take(2))
                .ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.EndsWith(Order, error.Message);
    }

    [Fact]
    public async Task A_join_that_drops_an_included_entity_is_refused()
    {
        using Rel.ShopContext shop = Shop();

        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            shop.Set<Rel.Customer>()
                .Include(c => c.Orders)
                .Join(shop.Set<Rel.Order>(), c => c.Id, o => o.CustomerId, (c, o) => o)
                .ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.Equal("Include applies to the entity the query returns; the Join drops Customer.Orders.", error.Message);

        error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            shop.Set<Rel.Customer>()
                .Include(c => c.Profile)
                .SelectMany(c => c.Orders)
                .ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.Equal("Include applies to the entity the query returns; the SelectMany drops Customer.Profile.", error.Message);
    }

    private static Rel.ShopContext Shop() => new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);

    private static Rel.BlogContext Blog() => new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);

    private static void AssertGolden<T>(
        DbContext context,
        IQueryable<T> query,
        TerminalOperator terminal,
        string sql,
        params object?[] values
    )
    {
        (string generated, IReadOnlyList<object?> written) = context.QueryProvider.TranslateForTest(query.Expression, terminal);
        Assert.Equal(sql, generated);
        Assert.Equal(values, written);
    }
}
