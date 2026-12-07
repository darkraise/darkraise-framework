using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class JoinGoldenTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Subquery = ": a query reads one set; subqueries arrive with epic 17.";

    private const string OrderCustomer =
        " FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\"";

    private static string CustomerOrders(string kind) =>
        " FROM \"Customer\" AS \"t0\" " + kind + " JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\"";

    private static string PostTags(string kind) =>
        "SELECT \"t0\".\"Title\", \"t2\".\"Label\" FROM \"Post\" AS \"t0\" "
        + kind
        + " JOIN (\"PostTag\" AS \"t1\" INNER JOIN \"Tag\" AS \"t2\""
        + " ON \"t1\".\"TagsId\" = \"t2\".\"Id\") ON \"t0\".\"Id\" = \"t1\".\"PostsId\"";

    public static TheoryData<string> Rows => [.. RowCases.Keys];

    private static readonly Dictionary<string, Row> RowCases = BuildRows();

    [Theory]
    [MemberData(nameof(Rows))]
    public void Table_rows(string name)
    {
        Row row = RowCases[name];
        using Rel.ShopContext shop = Shop();
        using Rel.BlogContext blog = Blog();

        (string sql, IReadOnlyList<object?> values) = row.Query(shop, blog);

        Assert.Equal(row.Sql, sql);
        Assert.Equal(row.Values, values);
    }

    [Fact]
    public void Composite_key_equality()
    {
        using Rel.TreeContext tree = new(new DbContextOptionsBuilder<Rel.TreeContext>().UsePostgres(Offline).Options);

        AssertGolden(
            tree,
            tree.Set<Rel.Folder>()
                .Join(
                    tree.Set<Rel.Folder>(),
                    a => new { P = a.ParentId, a.Id },
                    b => new { P = b.ParentId, b.Id },
                    (a, b) => b.Id
                ),
            "SELECT \"t1\".\"Id\" FROM \"Folder\" AS \"t0\" INNER JOIN \"Folder\" AS \"t1\""
                + " ON (\"t0\".\"ParentId\" = \"t1\".\"ParentId\" OR \"t0\".\"ParentId\" IS NULL AND \"t1\".\"ParentId\" IS NULL)"
                + " AND \"t0\".\"Id\" = \"t1\".\"Id\""
        );
        AssertGolden(
            tree,
            tree.Set<Rel.Folder>().Join(tree.Set<Rel.Folder>(), a => a.ParentId, b => (int?)b.Id, (a, b) => b.Id),
            "SELECT \"t1\".\"Id\" FROM \"Folder\" AS \"t0\" INNER JOIN \"Folder\" AS \"t1\" ON \"t0\".\"ParentId\" = \"t1\".\"Id\""
        );
    }

    [Fact]
    public void Operators_after_a_join()
    {
        using Rel.ShopContext shop = Shop();
        string name = "Ann";
        var pairs = shop.Set<Rel.Order>().Join(shop.Set<Rel.Customer>(), o => o.CustomerId, c => c.Id, (o, c) => new { o, c });

        AssertGolden(
            shop,
            pairs.Where(x => x.c.Name == name).OrderBy(x => x.o.Total).Select(x => new { x.o.Id, x.c.Name }).Skip(1).Take(2),
            "SELECT \"t0\".\"Id\", \"t1\".\"Name\""
                + OrderCustomer
                + " WHERE \"t1\".\"Name\" = $1 ORDER BY \"t0\".\"Total\""
                + " LIMIT $2 OFFSET $3",
            "Ann",
            2L,
            1L
        );
        AssertGolden(shop, pairs.Select(x => x.c.Name).Distinct(), "SELECT DISTINCT \"t1\".\"Name\"" + OrderCustomer);
        AssertCount(shop, pairs.Where(x => x.o.Total > 0), "SELECT COUNT(*)" + OrderCustomer + " WHERE \"t0\".\"Total\" > $1");

        // A join after paging reads the paged rows as a derived table.
        AssertGolden(
            shop,
            shop.Set<Rel.Order>()
                .OrderBy(o => o.Id)
                .Take(5)
                .Join(shop.Set<Rel.Customer>(), o => o.CustomerId, c => c.Id, (o, c) => c.Name),
            "SELECT \"t2\".\"Name\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"CustomerId\" AS \"c1\", \"t0\".\"PlacedOn\" AS \"c2\","
                + " \"t0\".\"Total\" AS \"c3\" FROM \"Order\" AS \"t0\" ORDER BY \"t0\".\"Id\" LIMIT $1) AS \"t1\""
                + " INNER JOIN \"Customer\" AS \"t2\" ON \"t1\".\"c1\" = \"t2\".\"Id\" ORDER BY \"t1\".\"c0\"",
            5L
        );

        // An inner composed with Where only stays a table; any other operator makes it a derived table.
        AssertGolden(
            shop,
            shop.Set<Rel.Order>()
                .Join(shop.Set<Rel.Customer>().Where(c => c.Name == name), o => o.CustomerId, c => c.Id, (o, c) => o.Id),
            "SELECT \"t0\".\"Id\"" + OrderCustomer + " AND \"t1\".\"Name\" = $1",
            "Ann"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Order>()
                .Join(
                    shop.Set<Rel.Customer>().Select(c => new { c.Id, c.Name }).Distinct(),
                    o => o.CustomerId,
                    c => c.Id,
                    (o, c) => c.Name
                ),
            "SELECT \"t2\".\"c1\" FROM \"Order\" AS \"t0\" INNER JOIN (SELECT DISTINCT \"t1\".\"Id\" AS \"c0\", \"t1\".\"Name\" AS \"c1\""
                + " FROM \"Customer\" AS \"t1\") AS \"t2\" ON \"t0\".\"CustomerId\" = \"t2\".\"c0\""
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Order>()
                .Join(shop.Set<Rel.Customer>().OrderBy(c => c.Name).Take(3), o => o.CustomerId, c => c.Id, (o, c) => c.Name),
            "SELECT \"t2\".\"c1\" FROM \"Order\" AS \"t0\" INNER JOIN (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"Name\" AS \"c1\""
                + " FROM \"Customer\" AS \"t1\" ORDER BY \"t1\".\"Name\" LIMIT $1) AS \"t2\" ON \"t0\".\"CustomerId\" = \"t2\".\"c0\"",
            3L
        );
    }

    [Fact]
    public void Joined_entities_are_shaped_one_by_one()
    {
        using Rel.ShopContext shop = Shop();
        var rows = shop.Set<Rel.Customer>()
            .GroupJoin(shop.Set<Rel.Order>(), c => c.Id, o => o.CustomerId, (c, g) => new { c, g })
            .SelectMany(x => x.g.DefaultIfEmpty(), (x, o) => new { x.c, o });

        AssertGolden(
            shop,
            rows,
            "SELECT \"t0\".\"Id\", \"t0\".\"Name\", \"t1\".\"Id\", \"t1\".\"CustomerId\", \"t1\".\"PlacedOn\", \"t1\".\"Total\""
                + CustomerOrders("LEFT")
        );
        var shaped = Shape(
            shop,
            rows,
            ["Id", "Name", "Id", "CustomerId", "PlacedOn", "Total"],
            [
                [1, "Ann", 10, 1, DateTimeOffset.UnixEpoch, 5m],
                [2, "Bo", null, null, null, null],
            ]
        );
        Assert.Equal("Ann", shaped[0].c.Name);
        Assert.Equal(10, shaped[0].o!.Id);
        Assert.Equal("Bo", shaped[1].c.Name);
        Assert.Null(shaped[1].o);
    }

    [Fact]
    public async Task Captured_sets()
    {
        using Rel.ShopContext shop = Shop();
        using Rel.ShopContext other = Shop();
        DbSet<Rel.Order> orders = shop.Set<Rel.Order>();
        DbSet<Rel.Order> foreign = other.Set<Rel.Order>();

        AssertGolden(
            shop,
            shop.Set<Rel.Customer>().SelectMany(c => orders.Where(o => o.CustomerId == c.Id), (c, o) => o.Id),
            "SELECT \"t1\".\"Id\" FROM \"Customer\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\" ON \"t1\".\"CustomerId\" = \"t0\".\"Id\""
        );

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Set<Rel.Customer>().SelectMany(c => foreign.Where(o => o.CustomerId == c.Id)).ToListAsync()
        );
        Assert.Equal(
            "The query reads a DbSet<Order> of another context instance; a query reads only the sets of the context that runs it.",
            error.Message
        );

        // A Join or GroupJoin whose inner set is another context's reads that set's root directly, not through a slot.
        InvalidOperationException joined = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Set<Rel.Customer>().Join(foreign, c => c.Id, o => o.CustomerId, (c, o) => o.Id).ToListAsync()
        );
        Assert.Equal(error.Message, joined.Message);
        InvalidOperationException grouped = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Set<Rel.Customer>()
                .GroupJoin(foreign, c => c.Id, o => o.CustomerId, (c, g) => new { c, g })
                .SelectMany(x => x.g.DefaultIfEmpty(), (x, o) => x.c.Id)
                .ToListAsync()
        );
        Assert.Equal(error.Message, grouped.Message);

        IQueryable<Rel.Order> composed = orders.Where(o => o.Total > 0);
        IQueryable<Rel.Order> typed = orders;
        await Refused(shop.Set<Rel.Customer>().SelectMany(c => composed), "composed" + Subquery);
        await Refused(shop.Set<Rel.Customer>().SelectMany(c => typed.Where(o => o.CustomerId == c.Id)), "typed" + Subquery);
        await Refused(shop.Set<Rel.Customer>().Where(c => orders.Any(o => o.CustomerId == c.Id)), "orders" + Subquery);

        // The set's type is structure: two captured sets of different types never share a shape or a text.
        DbSet<Rel.Passport> passports = shop.Set<Rel.Passport>();
        IQueryable<int> first = shop.Set<Rel.Customer>().SelectMany(c => orders, (c, x) => c.Id);
        IQueryable<int> second = shop.Set<Rel.Customer>().SelectMany(c => passports, (c, x) => c.Id);
        ShapeKey key = ShapeKey.Capture(first.Expression, TerminalOperator.ToList);
        Assert.False(key.TryMatch(second.Expression, TerminalOperator.ToList, out _));
        Assert.Equal(
            "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" CROSS JOIN \"Order\" AS \"t1\"",
            Translate(shop, first).Sql
        );
        Assert.Equal(
            "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" CROSS JOIN \"Passport\" AS \"t1\"",
            Translate(shop, second).Sql
        );
    }

    [Fact]
    public async Task Refusals()
    {
        using Rel.ShopContext shop = Shop();
        const string alone = ": GroupJoin translates only when the next operator is a SelectMany over its groups.";
        const string paging = ": the inner sequence of a SelectMany cannot order, skip or take.";

        var grouped = shop.Set<Rel.Customer>()
            .GroupJoin(shop.Set<Rel.Order>(), c => c.Id, o => o.CustomerId, (c, g) => new { c, g });
        const string printed = "Customer.GroupJoin(Order, c => c.Id, o => o.CustomerId, (c, g) => new { c = c, g = g })";
        await Refused(grouped, printed + alone);
        await Refused(grouped.Where(x => x.c.Id > 0), printed + alone);
        await Refused(grouped.SelectMany(x => x.c.Orders), printed + alone);

        await Refused(shop.Set<Rel.Customer>().SelectMany(c => c.Orders.Take(1)), "c.Orders.Take(<Int32>)" + paging);
        await Refused(
            shop.Set<Rel.Customer>().SelectMany(c => c.Orders.OrderBy(o => o.Id)),
            "c.Orders.OrderBy(o => o.Id)" + paging
        );
        await Refused(
            shop.Set<Rel.Customer>().SelectMany(c => shop.Set<Rel.Order>().Skip(2)),
            "shop.Set().Skip(<Int32>)" + paging
        );
        await Refused(
            shop.Set<Rel.Customer>().SelectMany(c => c.Orders.Select(o => o.Lines)),
            "c.Orders.Select(o => o.Lines): a SelectMany over a navigation composes only Where and DefaultIfEmpty."
        );
    }

    private static Dictionary<string, Row> BuildRows()
    {
        decimal total = 5m;
        return new()
        {
            ["join"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Order>()
                            .Join(s.Set<Rel.Customer>(), o => o.CustomerId, c => c.Id, (o, c) => new { o.Id, c.Name })
                    ),
                "SELECT \"t0\".\"Id\", \"t1\".\"Name\"" + OrderCustomer
            ),
            ["join-composite"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Order>()
                            .Join(
                                s.Set<Rel.Line>(),
                                o => new { A = o.Id, B = o.CustomerId },
                                l => new { A = l.OrderId, B = l.LineNo },
                                (o, l) => l.Item
                            )
                    ),
                "SELECT \"t1\".\"Item\" FROM \"Order\" AS \"t0\" INNER JOIN \"Line\" AS \"t1\""
                    + " ON \"t0\".\"Id\" = \"t1\".\"OrderId\" AND \"t0\".\"CustomerId\" = \"t1\".\"LineNo\""
            ),
            ["group-join"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>()
                            .GroupJoin(s.Set<Rel.Order>(), c => c.Id, o => o.CustomerId, (c, g) => new { c, g })
                            .SelectMany(x => x.g.DefaultIfEmpty(), (x, o) => new { x.c.Name, o!.Id })
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\"" + CustomerOrders("LEFT")
            ),
            ["group-join-inner"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>()
                            .GroupJoin(s.Set<Rel.Order>(), c => c.Id, o => o.CustomerId, (c, g) => new { c, g })
                            .SelectMany(x => x.g, (x, o) => new { x.c.Name, o.Id })
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\"" + CustomerOrders("INNER")
            ),
            ["navigation"] = new(
                (s, _) => Translate(s, s.Set<Rel.Customer>().SelectMany(c => c.Orders, (c, o) => new { c.Name, o.Id })),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\"" + CustomerOrders("INNER")
            ),
            ["navigation-element"] = new(
                (s, _) => Translate(s, s.Set<Rel.Customer>().SelectMany(c => c.Orders).Select(o => o.Id)),
                "SELECT \"t1\".\"Id\"" + CustomerOrders("INNER")
            ),
            ["navigation-left"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>().SelectMany(c => c.Orders.DefaultIfEmpty(), (c, o) => new { c.Name, o!.Id })
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\"" + CustomerOrders("LEFT")
            ),
            ["skip-navigation"] = new(
                (_, b) => Translate(b, b.Set<Rel.Post>().SelectMany(p => p.Tags, (p, t) => new { p.Title, t.Label })),
                PostTags("INNER")
            ),
            ["skip-navigation-left"] = new(
                (_, b) =>
                    Translate(b, b.Set<Rel.Post>().SelectMany(p => p.Tags.DefaultIfEmpty(), (p, t) => new { p.Title, t!.Label })),
                PostTags("LEFT")
            ),
            ["navigation-where"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>()
                            .SelectMany(c => c.Orders.Where(o => o.Total > total), (c, o) => new { c.Name, o.Id })
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\"" + CustomerOrders("INNER") + " AND \"t1\".\"Total\" > $1",
                5m
            ),
            ["navigation-where-left"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>()
                            .SelectMany(
                                c => c.Orders.Where(o => o.Total > total).DefaultIfEmpty(),
                                (c, o) => new { c.Name, o!.Id }
                            )
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\"" + CustomerOrders("LEFT") + " AND \"t1\".\"Total\" > $1",
                5m
            ),
            ["correlated"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>()
                            .SelectMany(c => s.Set<Rel.Order>().Where(o => o.CustomerId == c.Id), (c, o) => new { c.Name, o.Id })
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\" FROM \"Customer\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\""
                    + " ON \"t1\".\"CustomerId\" = \"t0\".\"Id\""
            ),
            ["correlated-left"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>()
                            .SelectMany(
                                c => s.Set<Rel.Order>().Where(o => o.CustomerId == c.Id).DefaultIfEmpty(),
                                (c, o) => new { c.Name, o!.Id }
                            )
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Order\" AS \"t1\""
                    + " ON \"t1\".\"CustomerId\" = \"t0\".\"Id\""
            ),
            ["cross"] = new(
                (s, _) => Translate(s, s.Set<Rel.Customer>().SelectMany(c => s.Set<Rel.Order>(), (c, o) => new { c.Name, o.Id })),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\" FROM \"Customer\" AS \"t0\" CROSS JOIN \"Order\" AS \"t1\""
            ),
            ["cross-left"] = new(
                (s, _) =>
                    Translate(
                        s,
                        s.Set<Rel.Customer>()
                            .SelectMany(c => s.Set<Rel.Order>().DefaultIfEmpty(), (c, o) => new { c.Name, o!.Id })
                    ),
                "SELECT \"t0\".\"Name\", \"t1\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Order\" AS \"t1\" ON TRUE"
            ),
        };
    }

    private static async Task Refused<T>(IQueryable<T> query, string message)
    {
        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => query.ToListAsync());
        Assert.Equal(message, error.Message);
    }

    private static Rel.ShopContext Shop() => new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);

    private static Rel.BlogContext Blog() => new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);

    private static (string Sql, IReadOnlyList<object?> Values) Translate<T>(DbContext context, IQueryable<T> query) =>
        context.QueryProvider.TranslateForTest(query.Expression, TerminalOperator.ToList);

    private static void AssertGolden<T>(DbContext context, IQueryable<T> query, string sql, params object?[] values)
    {
        (string generated, IReadOnlyList<object?> written) = Translate(context, query);
        Assert.Equal(sql, generated);
        Assert.Equal(values, written);
    }

    private static void AssertCount<T>(DbContext context, IQueryable<T> query, string sql)
    {
        (string generated, _) = context.QueryProvider.TranslateForTest(query.Expression, TerminalOperator.Count);
        Assert.Equal(sql, generated);
    }

    private static T[] Shape<T>(DbContext context, IQueryable<T> query, string[] names, object?[][] rows)
    {
        ShapeKey key = ShapeKey.Capture(query.Expression, TerminalOperator.ToList);
        Assert.True(key.TryMatch(query.Expression, TerminalOperator.ToList, out object?[] values));
        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, values),
            context.GetModel(),
            context.GetRowTypes(),
            context.Options.Provider!.Dialect,
            sensitive: false
        );
        QueryShaper<T> shaper = ShaperFactory.Create<T>(translated.Projection);
        var reader = new TestRowReader(names, rows);
        var shaping = new ShapingContext(new StateManager(), Tracking: false, Sensitive: false);
        List<T> shaped = [];
        while (reader.ReadAsync().AsTask().GetAwaiter().GetResult())
            shaped.Add(shaper.Shape(reader, shaping));
        return [.. shaped];
    }

    private sealed record Row(
        Func<Rel.ShopContext, Rel.BlogContext, (string, IReadOnlyList<object?>)> Query,
        string Sql,
        params object?[] Values
    );
}
