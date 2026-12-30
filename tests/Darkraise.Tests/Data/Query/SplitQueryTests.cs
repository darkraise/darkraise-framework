using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class SplitQueryTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Orders = "\"t1\".\"Id\", \"t1\".\"CustomerId\", \"t1\".\"PlacedOn\", \"t1\".\"Total\"";

    private const string OrdersOfCustomers =
        " FROM \"Customer\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\"";

    private static readonly DateTimeOffset On = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    // The single query's rows: Customer (Id, Name), Order (Id, CustomerId, PlacedOn, Total), Line (OrderId, LineNo, Item),
    // Profile (CustomerId, Bio).
    private static readonly object?[][] SingleRows =
    [
        [1, "Ann", 10, 1, On, 5m, 10, 1, "pen", 1, "bio"],
        [1, "Ann", 10, 1, On, 5m, 10, 2, "ink", 1, "bio"],
        [1, "Ann", 11, 1, On, 7m, null, null, null, 1, "bio"],
        [2, "Bob", null, null, null, null, null, null, null, null, null],
        [3, "Cy", 12, 3, On, 1m, 12, 1, "cap", null, null],
    ];

    // The same graph split: the customers with their profiles, then each order behind its customer's key, then each line
    // behind its order's key.
    private static readonly object?[][] RootRows =
    [
        [1, "Ann", 1, "bio"],
        [2, "Bob", null, null],
        [3, "Cy", null, null],
    ];

    private static readonly object?[][] OrderRows =
    [
        [1, 10, 1, On, 5m],
        [1, 11, 1, On, 7m],
        [3, 12, 3, On, 1m],
    ];

    private static readonly object?[][] LineRows =
    [
        [10, 10, 1, "pen"],
        [10, 10, 2, "ink"],
        [12, 12, 1, "cap"],
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Statements()
    {
        using Rel.ShopContext shop = Shop(split: false);
        using Rel.BlogContext blog = Blog();
        IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();

        // The first statement holds the references; each collection repeats the root's source behind an INNER JOIN, its
        // owner's key first, ordered by the root's key, then each key down to the collection's own.
        AssertStatements(
            shop,
            Graph(shop).AsSplitQuery(),
            TerminalOperator.ToList,
            (
                "SELECT \"t0\".\"Id\", \"t0\".\"Name\", \"t1\".\"CustomerId\", \"t1\".\"Bio\" FROM \"Customer\" AS \"t0\""
                    + " LEFT JOIN \"Profile\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\" ORDER BY \"t0\".\"Id\"",
                []
            ),
            ("SELECT \"t0\".\"Id\", " + Orders + OrdersOfCustomers + " ORDER BY \"t0\".\"Id\", \"t1\".\"Id\"", []),
            (
                "SELECT \"t1\".\"Id\", \"t2\".\"OrderId\", \"t2\".\"LineNo\", \"t2\".\"Item\""
                    + OrdersOfCustomers
                    + " INNER JOIN \"Line\" AS \"t2\" ON \"t1\".\"Id\" = \"t2\".\"OrderId\""
                    + " ORDER BY \"t0\".\"Id\", \"t1\".\"Id\", \"t2\".\"OrderId\", \"t2\".\"LineNo\"",
                []
            )
        );

        // A root that filters, orders and pages: each collection statement repeats its predicate and page in a derived
        // table, ordered as the root is, then by its key.
        AssertStatements(
            shop,
            customers.Include(c => c.Orders).Where(c => c.Name != "x").OrderBy(c => c.Name).Skip(2).Take(3).AsSplitQuery(),
            TerminalOperator.ToList,
            (
                "SELECT \"t0\".\"Id\", \"t0\".\"Name\" FROM \"Customer\" AS \"t0\" WHERE \"t0\".\"Name\" <> $1"
                    + " ORDER BY \"t0\".\"Name\", \"t0\".\"Id\" LIMIT $2 OFFSET $3",
                ["x", 3L, 2L]
            ),
            (
                "SELECT \"t1\".\"c0\", \"t2\".\"Id\", \"t2\".\"CustomerId\", \"t2\".\"PlacedOn\", \"t2\".\"Total\" FROM"
                    + " (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t0\""
                    + " WHERE \"t0\".\"Name\" <> $1 ORDER BY \"t0\".\"Name\", \"t0\".\"Id\" LIMIT $2 OFFSET $3) AS \"t1\""
                    + " INNER JOIN \"Order\" AS \"t2\" ON \"t1\".\"c0\" = \"t2\".\"CustomerId\""
                    + " ORDER BY \"t1\".\"c1\", \"t1\".\"c0\", \"t2\".\"Id\"",
                ["x", 3L, 2L]
            )
        );

        // A skip navigation joins the join table, then its target.
        AssertStatements(
            blog,
            blog.Set<Rel.Post>().Include(p => p.Tags).AsSplitQuery(),
            TerminalOperator.ToList,
            ("SELECT \"t0\".\"Id\", \"t0\".\"Title\" FROM \"Post\" AS \"t0\" ORDER BY \"t0\".\"Id\"", []),
            (
                "SELECT \"t0\".\"Id\", \"t2\".\"Id\", \"t2\".\"Label\", \"t1\".\"PostsId\", \"t1\".\"TagsId\""
                    + " FROM \"Post\" AS \"t0\" INNER JOIN (\"PostTag\" AS \"t1\" INNER JOIN \"Tag\" AS \"t2\""
                    + " ON \"t1\".\"TagsId\" = \"t2\".\"Id\") ON \"t0\".\"Id\" = \"t1\".\"PostsId\""
                    + " ORDER BY \"t0\".\"Id\", \"t2\".\"Id\"",
                []
            )
        );

        // Without a collection include there is one statement, the single query's.
        IQueryable<Rel.Order> withCustomer = shop.Set<Rel.Order>().Include(o => o.Customer);
        AssertStatements(
            shop,
            withCustomer.AsSplitQuery(),
            TerminalOperator.ToList,
            shop.QueryProvider.TranslateForTest(withCustomer.Expression, TerminalOperator.ToList)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Raw_root_is_a_derived_table(bool byOption)
    {
        using Rel.ShopContext shop = Shop(split: byOption);
        IQueryable<Rel.Order> raw = shop.Set<Rel.Order>()
            .FromSqlRaw("SELECT * FROM \"Order\" WHERE \"Id\" > {0}", 3)
            .Include(o => o.Lines);
        AssertStatements(
            shop,
            byOption ? raw : raw.AsSplitQuery(),
            TerminalOperator.ToList,
            (
                "SELECT \"t0\".\"Id\", \"t0\".\"CustomerId\", \"t0\".\"PlacedOn\", \"t0\".\"Total\""
                    + " FROM (SELECT * FROM \"Order\" WHERE \"Id\" > $1) AS \"t0\" ORDER BY \"t0\".\"Id\"",
                [3]
            ),
            (
                "SELECT \"t0\".\"Id\", \"t1\".\"OrderId\", \"t1\".\"LineNo\", \"t1\".\"Item\""
                    + " FROM (SELECT * FROM \"Order\" WHERE \"Id\" > $1) AS \"t0\""
                    + " INNER JOIN \"Line\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"OrderId\""
                    + " ORDER BY \"t0\".\"Id\", \"t1\".\"OrderId\", \"t1\".\"LineNo\"",
                [3]
            )
        );
    }

    [Fact]
    public void Option_and_override()
    {
        using Rel.ShopContext split = Shop(split: true);
        using Rel.ShopContext single = Shop(split: false);

        Assert.Equal(QuerySplittingBehavior.SplitQuery, split.Options.QuerySplitting);
        Assert.Equal(QuerySplittingBehavior.SingleQuery, single.Options.QuerySplitting);
        Assert.Equal(3, Count(split, Graph(split)));
        Assert.Equal(1, Count(split, Graph(split).AsSingleQuery()));
        Assert.Equal(1, Count(single, Graph(single)));
        Assert.Equal(3, Count(single, Graph(single).AsSplitQuery()));

        // A query with no collection include is one statement either way.
        Assert.Equal(1, Count(split, split.Set<Rel.Order>().Include(o => o.Customer)));
        Assert.Equal(1, Count(split, split.Set<Rel.Customer>().Include(c => c.Profile)));
        Assert.Equal(1, Count(split, split.Set<Rel.Customer>().Where(c => c.Id > 1)));
    }

    [Fact]
    public async Task Option_default_is_in_the_shape()
    {
        var splitSource = new ScriptedSource();
        var singleSource = new ScriptedSource();
        await using var split = new Rel.ShopContext(
            new DbContextOptionsBuilder<Rel.ShopContext>().UseProvider(new ScriptedProvider(splitSource) { Split = true }).Options
        );
        await using var single = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(singleSource));

        // One model, so one shape cache: each order of the runs reads the text its own default made.
        for (int run = 0; run < 2; run++)
        {
            splitSource.Enqueue(Empty(), Empty(), Empty());
            _ = await Graph(split).ToListAsync(Token);
            singleSource.Enqueue(Empty());
            _ = await Graph(single).ToListAsync(Token);
        }

        Assert.Equal(6, splitSource.RoundTrips);
        Assert.Equal(2, singleSource.RoundTrips);
        Assert.Equal(0, splitSource.Remaining);
        Assert.Equal(0, singleSource.Remaining);
        Assert.Equal(3, splitSource.Sent.Select(sent => Assert.Single(sent)).Distinct().Count());
    }

    [Fact]
    public async Task Buffers_and_assembles()
    {
        var single = new ScriptedSource(ScriptStep.Rows(new StatementResult(-1, SingleRows)));
        await using (var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(single)))
            AssertGraph(shop, await Graph(shop).ToListAsync(Token));

        // Each statement's rows are read to the end, the read that finds none included, before the next is sent.
        var source = new ScriptedSource(SplitSteps());
        List<int> sentBeforeRead = [];
        source.BeforeRead = _ =>
        {
            sentBeforeRead.Add(source.RoundTrips);
            return Task.CompletedTask;
        };
        await using (var shop = Split(source))
        {
            AssertGraph(shop, await Graph(shop).ToListAsync(Token));
            Assert.Equal([1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3], sentBeforeRead);
            Assert.Equal(0, source.InUse);
        }

        // A stream yields its first entity once every statement has run.
        source.Enqueue(SplitSteps());
        await using (var shop = Split(source))
        {
            List<Rel.Customer> streamed = [];
            await using IAsyncEnumerator<Rel.Customer> stream = Graph(shop).AsAsyncEnumerable().GetAsyncEnumerator(Token);
            Assert.True(await stream.MoveNextAsync());
            Assert.Equal(6, source.RoundTrips);
            Assert.Equal(24, source.Reads);
            streamed.Add(stream.Current);
            while (await stream.MoveNextAsync())
                streamed.Add(stream.Current);
            AssertGraph(shop, streamed);
            Assert.Equal(0, source.InUse);
        }

        // Without tracking the graph is the same, and nothing is tracked.
        source.Enqueue(SplitSteps());
        await using (var shop = Split(source))
        {
            List<Rel.Customer> customers = await Graph(shop).AsNoTracking().ToListAsync(Token);
            AssertShape(customers);
            Assert.All(customers[0].Orders.First().Lines, line => Assert.Same(customers[0].Orders.First(), line.Order));
            Assert.Empty(shop.StateManager.Entries);
        }

        // A failure in a later statement retries the whole operation, from the first statement.
        var retried = new ScriptedSource(ScriptStep.Rows(new StatementResult(-1, RootRows)), ScriptStep.Fail(Errors.Transient()));
        retried.Enqueue(SplitSteps());
        await using (
            var shop = new Rel.ShopContext(
                new DbContextOptionsBuilder<Rel.ShopContext>()
                    .UseProvider(new ScriptedProvider(retried) { Split = true })
                    .EnableRetryOnFailure(3)
                    .UseRetryClock(() => 0.5, (_, _) => Task.CompletedTask)
                    .Options
            )
        )
        {
            AssertGraph(shop, await Graph(shop).ToListAsync(Token));
            Assert.Equal(5, retried.RoundTrips);
            Assert.Equal(retried.Sent[0], retried.Sent[2]);
            Assert.Equal(0, retried.Remaining);
            Assert.Equal(0, retried.InUse);
        }
    }

    [Fact]
    public async Task A_failed_statement_leaves_collections_unloaded()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(-1, RootRows)), ScriptStep.Fail(Errors.Broken()));
        await using var shop = Split(source);

        await Assert.ThrowsAnyAsync<DatabaseException>(() => Graph(shop).ToListAsync(Token));

        List<Rel.Customer> customers = [.. shop.StateManager.Entries.Select(entry => entry.Entity).OfType<Rel.Customer>()];
        Assert.Equal(3, customers.Count);
        Assert.All(customers, customer => Assert.False(Loaded(shop, customer, nameof(Rel.Customer.Orders))));
    }

    [Fact]
    public async Task Orphan_rows_are_discarded()
    {
        var log = new AqLog();
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1, "Ann", null, null],
                    ]
                )
            ),
            // Customer 2 and its order 20 were added between the statements.
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1, 10, 1, On, 5m],
                        [2, 20, 2, On, 9m],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [10, 10, 1, "pen"],
                        [20, 20, 1, "cup"],
                    ]
                )
            )
        );
        await using var shop = new Rel.ShopContext(
            new DbContextOptionsBuilder<Rel.ShopContext>()
                .UseProvider(new ScriptedProvider(source) { Split = true })
                .UseLogger(log)
                .Options
        );

        Rel.Customer ann = Assert.Single(await Graph(shop).ToListAsync(Token));

        Rel.Order order = Assert.Single(ann.Orders);
        Assert.Equal(10, order.Id);
        Assert.Equal([1], order.Lines.Select(l => l.LineNo));
        Assert.Equal(3, shop.StateManager.Entries.Count);
        Assert.DoesNotContain(shop.StateManager.Entries, entry => entry.Entity is Rel.Order { Id: 20 });
        Assert.DoesNotContain(shop.StateManager.Entries, entry => entry.Entity is Rel.Line { OrderId: 20 });
        Assert.Equal(
            "The split query of Customer discarded 2 collection rows whose owner was not among the rows it loaded.",
            Assert.Single(log.Lines(LogLevel.Debug), line => line.Contains("discarded", StringComparison.Ordinal))
        );
    }

    private static IQueryable<Rel.Customer> Graph(Rel.ShopContext shop) =>
        shop.Set<Rel.Customer>().Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Profile);

    private static ScriptStep Empty() => ScriptStep.Rows(new StatementResult(-1, []));

    private static ScriptStep[] SplitSteps() =>
        [
            ScriptStep.Rows(new StatementResult(-1, RootRows)),
            ScriptStep.Rows(new StatementResult(-1, OrderRows)),
            ScriptStep.Rows(new StatementResult(-1, LineRows)),
        ];

    private static Rel.ShopContext Split(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<Rel.ShopContext>().UseProvider(new ScriptedProvider(source) { Split = true }).Options);

    private static Rel.ShopContext Shop(bool split) =>
        new(
            new DbContextOptionsBuilder<Rel.ShopContext>()
                .UsePostgres(
                    Offline,
                    postgres =>
                    {
                        if (split)
                            postgres.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                    }
                )
                .Options
        );

    private static Rel.BlogContext Blog() => new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);

    // The graph of the single query's rows: three customers, Ann's two orders and her profile, Cy's one order.
    private static void AssertGraph(DbContext shop, List<Rel.Customer> customers)
    {
        AssertShape(customers);
        Assert.Equal(3 + 3 + 3 + 1, shop.StateManager.Entries.Count);
        Assert.All(shop.StateManager.Entries, entry => Assert.Equal(EntityState.Unchanged, entry.State));
        foreach (Rel.Customer customer in customers)
        {
            Assert.True(Loaded(shop, customer, nameof(Rel.Customer.Orders)));
            Assert.True(Loaded(shop, customer, nameof(Rel.Customer.Profile)));
            Assert.False(Loaded(shop, customer, nameof(Rel.Customer.Passport)));
            Assert.All(customer.Orders, order => Assert.True(Loaded(shop, order, nameof(Rel.Order.Lines))));
        }
    }

    private static void AssertShape(List<Rel.Customer> customers)
    {
        Assert.Equal([1, 2, 3], customers.Select(c => c.Id));
        Rel.Customer ann = customers[0];
        Assert.Equal([10, 11], ann.Orders.Select(o => o.Id));
        Assert.Equal([1, 2], ann.Orders.First().Lines.Select(l => l.LineNo));
        Assert.Empty(ann.Orders.Last().Lines);
        Assert.All(ann.Orders, order => Assert.Same(ann, order.Customer));
        Assert.Same(ann, ann.Profile!.Customer);
        Assert.Empty(customers[1].Orders);
        Assert.Null(customers[1].Profile);
        Assert.Equal([12], customers[2].Orders.Select(o => o.Id));
        Assert.Equal(["cap"], customers[2].Orders.Single().Lines.Select(l => l.Item));
    }

    private static bool Loaded(DbContext context, object entity, string navigation)
    {
        InternalEntry entry = context.StateManager.Find(entity)!;
        return entry.Loaded[InternalEntry.LoadedSlot(entry.EntityType, navigation)];
    }

    private static int Count<T>(DbContext context, IQueryable<T> query) =>
        context.QueryProvider.StatementsForTest(query.Expression, TerminalOperator.ToList).Count;

    private static void AssertStatements<T>(
        DbContext context,
        IQueryable<T> query,
        TerminalOperator terminal,
        params (string Sql, IReadOnlyList<object?> Values)[] statements
    )
    {
        IReadOnlyList<(string Sql, IReadOnlyList<object?> Values)> written = context.QueryProvider.StatementsForTest(
            query.Expression,
            terminal
        );
        Assert.Equal(statements.Length, written.Count);
        for (int i = 0; i < statements.Length; i++)
        {
            Assert.Equal(statements[i].Sql, written[i].Sql);
            Assert.Equal(statements[i].Values, written[i].Values);
        }
    }
}
