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
            "SELECT \"t1\".\"Id\", \"t1\".\"CustomerId\", \"t1\".\"PlacedOn\", \"t1\".\"Total\", \"t2\".\"OrderId\", \"t2\".\"LineNo\","
                + " \"t2\".\"Item\" FROM \"Customer\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\""
                + " LEFT JOIN \"Line\" AS \"t2\" ON \"t1\".\"Id\" = \"t2\".\"OrderId\" ORDER BY \"t1\".\"Id\", \"t2\".\"OrderId\", \"t2\".\"LineNo\""
        );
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
