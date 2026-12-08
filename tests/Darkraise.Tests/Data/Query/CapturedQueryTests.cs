using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

// Every test runs on SpliceLedger, a context type of its own, so the counters of its model's cache move only here.
public sealed class CapturedQueryTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Customers = "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\"";

    private const string Correlated = " AND \"t1\".\"CustomerId\" = \"t0\".\"Id\")";

    private const string Foreign = "; a query reads only the sets of the context that runs it.";

    [Fact]
    public void Splices_and_shares_a_text()
    {
        using SpliceLedger ledger = SpliceLedger.Offline();
        QueryCache cache = ledger.GetQueries();
        DateTime since = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        IQueryable<Led.Order> recent = ledger.Orders.Where(o => o.PlacedOn > since);
        IQueryable<int> query = ledger.Customers.Where(c => recent.Any(o => o.CustomerId == c.Id)).Select(c => c.Id);

        Writes(
            (Customers + " WHERE EXISTS (SELECT 1 FROM \"Order\" AS \"t1\" WHERE \"t1\".\"PlacedOn\" > $1" + Correlated, [since]),
            Statement(ledger, query)
        );

        QueryText first = Prepare(ledger, query, out object?[] firstValues);
        long hits = cache.Hits;
        since = since.AddDays(1);
        QueryText second = Prepare(ledger, query, out object?[] secondValues);
        Assert.Same(first, second);
        Assert.Equal(hits + 1, cache.Hits);
        Assert.Equal([since.AddDays(-1)], firstValues);
        Assert.Equal([since], secondValues);

        // A captured query that captures another: both values are parameters of the final text.
        decimal t = 50m;
        IQueryable<Led.Order> large = ledger.Orders.Where(o => o.Total > t && recent.Any(r => r.Id == o.Id));
        (string nested, object?[] nestedValues) = Statement(
            ledger,
            ledger.Customers.Where(c => large.Any(o => o.CustomerId == c.Id)).Select(c => c.Id)
        );
        Assert.Equal(2, CountOf(nested, "EXISTS ("));
        Assert.Equal([t, since], nestedValues);

        // One outer shape over two captured queries of different shapes: two final shapes, two texts.
        IQueryable<Led.Order> held = recent;
        IQueryable<string> outer = ledger.Customers.Where(c => held.Any(o => o.CustomerId == c.Id)).Select(c => c.Name);
        int texts = cache.TextCount;
        QueryText byDate = Prepare(ledger, outer, out _);
        held = ledger.Orders.Where(o => o.Total > t);
        QueryText byTotal = Prepare(ledger, outer, out _);
        Assert.NotSame(byDate, byTotal);
        Assert.Equal(texts + 2, cache.TextCount);

        // A DbSet<T> held in an IQueryable<T> variable splices to the set's root: the inline set's text, read with no set
        // slot.
        IQueryable<Led.Order> all = ledger.Orders;
        IQueryable<int> viaVariable = ledger.Customers.Where(c => all.Any(o => o.CustomerId == c.Id)).Select(c => c.Id);
        IQueryable<int> inline = ledger.Customers.Where(c => ledger.Orders.Any(o => o.CustomerId == c.Id)).Select(c => c.Id);
        Assert.Equal(Statement(ledger, inline).Sql, Statement(ledger, viaVariable).Sql);
        Assert.Empty(SetSlots(ledger, viaVariable));
        Assert.Single(SetSlots(ledger, inline));

        // A captured query as SelectMany's collection.
        IQueryable<Led.Order> composed = ledger.Orders.Where(o => o.Total > t);
        (string crossed, object?[] crossedValues) = Statement(ledger, ledger.Customers.SelectMany(c => composed));
        Assert.EndsWith(
            " FROM \"Customer\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\" ON \"t1\".\"Total\" > $1",
            crossed,
            StringComparison.Ordinal
        );
        Assert.Equal(Statement(ledger, ledger.Customers.SelectMany(c => ledger.Orders.Where(o => o.Total > t))).Sql, crossed);
        Assert.Equal([t], crossedValues);
    }

    [Fact]
    public void Composed_inside_the_lambda()
    {
        using SpliceLedger ledger = SpliceLedger.Offline();
        QueryCache cache = ledger.GetQueries();
        DateTime since = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        decimal t = 50m;
        IQueryable<Led.Order> recent = ledger.Orders.Where(o => o.PlacedOn > since);
        IQueryable<int> query = ledger
            .Customers.Where(c => recent.Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))
            .Select(c => c.Id);

        Writes(
            (
                Customers
                    + " WHERE EXISTS (SELECT 1 FROM \"Order\" AS \"t1\" WHERE \"t1\".\"PlacedOn\" > $1 AND \"t1\".\"Total\" > $2"
                    + Correlated,
                [since, t]
            ),
            Statement(ledger, query)
        );

        QueryText first = Prepare(ledger, query, out _);
        long hits = cache.Hits;
        t = 75m;
        QueryText second = Prepare(ledger, query, out object?[] values);
        Assert.Same(first, second);
        Assert.Equal(hits + 1, cache.Hits);
        Assert.Equal([since, 75m], values);
    }

    [Fact]
    public void Splice_shapes_in_the_cache()
    {
        using SpliceLedger ledger = SpliceLedger.Offline();
        QueryCache shared = ledger.GetQueries();
        DateTime since = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        IQueryable<Led.Order> recent = ledger.Orders.Where(o => o.PlacedOn > since);
        IQueryable<decimal> query = ledger.Customers.Where(c => recent.Any(o => o.CustomerId == c.Id)).Select(c => c.MinTotal);
        int shapes = shared.ShapeCount;
        _ = Prepare(ledger, query, out _);
        // The outer tree's splice shape, which holds no text, and the final tree's shape, which holds one.
        Assert.Equal(shapes + 2, shared.ShapeCount);
        Assert.Contains(0, shared.TextsPerShape());
        Assert.Equal(shared.ShapeCount, shared.TextsPerShape().Count);

        // A splice shape is one entry of the bound and is evicted by the same sweep as a text.
        var cache = new QueryCache(typeof(SpliceLedger).FullName!, capacity: 4);
        IQueryable<Led.Order> held = null!;
        Expression outer = ledger.Customers.Where(c => held.Any(o => o.CustomerId == c.Id)).Select(c => c.Id).Expression;
        decimal t = 1m;
        string note = "n";
        IQueryable<Led.Order>[] captured =
        [
            ledger.Orders.Where(o => o.Total > t),
            ledger.Orders.Where(o => o.Note == note),
            ledger.Orders.Where(o => o.PlacedOn > since),
            ledger.Orders.Where(o => o.Total > t && o.Note == note),
            ledger.Orders.Where(o => o.BackupId != null),
        ];
        foreach (IQueryable<Led.Order> value in captured)
        {
            held = value;
            Expression final = QuerySplicer.Splice(outer, TerminalOperator.ToList, cache, ledger.QueryProvider);
            Assert.NotSame(outer, final);
            _ = cache.GetOrAdd(final, TerminalOperator.ToList, Text, out _);
        }
        Assert.True(cache.Evictions > 0);
        Assert.Contains(0, cache.TextsPerShape());

        // Texts added after it leave the splice shape the least recently used entry: evicted, it is captured again.
        TerminalOperator[] others = [TerminalOperator.ToArray, TerminalOperator.First, TerminalOperator.Single];
        foreach (TerminalOperator terminal in others)
            _ = cache.GetOrAdd(ledger.Orders.Where(o => o.Total > t).Expression, terminal, Text, out _);
        Assert.DoesNotContain(0, cache.TextsPerShape());
        Assert.Null(cache.FindSplice(((IQueryable)ledger.Orders).Expression, TerminalOperator.ToList, out _));
        Assert.NotNull(cache.FindSplice(outer, TerminalOperator.ToList, out object?[] values));
        Assert.Same(held, Assert.Single(values));
        Assert.Contains(0, cache.TextsPerShape());
    }

    [Fact]
    public void Failures_before_any_io()
    {
        using SpliceLedger ledger = SpliceLedger.Offline();
        using SpliceLedger other = SpliceLedger.Offline();
        using var shop = new Rel.ShopContext(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);
        QueryCache cache = ledger.GetQueries();
        int texts = cache.TextCount;

        IQueryable<Led.Order> elsewhere = other.Orders.Where(o => o.Total > 0m);
        Assert.Equal(
            "The query reads a captured query of another context instance" + Foreign,
            Fails<InvalidOperationException>(
                ledger,
                ledger.Customers.Where(c => elsewhere.Any(o => o.CustomerId == c.Id))
            ).Message
        );

        // Another model: the splice refuses the provider before the entity type is looked up.
        IQueryable<int> ids = shop.Set<Rel.Order>().Select(o => o.Id);
        Assert.Equal(
            "The query reads a captured query of another context instance" + Foreign,
            Fails<InvalidOperationException>(ledger, ledger.Customers.Where(c => ids.Contains(c.Id))).Message
        );

        IQueryable<Led.Order> missing = null!;
        Assert.Equal(
            "A captured query is null.",
            Fails<InvalidOperationException>(ledger, ledger.Customers.Where(c => missing.Any(o => o.CustomerId == c.Id))).Message
        );

        decimal t = 1m;
        Assert.Equal(
            "A captured query is null.",
            Fails<InvalidOperationException>(
                ledger,
                ledger.Customers.Where(c => missing.Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))
            ).Message
        );

        IQueryable<Led.Order> itself = null!;
        itself = ledger.Orders.Where(o => itself.Any());
        Assert.Equal(
            "A query captures itself: captured queries nest more than 32 deep.",
            Fails<InvalidOperationException>(ledger, itself).Message
        );

        // The bound is a depth: 33 captured queries side by side are spliced.
        IQueryable<Led.Customer> wide = ledger.Customers;
        for (int i = 0; i < 33; i++)
        {
            int least = i;
            IQueryable<Led.Order> above = ledger.Orders.Where(o => o.Id > least);
            wide = wide.Where(c => above.Any(o => o.CustomerId == c.Id));
        }
        Assert.Single(ledger.QueryProvider.StatementsForTest(wide.Expression, TerminalOperator.ToList));

        IQueryable<Led.Order> listed = new List<Led.Order>().AsQueryable();
        Assert.Equal(
            "listed: a query captured in a lambda must be a query of a Darkraise.Data context.",
            Fails<NotSupportedException>(ledger, ledger.Customers.Where(c => listed.Any(o => o.CustomerId == c.Id))).Message
        );

        IEnumerable<int> customerIds = ledger.Customers.Select(c => c.Id);
        Assert.EndsWith(
            ": a query used inside a query must be held in a variable typed IQueryable<T>.",
            Fails<NotSupportedException>(ledger, ledger.Orders.Where(o => customerIds.Contains(o.Id))).Message,
            StringComparison.Ordinal
        );

        // A captured query of this context that reads another context's set, and another context's set in a subquery.
        IQueryable<Led.Order> joined = ledger.Orders.Join(other.Customers, o => o.CustomerId, c => (int?)c.Id, (o, c) => o);
        Assert.Equal(
            "The query reads a DbSet<Customer> of another context instance" + Foreign,
            Fails<InvalidOperationException>(ledger, ledger.Customers.Where(c => joined.Any(o => o.CustomerId == c.Id))).Message
        );
        Assert.Equal(
            "The query reads a DbSet<Order> of another context instance" + Foreign,
            Fails<InvalidOperationException>(
                ledger,
                ledger.Customers.Where(c => other.Orders.Any(o => o.CustomerId == c.Id))
            ).Message
        );

        Assert.Equal(texts, cache.TextCount);
    }

    [Fact]
    public void Raw_roots_of_another_context()
    {
        using SpliceLedger ledger = SpliceLedger.Offline();
        using SpliceLedger other = SpliceLedger.Offline();
        const string FromSqlSubject = "The query reads a FromSql query of another context instance" + Foreign;
        const string SqlQuerySubject = "The query reads a SqlQuery query of another context instance" + Foreign;

        IQueryable<int> Joined(SpliceLedger owner) =>
            ledger.Customers.Join(
                owner.Orders.FromSql($"select * from \"Order\""),
                c => (int?)c.Id,
                o => o.CustomerId,
                (c, o) => c.Id
            );
        IQueryable<int> JoinedRaw(SpliceLedger owner) =>
            ledger.Customers.Join(
                owner.Orders.FromSqlRaw("select * from \"Order\""),
                c => (int?)c.Id,
                o => o.CustomerId,
                (c, o) => c.Id
            );
        IQueryable<int> United(SpliceLedger owner) =>
            ledger.Customers.Select(c => c.Id).Union(owner.Database.SqlQuery<int>($"select \"Id\" as \"Value\" from \"Order\""));
        IQueryable<Led.Customer> Captured(SpliceLedger owner)
        {
            IQueryable<Led.Order> raw = ledger.Orders.Join(
                owner.Orders.FromSql($"select * from \"Order\""),
                o => o.Id,
                r => r.Id,
                (o, r) => o
            );
            return ledger.Customers.Where(c => raw.Any(o => o.CustomerId == c.Id));
        }

        Assert.Equal(FromSqlSubject, Fails<InvalidOperationException>(ledger, Joined(other)).Message);
        Assert.Equal(FromSqlSubject, Fails<InvalidOperationException>(ledger, JoinedRaw(other)).Message);
        Assert.Equal(SqlQuerySubject, Fails<InvalidOperationException>(ledger, United(other)).Message);
        Assert.Equal(FromSqlSubject, Fails<InvalidOperationException>(ledger, Captured(other)).Message);

        // The same queries over the context that runs them translate.
        Assert.NotEmpty(Prepare(ledger, Joined(ledger), out _).Sql);
        Assert.NotEmpty(Prepare(ledger, JoinedRaw(ledger), out _).Sql);
        Assert.NotEmpty(Prepare(ledger, United(ledger), out _).Sql);
        Assert.NotEmpty(Prepare(ledger, Captured(ledger), out _).Sql);
    }

    [Fact]
    public void Tracking_is_query_wide()
    {
        using SpliceLedger ledger = SpliceLedger.Offline();
        IQueryable<Led.Order> untracked = ledger.Orders.AsNoTracking();
        IQueryable<Led.Order> tracked = ledger.Orders;

        Assert.False(Tracks(ledger, ledger.Customers.Where(c => untracked.Any(o => o.CustomerId == c.Id))));
        Assert.True(Tracks(ledger, ledger.Customers.Where(c => tracked.Any(o => o.CustomerId == c.Id))));
    }

    [Fact]
    public async Task Concurrent_splices()
    {
        var cache = new QueryCache(typeof(SpliceLedger).FullName!);
        SpliceLedger[] contexts = [.. Enumerable.Range(0, 8).Select(_ => SpliceLedger.Offline())];
        try
        {
            string[][] texts = await Task.WhenAll(
                contexts.Select(context =>
                    Task.Run(() =>
                    {
                        string[] seen = new string[200];
                        for (int i = 0; i < seen.Length; i++)
                        {
                            DateTime since = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(i);
                            IQueryable<Led.Order> recent = context.Orders.Where(o => o.PlacedOn > since);
                            Expression tree = context
                                .Customers.Where(c => recent.Any(o => o.CustomerId == c.Id))
                                .Select(c => c.Id)
                                .Expression;
                            Expression final = QuerySplicer.Splice(
                                tree,
                                TerminalOperator.ToList,
                                cache,
                                context.QueryProvider,
                                out QueryCache.ShapeMatch match
                            );
                            Assert.Equal([since], match.SlotValues);
                            seen[i] = cache.GetOrAdd(match, final, (key, pattern) => Translated(context, key, pattern)).Sql;
                        }
                        return seen;
                    })
                )
            );

            Assert.Single(texts.SelectMany(seen => seen).Distinct());
            Assert.Equal(1, cache.TextCount);
        }
        finally
        {
            foreach (SpliceLedger context in contexts)
                context.Dispose();
        }
    }

    private static QueryText Text(ShapeKey key, ulong[] pattern) => new("q", [], new object(), null);

    private static QueryText Translated(DbContext context, ShapeKey key, ulong[] pattern)
    {
        SqlDialect dialect = context.Options.Provider!.Dialect;
        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            pattern,
            context.GetModel(),
            context.GetRowTypes(),
            dialect,
            false
        );
        return new QueryText(dialect.Generate(translated.Select).Sql, [], new object(), null);
    }

    private static bool Tracks(DbContext context, IQueryable<Led.Customer> query)
    {
        QueryText text = Prepare(context, query, out _);
        return context.QueryProvider.Executor.ShaperOf<Led.Customer>(text).Context.Tracking;
    }

    private static QueryText Prepare<T>(DbContext context, IQueryable<T> query, out object?[] values) =>
        context.QueryProvider.Executor.Prepare<T, List<T>>(query.Expression, TerminalOperator.ToList, out values);

    // The slots the foreign-set check reads: those of the final tree, once the captured queries are spliced.
    private static IReadOnlyList<int> SetSlots(DbContext context, IQueryable query)
    {
        _ = QuerySplicer.Splice(
            query.Expression,
            TerminalOperator.ToList,
            context.GetQueries(),
            context.QueryProvider,
            out QueryCache.ShapeMatch match
        );
        return match.SetSlots;
    }

    private static T Fails<T>(DbContext context, IQueryable query)
        where T : Exception
    {
        int texts = context.GetQueries().TextCount;
        T error = Assert.Throws<T>(() =>
            context.QueryProvider.Executor.Prepare<object, object>(query.Expression, TerminalOperator.ToList, out _)
        );
        Assert.Equal(texts, context.GetQueries().TextCount);
        return error;
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (
            int at = text.IndexOf(part, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(part, at + 1, StringComparison.Ordinal)
        )
            count++;
        return count;
    }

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

/// <summary>The ledger model under a context type of its own, whose cache only <see cref="CapturedQueryTests"/> uses.</summary>
public sealed class SpliceLedger(DbContextOptions options) : DbContext(options)
{
    public DbSet<Led.Customer> Customers => Set<Led.Customer>();

    public DbSet<Led.Order> Orders => Set<Led.Order>();

    public DbSet<Led.Line> Lines => Set<Led.Line>();

    public static SpliceLedger Offline() =>
        new(new DbContextOptionsBuilder<SpliceLedger>().UsePostgres("Host=localhost;Username=none;Database=none").Options);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Led.Customer>().ToTable(nameof(Led.Customer));
        modelBuilder.Entity<Led.Order>().ToTable(nameof(Led.Order));
        modelBuilder.Entity<Led.Order>().HasOne(o => o.Customer).WithMany(c => c.Orders).HasForeignKey(o => o.CustomerId);
        modelBuilder.Entity<Led.Order>().HasOne(o => o.Backup).WithMany().HasForeignKey(o => o.BackupId);
        modelBuilder.Entity<Led.Order>().Property(o => o.LocalStamp).HasColumnType("timestamp");
        modelBuilder.Entity<Led.Line>().ToTable(nameof(Led.Line));
    }
}
