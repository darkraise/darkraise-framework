#pragma warning disable CA1304, CA1309, CA1311, CA1862 // the expression trees under test call the culture-sensitive members on purpose
#pragma warning disable CA1822, CA1707, CA1861, CS8602, CS8604, IDE0059
using System.Globalization;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Xunit;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data;

// Acceptance tests of docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md that need no server, written from
// its Acceptance section. Golden texts are asserted by the tokens the spec names (GROUP BY, HAVING, EXISTS, the CASE and
// DISTINCT forms, ROW_NUMBER() and so on) and by their parameters, not by whole texts, which the spec leaves to the
// module. A refusal is asserted by running the query on a context that cannot connect: an exception of the refusal's
// type proves the failure came before any connection was rented.

public enum GsLevel
{
    Low,
    High,
}

public sealed class GsAlpha
{
    public int Id { get; set; }

    public GsLevel Level { get; set; }
}

public sealed class GsBeta
{
    public int Id { get; set; }

    public GsLevel Level { get; set; }
}

public sealed class GsDto
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>An odd model: one enum stored as an integer and as text, an unsealed entity type, a pet with an owner.</summary>
public sealed class GsOdd(DbContextOptions options) : DbContext(options)
{
    public DbSet<GsAlpha> Alphas => Set<GsAlpha>();

    public DbSet<GsBeta> Betas => Set<GsBeta>();

    public static GsOdd Offline() =>
        new(new DbContextOptionsBuilder<GsOdd>().UsePostgres("Host=localhost;Username=none;Database=none").Options);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<GsBeta>().Property(b => b.Level).HasConversion<string>();
    }
}

/// <summary>The ledger model under a context type of its own, whose query cache only these tests use.</summary>
public sealed class GsLedger(DbContextOptions options) : DbContext(options)
{
    public DbSet<Led.Customer> Customers => Set<Led.Customer>();

    public DbSet<Led.Order> Orders => Set<Led.Order>();

    public DbSet<Led.Line> Lines => Set<Led.Line>();

    public static GsLedger Offline() =>
        new(new DbContextOptionsBuilder<GsLedger>().UsePostgres("Host=localhost;Username=none;Database=none").Options);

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

public sealed class DataGroupingSubqueriesAcceptance
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private static Led.LedgerContext Ledger() => LedgerOracle.Offline();

    private static (string Sql, object?[] Values) Statement(
        DbContext context,
        IQueryable query,
        TerminalOperator terminal = TerminalOperator.ToList
    )
    {
        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(query.Expression, terminal)
        );
        return (sql, [.. values]);
    }

    private static string Sql(DbContext context, IQueryable query, TerminalOperator terminal = TerminalOperator.ToList) =>
        Statement(context, query, terminal).Sql;

    private static int Count(string text, string part)
    {
        int n = 0;
        for (
            int at = text.IndexOf(part, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)
        )
            n++;
        return n;
    }

    // A count parameter may be an int or a long.
    private static bool HasNumber(IEnumerable<object?> values, long expected) =>
        values.Any(v => v is int or long or short && Convert.ToInt64(v, CultureInfo.InvariantCulture) == expected);

    // Any exception here would be a driver one if a connection had been tried: the context points at no server.
    private static async Task<TException> Refused<TException>(Func<Task> action)
        where TException : Exception
    {
        TException ex = await Assert.ThrowsAsync<TException>(action);
        return ex;
    }

    private static Task<List<T>> Run<T>(IQueryable<T> query) => query.ToListAsync();

    // ---- A1 ----

    [Fact]
    public void a1_group_by_with_aggregates_sends_one_statement_with_group_by()
    {
        using Led.LedgerContext db = Ledger();
        var query = db
            .Orders.GroupBy(o => o.CustomerId)
            .Select(g => new
            {
                g.Key,
                N = g.Count(),
                Total = g.Sum(o => o.Total),
                Low = g.Min(o => o.Total),
                High = g.Max(o => o.Total),
                Mean = g.Average(o => o.Total),
            });
        (string sql, object?[] values) = Statement(db, query);
        Assert.Contains(" GROUP BY ", sql);
        Assert.Contains("COUNT(", sql);
        Assert.Contains("SUM(", sql);
        Assert.Contains("MIN(", sql);
        Assert.Contains("MAX(", sql);
        Assert.Contains("AVG(", sql);
        Assert.Empty(values);
    }

    // ---- A2 ----

    [Fact]
    public void a2_a_value_in_a_key_is_one_placeholder_in_group_by_and_in_the_select_list()
    {
        using Led.LedgerContext db = Ledger();
        decimal t = 100m;
        (string sql, object?[] values) = Statement(
            db,
            db.Orders.GroupBy(o => new { Big = o.Total > t, o.CustomerId })
                .Select(g => new
                {
                    g.Key.Big,
                    g.Key.CustomerId,
                    N = g.Count(),
                })
        );
        Assert.Equal([t], values);
        int groupBy = sql.IndexOf(" GROUP BY ", StringComparison.Ordinal);
        Assert.True(groupBy > 0, sql);
        Assert.Contains("$1", sql[..groupBy]);
        Assert.Contains("$1", sql[groupBy..]);
        Assert.DoesNotContain("$2", sql);

        (string single, object?[] singleValues) = Statement(
            db,
            db.Orders.GroupBy(o => o.Total > t).Select(g => new { g.Key, N = g.Count() })
        );
        Assert.Equal([t], singleValues);
        Assert.Equal(2, Count(single, "$1"));

        Assert.Contains(" GROUP BY ", Sql(db, db.Orders.GroupBy(o => 1).Select(g => new { g.Key, N = g.Count() })));
        Assert.Contains(
            " GROUP BY ",
            Sql(db, db.Orders.GroupBy(o => o.CustomerId, o => o.Total).Select(g => new { g.Key, T = g.Sum() }))
        );
        Assert.Contains(
            " GROUP BY ",
            Sql(db, db.Orders.GroupBy(o => o.CustomerId, (k, g) => new { Customer = k, N = g.Count() }))
        );
    }

    [Fact]
    public void a2_a_key_read_through_a_reference_navigation_joins()
    {
        using Led.LedgerContext db = Ledger();
        string sql = Sql(db, db.Orders.GroupBy(o => o.Customer!.Name).Select(g => new { g.Key, N = g.Count() }));
        Assert.Contains(" JOIN ", sql);
        Assert.Contains(" GROUP BY ", sql);
    }

    // ---- A3 ----

    [Fact]
    public void a3_filtered_and_distinct_aggregates_write_case_and_distinct_forms_and_no_filter()
    {
        using Led.LedgerContext db = Ledger();
        decimal t = 20m;

        string count = Sql(db, db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Count(o => o.Total > t)));
        Assert.Contains("COUNT(CASE WHEN ", count);
        Assert.DoesNotContain("FILTER", count);

        string sum = Sql(db, db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Where(o => o.Total > t).Sum(o => o.Total)));
        Assert.Contains("SUM(CASE WHEN ", sum);
        Assert.DoesNotContain("FILTER", sum);

        string distinct = Sql(db, db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Select(o => o.Note).Distinct().Count()));
        Assert.Contains("COUNT(DISTINCT ", distinct);
        // A NULL counts once in C# and SQL's COUNT(DISTINCT) skips it: the module adds a term for the NULL.
        Assert.Contains("IS NULL THEN 1 ELSE 0 END", distinct);
        Assert.DoesNotContain("FILTER", distinct);

        string distinctSum = Sql(db, db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Select(o => o.Total).Distinct().Sum()));
        Assert.Contains("SUM(DISTINCT ", distinctSum);
        Assert.DoesNotContain("FILTER", distinctSum);
    }

    // ---- A4 ----

    [Fact]
    public void a4_having_takes_parameters_and_groups_page_and_count()
    {
        using Led.LedgerContext db = Ledger();
        int n = 7;
        decimal t = 33m;

        (string before, object?[] beforeValues) = Statement(
            db,
            db.Orders.GroupBy(o => o.CustomerId).Where(g => g.Count() > n).Select(g => new { g.Key, N = g.Count() })
        );
        Assert.Contains(" HAVING ", before);
        Assert.Equal([n], beforeValues);

        (string after, object?[] afterValues) = Statement(
            db,
            db.Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, Total = g.Sum(o => o.Total) }).Where(x => x.Total > t)
        );
        Assert.Contains(" HAVING ", after);
        Assert.Equal([t], afterValues);

        int a = 3;
        int b = 5;
        (string paged, object?[] pagedValues) = Statement(
            db,
            db.Orders.GroupBy(o => o.CustomerId)
                .Select(g => new { g.Key, Total = g.Sum(o => o.Total) })
                .OrderBy(x => x.Total)
                .Skip(a)
                .Take(b)
        );
        Assert.Contains(" GROUP BY ", paged);
        Assert.Contains(" ORDER BY ", paged);
        Assert.Contains(" LIMIT ", paged);
        Assert.Contains(" OFFSET ", paged);
        Assert.True(HasNumber(pagedValues, a), "a is a parameter");
        Assert.True(HasNumber(pagedValues, b), "b is a parameter");

        string counted = Sql(
            db,
            db.Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count() }),
            TerminalOperator.Count
        );
        Assert.Contains("COUNT(*)", counted);
        Assert.Contains("FROM (SELECT ", counted);
        Assert.Contains(" GROUP BY ", counted);

        IQueryable<IGrouping<int?, Led.Order>> groups = db.Orders.GroupBy(o => o.CustomerId);
        foreach (TerminalOperator terminal in new[] { TerminalOperator.Count, TerminalOperator.LongCount, TerminalOperator.Any })
            Assert.Contains(" GROUP BY ", Sql(db, groups, terminal));
        string duplicated = Sql(db, groups.Where(g => g.Count() > 1), TerminalOperator.Count);
        Assert.Contains(" GROUP BY ", duplicated);
        Assert.Contains(" HAVING ", duplicated);
    }

    // ---- A5 ----

    [Fact]
    public async Task a5_group_by_refusals_throw_before_a_connection()
    {
        using Led.LedgerContext db = Ledger();
        await Refused<NotSupportedException>(() => Run(db.Orders.GroupBy(o => o.CustomerId)));
        await Refused<NotSupportedException>(() =>
            Run(db.Orders.GroupBy(o => o.CustomerId, EqualityComparer<int?>.Default).Select(g => g.Key))
        );
        await Refused<NotSupportedException>(() => Run(db.Orders.GroupBy(o => o.Customer!).Select(g => g.Count())));
        await Refused<NotSupportedException>(() =>
            Run(db.Orders.GroupBy(o => o.CustomerId).Select(g => g.OrderBy(o => o.Total).Take(2).Sum(o => o.Total)))
        );
    }

    // ---- A6 ----

    [Fact]
    public void a6_set_operations_write_the_operator_and_a_paged_operand_keeps_its_order_and_limit()
    {
        using Led.LedgerContext db = Ledger();
        IQueryable<int> ids = db.Orders.Select(o => o.Id);
        IQueryable<int> customers = db.Customers.Select(c => c.Id);
        Assert.Contains(" UNION ", Sql(db, ids.Union(customers)));
        Assert.DoesNotContain("UNION ALL", Sql(db, ids.Union(customers)));
        Assert.Contains(" UNION ALL ", Sql(db, ids.Concat(customers)));
        Assert.Contains(" INTERSECT ", Sql(db, ids.Intersect(customers)));
        Assert.Contains(" EXCEPT ", Sql(db, ids.Except(customers)));
        Assert.Contains(" UNION ", Sql(db, db.Customers.Where(c => c.Id < 3).Union(db.Customers.Where(c => c.Id > 2))));

        int take = 2;
        string paged = Sql(db, db.Orders.OrderBy(o => o.Id).Take(take).Select(o => o.Id).Union(customers).OrderBy(x => x));
        // The paged operand's own ORDER BY ... LIMIT stays inside its parentheses; the ORDER BY after the operation is outside.
        Assert.Matches(@"\(SELECT [^()]*ORDER BY [^()]*LIMIT \$\d+\) UNION \(SELECT ", paged);
        int close = paged.LastIndexOf(") AS \"t", StringComparison.Ordinal);
        Assert.True(close > 0, paged);
        Assert.True(paged.IndexOf(" ORDER BY ", close, StringComparison.Ordinal) > close, paged);
    }

    // ---- A7 ----

    [Fact]
    public async Task a7_set_operations_of_other_shapes_are_refused_before_a_connection()
    {
        using GsOdd odd = GsOdd.Offline();
        await Refused<NotSupportedException>(() => Run(odd.Alphas.Select(a => a.Level).Union(odd.Betas.Select(b => b.Level))));

        using Led.LedgerContext db = Ledger();
        await Refused<NotSupportedException>(() => Run(db.Customers.Union<object>(db.Orders)));
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Union(db.Customers.Select(c => new Led.Customer { Id = c.Id })))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => new GsDto { Id = c.Id }).Union(db.Customers.Select(c => new GsDto { Name = c.Name })))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => c.Id).Union(db.Orders.Select(o => o.Id), EqualityComparer<int>.Default))
        );
        await Refused<NotSupportedException>(() => Run(db.Customers.Select(c => c.Id).Union(new List<int> { 1, 2 })));
        await Refused<NotSupportedException>(() => Run(db.Customers.Include(c => c.Orders).Union(db.Customers)));

        using Led.LedgerContext other = Ledger();
        await Refused<InvalidOperationException>(() => Run(db.Customers.Union(other.Customers)));
    }

    // ---- A8 ----

    [Fact]
    public void a8_collection_navigations_in_lambdas_write_exists_and_scalar_subqueries()
    {
        using Led.LedgerContext db = Ledger();
        decimal t = 10m;
        int n = 1;

        string any = Sql(db, db.Customers.Where(c => c.Orders.Any(o => o.Total > t)).Select(c => c.Id));
        Assert.Contains("EXISTS (SELECT 1 FROM ", any);

        string all = Sql(db, db.Customers.Where(c => c.Orders.All(o => o.Total > t)).Select(c => c.Id));
        Assert.Contains("NOT EXISTS (SELECT 1 FROM ", all);

        string count = Sql(db, db.Customers.Where(c => c.Orders.Count() > n).Select(c => c.Id));
        Assert.Contains("(SELECT COUNT(*)::integer FROM ", count);

        string sum = Sql(db, db.Customers.Select(c => c.Orders.Sum(o => o.Total)));
        Assert.Contains("(SELECT COALESCE(SUM(", sum);

        string max = Sql(db, db.Customers.Select(c => c.Orders.Max(o => (decimal?)o.Total)));
        Assert.Contains("(SELECT MAX(", max);
        string maxInPredicate = Sql(db, db.Customers.Where(c => c.Orders.Max(o => o.Total) > t).Select(c => c.Id));
        Assert.Contains("(SELECT MAX(", maxInPredicate);

        string correlated = Sql(
            db,
            db.Customers.Where(c => db.Orders.Where(o => o.CustomerId == c.Id).Any(o => o.Total > t)).Select(c => c.Id)
        );
        Assert.Contains("EXISTS (SELECT 1 FROM ", correlated);

        using Rel.BlogContext blog = new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        string skip = Sql(blog, blog.Set<Rel.Post>().Where(p => p.Tags.Any(tag => tag.Label == "red")).Select(p => p.Id));
        Assert.Contains("EXISTS (SELECT 1 FROM ", skip);
        Assert.Contains("(SELECT COUNT(*)::integer FROM ", Sql(blog, blog.Set<Rel.Post>().Select(p => p.Tags.Count())));
    }

    // ---- A9 ----

    [Fact]
    public void a9_contains_over_a_subquery_is_exists_and_over_an_array_keeps_any()
    {
        using Led.LedgerContext db = Ledger();
        decimal t = 15m;
        IQueryable<int?> ids = db.Customers.Where(c => c.MinTotal > t).Select(c => (int?)c.Id);
        Assert.Contains("EXISTS (SELECT 1 FROM ", Sql(db, db.Orders.Where(o => ids.Contains(o.CustomerId)).Select(o => o.Id)));

        int[] array = [1, 2];
        string any = Sql(db, db.Orders.Where(o => array.Contains(o.Id)).Select(o => o.Id));
        Assert.Contains("= ANY(", any);
        Assert.DoesNotContain("EXISTS", any);
    }

    // ---- A10 ----

    [Fact]
    public async Task a10_first_in_a_subquery_is_limit_one_and_default_is_coalesced()
    {
        using Led.LedgerContext db = Ledger();
        string coalesced = Sql(
            db,
            db.Customers.Select(c => c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault())
        );
        Assert.Matches(@"COALESCE\(\(SELECT .* LIMIT 1\), 0\)", coalesced);

        string first = Sql(db, db.Customers.Select(c => c.Orders.OrderBy(o => o.PlacedOn).First().Total));
        Assert.Matches(@"\(SELECT .* LIMIT 1\)", first);
        Assert.DoesNotContain("COALESCE", first);

        string guid = Sql(db, db.Customers.Select(c => c.Orders.Select(o => (Guid?)o.Reference).FirstOrDefault()));
        Assert.Matches(@"\(SELECT .* LIMIT 1\)", guid);
        Assert.DoesNotContain("COALESCE", guid);

        NotSupportedException ex = await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => c.Orders.Select(o => o.Reference).FirstOrDefault()))
        );
        Assert.Contains("Guid?", ex.Message);
    }

    // ---- A11 ----

    [Fact]
    public void a11_single_in_a_subquery_has_no_limit()
    {
        using Led.LedgerContext db = Ledger();
        string single = Sql(db, db.Customers.Select(c => c.Orders.Select(o => o.Total).Single()));
        Assert.Contains("(SELECT ", single);
        Assert.DoesNotContain("LIMIT", single);
        string singleOrDefault = Sql(db, db.Customers.Select(c => c.Orders.Select(o => o.Total).SingleOrDefault()));
        Assert.DoesNotContain("LIMIT", singleOrDefault);
    }

    // ---- A13 ----

    [Fact]
    public async Task a13_a_group_join_group_that_reaches_the_result_unreduced_is_refused()
    {
        using Led.LedgerContext db = Ledger();
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.GroupJoin(db.Orders, c => c.Id, o => o.CustomerId, (c, g) => g))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.GroupJoin(db.Orders, c => c.Id, o => o.CustomerId, (c, g) => new { c.Name, Orders = g }))
        );
        string reduced = Sql(
            db,
            db.Customers.GroupJoin(
                db.Orders,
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
        );
        Assert.Contains("(SELECT COUNT(*)::integer FROM ", reduced);
        string carried = Sql(
            db,
            db.Customers.GroupJoin(db.Orders, c => c.Id, o => o.CustomerId, (c, g) => new { c, g })
                .Where(x => x.g.Any())
                .Select(x => x.c.Id)
        );
        Assert.Contains("EXISTS (SELECT 1 FROM ", carried);
    }

    // ---- A14 ----

    [Fact]
    public void a14_a_captured_query_is_a_parameterised_subquery_and_shares_a_text_per_shape()
    {
        using GsLedger db = GsLedger.Offline();
        QueryCache cache = db.GetQueries();
        DateTime since = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        IQueryable<Led.Order> recent = db.Orders.Where(o => o.PlacedOn > since);
        IQueryable<int> query = db.Customers.Where(c => recent.Any(o => o.CustomerId == c.Id)).Select(c => c.Id);

        (string sql, object?[] values) = Statement(db, query);
        Assert.Contains("EXISTS (SELECT 1 FROM ", sql);
        Assert.Equal([since], values);

        QueryText first = db.QueryProvider.Executor.Prepare<int, List<int>>(
            query.Expression,
            TerminalOperator.ToList,
            out object?[] firstSlots
        );
        long hits = cache.Hits;
        DateTime later = since.AddDays(10);
        since = later;
        QueryText second = db.QueryProvider.Executor.Prepare<int, List<int>>(
            query.Expression,
            TerminalOperator.ToList,
            out object?[] secondSlots
        );
        Assert.Same(first, second);
        Assert.True(cache.Hits > hits, "the second execution is a cache hit");
        Assert.Equal([later], Statement(db, query).Values);
        Assert.Equal(firstSlots.Length, secondSlots.Length);

        // A captured query that itself captures a query translates, both values are parameters.
        decimal t = 50m;
        DateTime day = new(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc);
        IQueryable<Led.Order> inner = db.Orders.Where(o => o.PlacedOn > day);
        IQueryable<Led.Order> outer = db.Orders.Where(o => o.Total > t && inner.Any(r => r.Id == o.Id));
        (string nested, object?[] nestedValues) = Statement(
            db,
            db.Customers.Where(c => outer.Any(o => o.CustomerId == c.Id)).Select(c => c.Id)
        );
        Assert.Equal(2, Count(nested, "EXISTS ("));
        Assert.Equal(2, nestedValues.Length);
        Assert.Contains(t, nestedValues);
        Assert.Contains(day, nestedValues);

        // Two captured queries of different shapes produce two texts.
        IQueryable<Led.Order> held = db.Orders.Where(o => o.PlacedOn > since);
        IQueryable<string> byHeld = db.Customers.Where(c => held.Any(o => o.CustomerId == c.Id)).Select(c => c.Name);
        int texts = cache.TextCount;
        QueryText one = db.QueryProvider.Executor.Prepare<string, List<string>>(
            byHeld.Expression,
            TerminalOperator.ToList,
            out _
        );
        held = db.Orders.Where(o => o.Total > t);
        QueryText two = db.QueryProvider.Executor.Prepare<string, List<string>>(
            byHeld.Expression,
            TerminalOperator.ToList,
            out _
        );
        Assert.NotSame(one, two);
        Assert.Equal(texts + 2, cache.TextCount);
        t = 77m;
        held = db.Orders.Where(o => o.Total > t);
        QueryText three = db.QueryProvider.Executor.Prepare<string, List<string>>(
            byHeld.Expression,
            TerminalOperator.ToList,
            out _
        );
        Assert.Same(two, three);

        // A splice shape holds no text.
        Assert.Contains(0, cache.TextsPerShape());
    }

    [Fact]
    public void a14_operators_composed_on_a_captured_query_inside_the_lambda_keep_their_values_as_parameters()
    {
        using GsLedger db = GsLedger.Offline();
        QueryCache cache = db.GetQueries();
        DateTime since = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        IQueryable<Led.Order> recent = db.Orders.Where(o => o.PlacedOn > since);
        decimal t = 12m;
        IQueryable<int> query = db
            .Customers.Where(c => recent.Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))
            .Select(c => c.Id);
        (string sql, object?[] values) = Statement(db, query);
        Assert.Contains("EXISTS (SELECT 1 FROM ", sql);
        Assert.Equal(2, values.Length);
        Assert.Contains(t, values);
        Assert.Contains(since, values);

        QueryText first = db.QueryProvider.Executor.Prepare<int, List<int>>(query.Expression, TerminalOperator.ToList, out _);
        long hits = cache.Hits;
        t = 99m;
        QueryText second = db.QueryProvider.Executor.Prepare<int, List<int>>(query.Expression, TerminalOperator.ToList, out _);
        Assert.Same(first, second);
        Assert.True(cache.Hits > hits);
        Assert.Contains(99m, Statement(db, query).Values);
    }

    [Fact]
    public void a14_a_splice_shape_counts_against_the_capacity_and_is_evicted_by_the_sweep()
    {
        using GsLedger db = GsLedger.Offline();
        var cache = new QueryCache("gs-eviction", capacity: 4);
        decimal t = 1m;
        IQueryable<Led.Order> held = db.Orders.Where(o => o.Total > t);
        Expression outer = db.Customers.Where(c => held.Any(o => o.CustomerId == c.Id)).Select(c => c.Id).Expression;
        Expression final = QuerySplicer.Splice(outer, TerminalOperator.ToList, cache, db.QueryProvider);
        Assert.NotSame(outer, final);
        Assert.NotNull(cache.FindSplice(outer, TerminalOperator.ToList, out _));
        Assert.Contains(0, cache.TextsPerShape());
        int shapes = cache.ShapeCount;

        foreach (
            TerminalOperator terminal in new[]
            {
                TerminalOperator.ToArray,
                TerminalOperator.First,
                TerminalOperator.Single,
                TerminalOperator.FirstOrDefault,
                TerminalOperator.SingleOrDefault,
                TerminalOperator.Any,
            }
        )
        {
            _ = cache.GetOrAdd(
                db.Orders.Where(o => o.Total > t).Expression,
                terminal,
                (key, pattern) => new QueryText("q", [], new object(), null),
                out _
            );
        }
        Assert.True(cache.Evictions > 0, "the cache evicted entries past its capacity");
        Assert.True(cache.ShapeCount <= 4, "the shapes, splice shapes included, stay within the capacity");
        Assert.DoesNotContain(0, cache.TextsPerShape());
        // Evicted, the splice shape is captured again by the next execution.
        Assert.NotNull(cache.FindSplice(outer, TerminalOperator.ToList, out _));
        Assert.Contains(0, cache.TextsPerShape());
        Assert.True(shapes >= 1);
    }

    // ---- A15 ----

    [Fact]
    public async Task a15_captured_query_failures_come_before_any_connection()
    {
        using Led.LedgerContext db = Ledger();
        using Led.LedgerContext other = Ledger();

        IQueryable<Led.Order> theirs = other.Orders;
        await Refused<InvalidOperationException>(() => Run(db.Customers.Where(c => theirs.Any(o => o.CustomerId == c.Id))));

        IQueryable<Led.Order> none = null!;
        await Refused<InvalidOperationException>(() => Run(db.Customers.Where(c => none.Any(o => o.CustomerId == c.Id))));

        IQueryable<Led.Customer> self = null!;
        self = db.Customers.Where(c => self.Any(x => x.Id == c.Id));
        await Refused<InvalidOperationException>(() => Run(self));

        IQueryable<int> memory = new List<int> { 1, 2 }.AsQueryable();
        await Refused<NotSupportedException>(() => Run(db.Customers.Where(c => memory.Any(x => x == c.Id))));

        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Where(c => db.Orders.FromSql($"SELECT * FROM \"Order\"").Any(o => o.CustomerId == c.Id)))
        );

        await Refused<InvalidOperationException>(() =>
            Run(
                db.Customers.Join(
                    other.Orders.FromSqlRaw("SELECT * FROM \"Order\""),
                    c => c.Id,
                    o => o.CustomerId,
                    (c, o) => c.Id
                )
            )
        );

        IQueryable<int> foreignInside = db.Orders.Join(other.Customers, o => o.CustomerId, c => c.Id, (o, c) => o.Id);
        await Refused<InvalidOperationException>(() =>
            Run(db.Customers.Where(c => foreignInside.Contains(c.Id)).Select(c => c.Id))
        );

        await Refused<InvalidOperationException>(() => Run(db.Customers.Where(c => other.Orders.Any(o => o.CustomerId == c.Id))));

        using Rel.BlogContext blog = new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        IQueryable<Rel.Post> posts = blog.Set<Rel.Post>();
        await Refused<InvalidOperationException>(() => Run(db.Customers.Where(c => posts.Any(p => p.Id == c.Id))));

        IEnumerable<int> ids = db.Customers.Select(c => c.Id);
        NotSupportedException typed = await Refused<NotSupportedException>(() => Run(db.Orders.Where(o => ids.Contains(o.Id))));
        Assert.Contains("IQueryable<T>", typed.Message);
    }

    // ---- A16 ----

    [Fact]
    public void a16_a_paged_select_many_inner_is_a_numbered_join_with_parameters()
    {
        using Led.LedgerContext db = Ledger();
        string top = Sql(db, db.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(2)).Select(o => o.Id));
        Assert.Contains("ROW_NUMBER() OVER (PARTITION BY ", top);
        Assert.DoesNotContain("LATERAL", top);

        int skip = 3;
        int take = 4;
        (string paged, object?[] values) = Statement(
            db,
            db.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Skip(skip).Take(take)).Select(o => o.Id)
        );
        Assert.Contains("ROW_NUMBER() OVER (PARTITION BY ", paged);
        Assert.True(HasNumber(values, skip), "skip is a parameter");
        Assert.True(HasNumber(values, take), "take is a parameter");

        string outer = Sql(
            db,
            db.Customers.SelectMany(
                c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(2).DefaultIfEmpty(),
                (c, o) => new { c.Id, Order = o!.Id }
            )
        );
        Assert.Contains("ROW_NUMBER() OVER (PARTITION BY ", outer);
        Assert.Contains("LEFT JOIN", outer);

        using Rel.BlogContext blog = new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        string skipNav = Sql(
            blog,
            blog.Set<Rel.Post>().SelectMany(p => p.Tags.OrderBy(tag => tag.Label).Take(2)).Select(tag => tag.Id)
        );
        Assert.Contains("ROW_NUMBER() OVER (PARTITION BY ", skipNav);
    }

    // ---- A17 ----

    [Fact]
    public async Task a17_select_many_inners_that_need_lateral_are_refused()
    {
        using Led.LedgerContext db = Ledger();
        NotSupportedException ordered = await Refused<NotSupportedException>(() =>
            Run(db.Customers.SelectMany(c => c.Orders.OrderBy(o => o.PlacedOn)).Select(o => o.Id))
        );
        Assert.Contains("order the result after the SelectMany", ordered.Message);
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.SelectMany(c => db.Orders.Where(o => o.CustomerId == c.Id).Take(2)).Select(o => o.Id))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.SelectMany(c => c.Orders.Where(o => o.Total > c.MinTotal).Take(3)).Select(o => o.Id))
        );
    }

    // ---- A21 ----

    [Fact]
    public void a21_the_latest_order_is_one_statement_with_rn_at_most_one()
    {
        using Led.LedgerContext db = Ledger();
        string latest = Sql(
            db,
            db.Customers.Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault() })
        );
        Assert.Matches(@"rn""? <= 1", latest);
        Assert.Contains("LEFT JOIN", latest);
        string first = Sql(
            db,
            db.Customers.Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).First() })
        );
        Assert.Matches(@"rn""? <= 1", first);
    }

    // ---- A22 ----

    [Fact]
    public async Task a22_operators_after_a_select_with_a_collection_wrap_or_are_refused()
    {
        using Led.LedgerContext db = Ledger();
        string name = "Bob";
        IQueryable<Led.Customer> customers = db.Customers;

        var carried = customers.Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.Id).ToList() });
        int skip = 1;
        int take = 2;
        (string paged, object?[] values) = Statement(
            db,
            carried
                .Where(x => x.Name != name)
                .OrderBy(x => x.Name)
                .Skip(skip)
                .Take(take)
                .Select(x => new { x.Orders, Upper = x.Name.ToUpper() })
        );
        int limit = paged.IndexOf(" LIMIT ", StringComparison.Ordinal);
        int join = paged.LastIndexOf("LEFT JOIN", StringComparison.Ordinal);
        Assert.True(limit > 0 && join > limit, "the collection is joined after the page's derived table: " + paged);
        Assert.True(HasNumber(values, skip), "skip is a parameter");
        Assert.True(HasNumber(values, take), "take is a parameter");
        Assert.Contains(name, values);

        string counted = Sql(db, carried, TerminalOperator.Count);
        Assert.DoesNotContain("JOIN", counted);

        await Refused<NotSupportedException>(() => Run(carried.Distinct()));
        await Refused<NotSupportedException>(() => Run(carried.GroupBy(x => x.Name).Select(g => g.Key)));
        await Refused<NotSupportedException>(() => Run(carried.Join(db.Customers, x => x.Name, c => c.Name, (x, c) => c.Id)));
        await Refused<NotSupportedException>(() => Run(carried.Union(carried)));
        await Refused<NotSupportedException>(() => Run(carried.Where(x => x.Orders.Any())));
    }

    // ---- A24 ----

    [Fact]
    public async Task a24_per_group_elements_over_a_paged_source_are_refused_and_aggregates_translate()
    {
        using Led.LedgerContext db = Ledger();
        NotSupportedException ex = await Refused<NotSupportedException>(() =>
            Run(db.Orders.OrderBy(o => o.Id).Take(100).GroupBy(o => o.CustomerId).Select(g => new { g.Key, Items = g.ToList() }))
        );
        Assert.Contains("page", ex.Message, StringComparison.OrdinalIgnoreCase);
        string ok = Sql(
            db,
            db.Orders.OrderBy(o => o.Id).Take(100).GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count() })
        );
        Assert.Contains(" GROUP BY ", ok);
    }

    // ---- A23 ----

    [Fact]
    public void a23_top_n_per_group_is_one_statement_with_a_numbered_replay_and_a_scalar_subquery()
    {
        using Led.LedgerContext db = Ledger();
        string byCustomer = Sql(
            db,
            db.Orders.GroupBy(o => o.CustomerId)
                .Select(g => new
                {
                    g.Key,
                    N = g.Count(),
                    Top = g.OrderByDescending(o => o.Total).Take(2).ToList(),
                    Best = g.OrderByDescending(o => o.Total).First(),
                    BestTotal = g.OrderByDescending(o => o.Total).First().Total,
                })
        );
        Assert.Contains(" GROUP BY ", byCustomer);
        Assert.Contains("ROW_NUMBER() OVER (PARTITION BY ", byCustomer);
        Assert.Matches(@"\(SELECT .* LIMIT 1\)", byCustomer);

        string byYear = Sql(
            db,
            db.Orders.GroupBy(o => o.PlacedOn.Year)
                .Select(g => new
                {
                    g.Key,
                    Top = g.OrderByDescending(o => o.Total).Take(2).ToList(),
                    BestTotal = g.OrderByDescending(o => o.Total).First().Total,
                })
        );
        Assert.Contains(" GROUP BY ", byYear);
        Assert.Contains("ROW_NUMBER() OVER (PARTITION BY ", byYear);
    }

    // ---- A25 ----

    [Fact]
    public async Task a25_collections_the_module_does_not_translate_are_refused_before_a_connection()
    {
        using Led.LedgerContext db = Ledger();
        await Refused<NotSupportedException>(() => Run(db.Customers.Select(c => c.Orders.Select(o => new { o.Id }).ToList())));
        await Refused<NotSupportedException>(() => Run(db.Customers.Select(c => c.Orders.Select(o => o.Status).ToList())));
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => c.Orders.Select(o => o.Lines.ToList()).ToList()))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => db.Orders.Where(o => o.CustomerId == c.Id).ToList()))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.GroupJoin(db.Orders, c => c.Id, o => o.CustomerId, (c, g) => g.ToList()))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Orders.GroupBy(o => o.CustomerId).Where(g => g.OrderBy(o => o.Id).First().Total > 1m).Select(g => g.Key))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => new { c.Name, One = c.Orders.Where(o => o.Id > 0).Single() }))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => new { c.Name, Inner = new { Orders = c.Orders.ToList() } }))
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal).Take(3).ToList()))
        );
        await Refused<NotSupportedException>(() =>
            Run(
                db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Where(o => o.Total > g.Average(x => x.Total)).Take(2).ToList())
            )
        );
        await Refused<NotSupportedException>(() =>
            Run(db.Customers.SelectMany(c => c.Orders.AsQueryable().Include(o => o.Lines).OrderBy(o => o.Id).Take(2)))
        );

        // An Include inside a sequence reduced to a value is ignored.
        string counted = Sql(
            db,
            db.Customers.Where(c => c.Orders.AsQueryable().Include(o => o.Lines).Count() > 1).Select(c => c.Id)
        );
        Assert.Contains("(SELECT COUNT(*)::integer FROM ", counted);
        Assert.DoesNotContain("\"Line\"", counted);
    }

    // ---- A26 ----

    [Fact]
    public void a26_entity_equality_compares_keys()
    {
        using Led.LedgerContext db = Ledger();
        var customer = new Led.Customer { Id = 2, Name = "Bob" };
        (string sql, object?[] values) = Statement(db, db.Orders.Where(o => o.Customer == customer).Select(o => o.Id));
        Assert.Equal([2], values);
        Assert.DoesNotContain(" JOIN ", sql);

        Led.Customer? none = null;
        string isNull = Sql(db, db.Orders.Where(o => o.Customer == none).Select(o => o.Id));
        Assert.Matches(@"""CustomerId"" IS NULL", isNull);

        string both = Sql(db, db.Orders.Where(o => o.Customer == o.Backup).Select(o => o.Id));
        Assert.Contains("\"CustomerId\"", both);
        Assert.Contains("\"BackupId\"", both);
        Assert.Contains("IS NULL", both);
        Assert.DoesNotContain(" JOIN ", both);
        Assert.Contains("\"CustomerId\"", Sql(db, db.Orders.Where(o => o.Customer != o.Backup).Select(o => o.Id)));
        Assert.Contains("\"BackupId\"", Sql(db, db.Orders.Where(o => o.Customer!.Equals(o.Backup)).Select(o => o.Id)));

        var order = new Led.Order { Id = 4 };
        Assert.Contains("EXISTS (SELECT 1 FROM ", Sql(db, db.Customers.Where(c => c.Orders.Contains(order)).Select(c => c.Id)));
        Assert.Contains(
            "EXISTS (SELECT 1 FROM ",
            Sql(db, db.Customers.Where(c => db.Orders.Where(o => o.Total > 1m).Contains(order)).Select(c => c.Id))
        );
    }

    // ---- A27 ----

    [Fact]
    public async Task a27_entity_comparisons_the_module_refuses_fail_before_a_connection()
    {
        using Led.LedgerContext db = Ledger();
        await Refused<NotSupportedException>(() => Run(db.Orders.Where(o => o.Customer!.Equals(o)).Select(o => o.Id)));
        var view = new Led.OrderView { Id = 1 };
        await Refused<NotSupportedException>(() => Run(db.OrderViews.Where(v => v == view)));
        List<Led.Customer> list = [new() { Id = 1 }];
        await Refused<NotSupportedException>(() => Run(db.Orders.Where(o => list.Contains(o.Customer!)).Select(o => o.Id)));

        Exception orderBy = await Assert.ThrowsAnyAsync<Exception>(() => Run(db.Orders.OrderBy(o => o.Customer)));
        Assert.True(orderBy is NotSupportedException or InvalidOperationException, orderBy.ToString());
        Exception joined = await Assert.ThrowsAnyAsync<Exception>(() =>
            Run(db.Orders.Join(db.Customers, o => o.Customer, c => c, (o, c) => o.Id))
        );
        Assert.True(joined is NotSupportedException or InvalidOperationException, joined.ToString());

        object notACustomer = new Led.Order { Id = 1 };
        await Refused<InvalidOperationException>(() =>
            Run(db.Orders.Where(o => (object?)o.Customer == notACustomer).Select(o => o.Id))
        );
    }

    // ---- A35 ----

    [Fact]
    public void a35_a_subquery_in_a_lambda_over_groups_reads_the_derived_tables_key_column()
    {
        using Led.LedgerContext db = Ledger();
        string select = Sql(
            db,
            db.Orders.GroupBy(o => o.PlacedOn.Year)
                .Select(g => new
                {
                    g.Key,
                    N = g.Count(),
                    Others = db.Orders.Count(o => o.PlacedOn.Year == g.Key),
                })
        );
        AssertWrapped(select);
        int n = 1;
        string where = Sql(
            db,
            db.Orders.GroupBy(o => o.PlacedOn.Year)
                .Where(g => db.Orders.Count(o => o.PlacedOn.Year == g.Key) > n)
                .Select(g => g.Key)
        );
        AssertWrapped(where);
    }

    // ---- A28 (texts) ----

    [Fact]
    public void a28_date_members_are_the_golden_forms_and_hold_no_literal_but_utc_day_and_second()
    {
        using Led.LedgerContext db = Ledger();
        string year = Sql(db, db.Orders.Select(o => o.PlacedOn.Year));
        Assert.Contains("EXTRACT(YEAR FROM \"t0\".\"PlacedOn\" AT TIME ZONE 'UTC')::integer", year);
        string wall = Sql(db, db.Orders.Select(o => o.LocalStamp.Year));
        Assert.Contains("EXTRACT(YEAR FROM \"t0\".\"LocalStamp\")::integer", wall);
        Assert.DoesNotContain("AT TIME ZONE", wall);
        Assert.Contains("EXTRACT(DOW FROM ", Sql(db, db.Orders.Select(o => o.PlacedOn.DayOfWeek)));
        Assert.Contains("EXTRACT(DOY FROM ", Sql(db, db.Orders.Select(o => o.PlacedOn.DayOfYear)));
        Assert.Contains("EXTRACT(SECOND FROM date_trunc('second', ", Sql(db, db.Orders.Select(o => o.PlacedOn.Second)));
        Assert.Contains("date_trunc('day', \"t0\".\"LocalStamp\")", Sql(db, db.Orders.Select(o => o.LocalStamp.Date)));
        Assert.Contains("date_trunc('day', \"t0\".\"PlacedOn\", 'UTC')", Sql(db, db.Orders.Select(o => o.PlacedOn.Date)));
        Assert.Contains(
            "date_trunc('day', \"t0\".\"Stamped\" AT TIME ZONE 'UTC')",
            Sql(db, db.Orders.Select(o => o.Stamped.Date))
        );
        Assert.Contains("EXTRACT(YEAR FROM ", Sql(db, db.Orders.Select(o => o.Day.Year)));
        Assert.Contains("EXTRACT(HOUR FROM ", Sql(db, db.Orders.Select(o => o.At.Hour)));

        IQueryable[] queries =
        [
            db.Orders.Select(o => o.PlacedOn.Year),
            db.Orders.Select(o => o.PlacedOn.Month),
            db.Orders.Select(o => o.PlacedOn.Day),
            db.Orders.Select(o => o.PlacedOn.Hour),
            db.Orders.Select(o => o.PlacedOn.Minute),
            db.Orders.Select(o => o.PlacedOn.Second),
            db.Orders.Select(o => o.PlacedOn.DayOfWeek),
            db.Orders.Select(o => o.PlacedOn.Date),
            db.Orders.Select(o => o.Stamped.Second),
            db.Orders.Select(o => o.Stamped.Date),
            db.Orders.Select(o => o.LocalStamp.Date),
            db.Orders.Select(o => DateOnly.FromDateTime(o.PlacedOn)),
            db.Orders.Select(o => o.Day.DayOfWeek),
            db.Orders.Select(o => o.At.Second),
        ];
        foreach (IQueryable query in queries)
        {
            string sql = Sql(db, query);
            foreach (Match literal in Regex.Matches(sql, "'[^']*'"))
                Assert.Contains(literal.Value, new[] { "'UTC'", "'day'", "'second'", "''" });
        }
    }

    [Fact]
    public async Task a28_a_date_compared_with_a_value_of_the_other_kind_fails_before_a_connection()
    {
        using Led.LedgerContext db = Ledger();
        DateTime utc = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        DateTime wall = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Unspecified);
        Assert.Equal([utc], Statement(db, db.Orders.Where(o => o.PlacedOn.Date == utc).Select(o => o.Id)).Values);
        Assert.Equal([wall], Statement(db, db.Orders.Where(o => o.LocalStamp.Date == wall).Select(o => o.Id)).Values);
        await Refused<ArgumentException>(() => Run(db.Orders.Where(o => o.PlacedOn.Date == wall).Select(o => o.Id)));
        await Refused<ArgumentException>(() => Run(db.Orders.Where(o => o.LocalStamp.Date == utc).Select(o => o.Id)));
        await Refused<ArgumentException>(() => Run(db.Orders.Where(o => o.Stamped.Date == utc).Select(o => o.Id)));
    }

    // ---- A30 ----

    private sealed record Vals(string S, decimal D, int N, int Skip, int Take, DateTime When, int Id);

    private static readonly Vals GoldenVals = new("ab", 12.5m, 18, 3, 5, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), 4);

    private static readonly Vals SentinelVals = new(
        "qzSENTINELzq",
        7654.321m,
        7654321,
        7654322,
        7654323,
        new DateTime(2087, 6, 5, 4, 3, 2, DateTimeKind.Utc),
        7654324
    );

    private static (string Name, Func<Led.LedgerContext, Vals, IQueryable> Build, TerminalOperator Terminal)[] SentinelCases() =>
        [
            (
                "having before",
                (db, v) =>
                    db.Orders.GroupBy(o => o.CustomerId).Where(g => g.Count() > v.N).Select(g => new { g.Key, N = g.Count() }),
                TerminalOperator.ToList
            ),
            (
                "having after",
                (db, v) =>
                    db
                        .Orders.GroupBy(o => o.CustomerId)
                        .Select(g => new { g.Key, T = g.Sum(o => o.Total) })
                        .Where(x => x.T > v.D),
                TerminalOperator.ToList
            ),
            (
                "paged groups",
                (db, v) =>
                    db
                        .Orders.GroupBy(o => o.CustomerId)
                        .Select(g => new { g.Key, T = g.Sum(o => o.Total) })
                        .OrderBy(x => x.T)
                        .Skip(v.Skip)
                        .Take(v.Take),
                TerminalOperator.ToList
            ),
            (
                "key value",
                (db, v) => db.Orders.GroupBy(o => o.Total > v.D).Select(g => new { g.Key, N = g.Count() }),
                TerminalOperator.ToList
            ),
            (
                "filtered count",
                (db, v) => db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Count(o => o.Total > v.D)),
                TerminalOperator.ToList
            ),
            (
                "filtered sum",
                (db, v) => db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Where(o => o.Note == v.S).Sum(o => o.Total)),
                TerminalOperator.ToList
            ),
            (
                "distinct count",
                (db, v) => db.Orders.GroupBy(o => o.CustomerId).Select(g => g.Select(o => o.Note).Distinct().Count()),
                TerminalOperator.ToList
            ),
            ("count groups", (db, v) => db.Orders.GroupBy(o => o.CustomerId).Where(g => g.Count() > v.N), TerminalOperator.Count),
            (
                "union",
                (db, v) =>
                    db
                        .Orders.Where(o => o.Note == v.S)
                        .Select(o => o.Id)
                        .Union(db.Orders.Where(o => o.Total > v.D).Select(o => o.Id)),
                TerminalOperator.ToList
            ),
            (
                "paged union",
                (db, v) =>
                    db
                        .Orders.OrderBy(o => o.Id)
                        .Take(v.Take)
                        .Select(o => o.Id)
                        .Concat(db.Customers.Select(c => c.Id))
                        .OrderBy(x => x),
                TerminalOperator.ToList
            ),
            (
                "intersect",
                (db, v) => db.Orders.Select(o => o.Id).Intersect(db.Customers.Where(c => c.Name == v.S).Select(c => c.Id)),
                TerminalOperator.ToList
            ),
            (
                "exists",
                (db, v) => db.Customers.Where(c => c.Orders.Any(o => o.Total > v.D && o.Note == v.S)).Select(c => c.Id),
                TerminalOperator.ToList
            ),
            (
                "all",
                (db, v) => db.Customers.Where(c => c.Orders.All(o => o.Total > v.D)).Select(c => c.Id),
                TerminalOperator.ToList
            ),
            (
                "count subquery",
                (db, v) => db.Customers.Where(c => c.Orders.Count() > v.N).Select(c => c.Orders.Sum(o => o.Total)),
                TerminalOperator.ToList
            ),
            (
                "contains subquery",
                (db, v) =>
                    db
                        .Orders.Where(o => db.Customers.Where(c => c.Name == v.S).Select(c => (int?)c.Id).Contains(o.CustomerId))
                        .Select(o => o.Id),
                TerminalOperator.ToList
            ),
            (
                "first subquery",
                (db, v) =>
                    db.Customers.Select(c =>
                        c.Orders.Where(o => o.Total > v.D).OrderBy(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault()
                    ),
                TerminalOperator.ToList
            ),
            (
                "single subquery",
                (db, v) => db.Customers.Select(c => c.Orders.Where(o => o.Id == v.Id).Select(o => o.Total).SingleOrDefault()),
                TerminalOperator.ToList
            ),
            (
                "paged select many",
                (db, v) =>
                    db.Customers.SelectMany(c => c.Orders.OrderBy(o => o.PlacedOn).Skip(v.Skip).Take(v.Take)).Select(o => o.Id),
                TerminalOperator.ToList
            ),
            (
                "collection",
                (db, v) =>
                    db.Customers.Select(c => new
                    {
                        c.Name,
                        Orders = c.Orders.Where(o => o.Total > v.D).OrderBy(o => o.Id).Skip(v.Skip).Take(v.Take).ToList(),
                    }),
                TerminalOperator.ToList
            ),
            (
                "latest",
                (db, v) =>
                    db.Customers.Select(c => new
                    {
                        c.Name,
                        Latest = c.Orders.Where(o => o.Note != v.S).OrderByDescending(o => o.PlacedOn).FirstOrDefault(),
                    }),
                TerminalOperator.ToList
            ),
            (
                "per group",
                (db, v) =>
                    db
                        .Orders.GroupBy(o => o.CustomerId)
                        .Select(g => new
                        {
                            g.Key,
                            Top = g.Where(o => o.Total > v.D).OrderByDescending(o => o.Total).Take(v.Take).ToList(),
                        }),
                TerminalOperator.ToList
            ),
            (
                "entity equality",
                (db, v) =>
                {
                    Led.Customer customer = new() { Id = v.Id };
                    return db.Orders.Where(o => o.Customer == customer).Select(o => o.Id);
                },
                TerminalOperator.ToList
            ),
            (
                "date members",
                (db, v) => db.Orders.Where(o => o.PlacedOn.Year == v.N && o.PlacedOn.Date == v.When).Select(o => o.PlacedOn.Hour),
                TerminalOperator.ToList
            ),
            (
                "group by date",
                (db, v) =>
                    db
                        .Orders.GroupBy(o => new { o.PlacedOn.Year, o.PlacedOn.Month })
                        .Select(g => new
                        {
                            g.Key.Year,
                            g.Key.Month,
                            T = g.Sum(o => o.Total),
                        }),
                TerminalOperator.ToList
            ),
            (
                "subquery over groups",
                (db, v) =>
                    db
                        .Orders.GroupBy(o => o.PlacedOn.Year)
                        .Select(g => new { g.Key, Others = db.Orders.Count(o => o.PlacedOn.Year == g.Key && o.Total > v.D) }),
                TerminalOperator.ToList
            ),
        ];

    [Fact]
    public void a30_no_query_value_reaches_the_text_and_only_the_modules_literals_and_identifiers_do()
    {
        using Led.LedgerContext db = Ledger();
        HashSet<string> names =
        [
            .. new[] { typeof(Led.Customer), typeof(Led.Order), typeof(Led.Line), typeof(Rel.Post), typeof(Rel.Tag) }.SelectMany(
                t => t.GetProperties().Select(p => p.Name).Append(t.Name)
            ),
            "PostTag",
        ];
        string[] sentinelTexts =
        [
            SentinelVals.S,
            SentinelVals.D.ToString(CultureInfo.InvariantCulture),
            SentinelVals.N.ToString(CultureInfo.InvariantCulture),
            SentinelVals.Skip.ToString(CultureInfo.InvariantCulture),
            SentinelVals.Take.ToString(CultureInfo.InvariantCulture),
            SentinelVals.Id.ToString(CultureInfo.InvariantCulture),
            "2087",
        ];
        var cases = SentinelCases();
        Assert.True(cases.Length >= 20);
        foreach ((string name, Func<Led.LedgerContext, Vals, IQueryable> build, TerminalOperator terminal) in cases)
        {
            (string golden, object?[] goldenValues) = Statement(db, build(db, GoldenVals), terminal);
            (string sentinel, object?[] sentinelValues) = Statement(db, build(db, SentinelVals), terminal);
            Assert.True(golden == sentinel, $"{name}: the text does not depend on the values:\n{golden}\n{sentinel}");
            foreach (string text in sentinelTexts)
                Assert.False(sentinel.Contains(text, StringComparison.Ordinal), $"{name}: {text} is in {sentinel}");
            string rest = sentinel;
            foreach (Match literal in Regex.Matches(rest, "'[^']*'"))
                Assert.True(
                    literal.Value is "''" or "'UTC'" or "'day'" or "'second'",
                    $"{name}: literal {literal.Value} in {sentinel}"
                );
            rest = Regex.Replace(rest, "'[^']*'", " ");
            foreach (Match identifier in Regex.Matches(rest, "\"([^\"]*)\""))
            {
                string id = identifier.Groups[1].Value;
                Assert.True(
                    names.Contains(id) || Regex.IsMatch(id, "^(t|c)\\d+$") || id == "rn",
                    $"{name}: identifier {id} in {sentinel}"
                );
            }
            rest = Regex.Replace(rest, "\"[^\"]*\"", " ");
            rest = Regex.Replace(rest, "\\$\\d+", " ");
            foreach (Match number in Regex.Matches(rest, "(?<![\\w.])\\d+(\\.\\d+)?(?![\\w.])"))
                Assert.Contains(number.Value, new[] { "0", "1", "2" });
        }
    }

    // ---- A33 ----

    [Fact]
    public void a33_the_readme_samples_equal_their_test_bodies()
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Data", "README.md"));
        List<string[]> fences = [];
        for (int i = 0; i < readme.Length; i++)
        {
            if (!readme[i].TrimStart().StartsWith("```csharp", StringComparison.Ordinal))
                continue;
            int close = Array.FindIndex(readme, i + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
            fences.Add(Unindent(readme[(i + 1)..close]));
        }
        string folder = Path.Combine(root, "tests", "Darkraise.Data.Testing", "Behaviour", "Orm");
        foreach (string name in new[] { "grouping", "subqueries" })
        {
            string[]? body = null;
            foreach (string file in Directory.GetFiles(folder, "*.cs"))
            {
                string[] source = File.ReadAllLines(file);
                int start = Array.FindIndex(source, line => line.Trim() == $"// README:{name}");
                if (start < 0)
                    continue;
                int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
                Assert.True(end > start, $"{file}: README:{name} is not closed");
                body = Unindent(source[(start + 1)..end]);
            }
            Assert.NotNull(body);
            Assert.NotEmpty(body);
            Assert.True(fences.Any(f => f.SequenceEqual(body)), $"no README code block equals the body of README:{name}");
        }
    }

    private static string[] Unindent(string[] lines)
    {
        int indent = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
        string[] result = [.. lines.Select(l => l.Trim().Length == 0 ? "" : l[indent..].TrimEnd())];
        int last = Array.FindLastIndex(result, l => l.Length > 0);
        return result[..(last + 1)];
    }

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "Darkraise", "Darkraise.csproj")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return dir;
    }

    // ---- A34 ----

    [Fact]
    public async Task a34_no_refusal_names_an_epic_and_a_refused_query_caches_no_text()
    {
        using GsLedger db = GsLedger.Offline();
        QueryCache cache = db.GetQueries();
        using GsLedger other = GsLedger.Offline();
        object notACustomer = new Led.Order { Id = 1 };
        IQueryable<Led.Order> theirs = other.Orders;
        IQueryable<Led.Order> none = null!;
        IEnumerable<int> typedWrong = db.Customers.Select(c => c.Id);
        var carried = db.Customers.Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.Id).ToList() });
        Func<Task>[] refusals =
        [
            () => Run(db.Orders.GroupBy(o => o.CustomerId)),
            () => Run(db.Orders.GroupBy(o => o.CustomerId, EqualityComparer<int?>.Default).Select(g => g.Key)),
            () => Run(db.Orders.GroupBy(o => o.Customer!).Select(g => g.Count())),
            () => Run(db.Orders.GroupBy(o => o.CustomerId).Select(g => g.OrderBy(o => o.Total).Take(2).Sum(o => o.Total))),
            () => Run(db.Customers.Select(c => c.Id).Union(new List<int> { 1 })),
            () => Run(db.Customers.Include(c => c.Orders).Union(db.Customers)),
            () => Run(db.Customers.Union(other.Customers)),
            () => Run(db.Orders.Where(o => typedWrong.Contains(o.Id))),
            () => Run(db.Customers.SelectMany(c => c.Orders.OrderBy(o => o.PlacedOn)).Select(o => o.Id)),
            () => Run(db.Customers.SelectMany(c => db.Orders.Where(o => o.CustomerId == c.Id).Take(2)).Select(o => o.Id)),
            () => Run(db.Customers.SelectMany(c => c.Orders.Where(o => o.Total > c.MinTotal).Take(3)).Select(o => o.Id)),
            () => Run(carried.Distinct()),
            () => Run(carried.Where(x => x.Orders.Any())),
            () =>
                Run(
                    db.Orders.OrderBy(o => o.Id)
                        .Take(100)
                        .GroupBy(o => o.CustomerId)
                        .Select(g => new { g.Key, Items = g.ToList() })
                ),
            () => Run(db.Customers.Select(c => c.Orders.Select(o => o.Status).ToList())),
            () => Run(db.Customers.Select(c => new { c.Name, Inner = new { Orders = c.Orders.ToList() } })),
            () => Run(db.Customers.Select(c => c.Orders.Select(o => o.Reference).FirstOrDefault())),
            () => Run(db.Orders.Where(o => o.Customer!.Equals(o)).Select(o => o.Id)),
            () => Run(db.Orders.OrderBy(o => o.Customer)),
            () => Run(db.Orders.Where(o => (object?)o.Customer == notACustomer).Select(o => o.Id)),
        ];
        // A captured query that fails its splice checks is listed as a splice shape, which holds no text (spec 3.7).
        Func<Task>[] capturedRefusals =
        [
            () => Run(db.Customers.Where(c => theirs.Any(o => o.CustomerId == c.Id))),
            () => Run(db.Customers.Where(c => none.Any(o => o.CustomerId == c.Id))),
        ];
        var before = cache.TextsPerShape().Order().ToArray();
        int texts = cache.TextCount;
        List<string> messages = [];
        foreach (Func<Task> refusal in refusals.Concat(capturedRefusals))
        {
            if (ReferenceEquals(refusal, capturedRefusals[0]))
            {
                Assert.Equal(texts, cache.TextCount);
                Assert.Equal(before, cache.TextsPerShape().Order().ToArray());
            }
            try
            {
                await refusal();
                Assert.Fail("a refusal did not throw");
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
            {
                messages.Add(e.Message);
            }
        }
        Assert.Equal(refusals.Length + capturedRefusals.Length, messages.Count);
        foreach (string message in messages)
            Assert.DoesNotMatch(@"(?i)\bepics?\b", message);
        Assert.Equal(texts, cache.TextCount);
        Assert.Equal(before.Where(n => n != 0), cache.TextsPerShape().Where(n => n != 0).Order());
    }

    private static void AssertWrapped(string sql)
    {
        int derived = sql.IndexOf("FROM (SELECT ", StringComparison.Ordinal);
        Assert.True(derived > 0, sql);
        int groupBy = sql.IndexOf(" GROUP BY ", StringComparison.Ordinal);
        int close = sql.IndexOf(") AS \"t", derived, StringComparison.Ordinal);
        Assert.True(groupBy > derived && close > groupBy, "the grouped select is the derived table: " + sql);
        // The subquery compares with a key column of the derived table, not with the ungrouped column.
        Assert.Matches(@"= ""t\d+""\.""c\d+""", sql[..derived] + sql[close..]);
    }
}

// ---- A31: the golden texts of epics 13 to 16, copied from the tests of the merge base (c0ac0c1f6) ----

public sealed class DataGroupingSubqueriesBaselineAcceptance
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private static void Golden<T>(DbContext context, IQueryable<T> query, string sql, params object?[] values)
    {
        (string generated, IReadOnlyList<object?> written) = context.QueryProvider.TranslateForTest(
            query.Expression,
            TerminalOperator.ToList
        );
        Assert.Equal(sql, generated);
        Assert.Equal(values, written);
    }

    [Fact]
    public void a31_the_golden_texts_of_the_earlier_epics_are_unchanged()
    {
        using Rel.ShopContext shop = new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);
        using Rel.BlogContext blog = new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        using Rel.TreeContext tree = new(new DbContextOptionsBuilder<Rel.TreeContext>().UsePostgres(Offline).Options);
        string name = "Ann";
        int id = 3;

        Golden(
            shop,
            shop.Set<Rel.Order>().Where(o => o.Customer.Name == name).Select(o => o.Id),
            "SELECT \"t0\".\"Id\" FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Name\" = $1",
            "Ann"
        );
        Golden(
            shop,
            shop.Set<Rel.Note>().Where(n => n.Customer!.Name == name).Select(n => n.Id),
            "SELECT \"t0\".\"Id\" FROM \"Note\" AS \"t0\" LEFT JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Name\" = $1",
            "Ann"
        );
        Golden(
            shop,
            shop.Set<Rel.Order>()
                .Where(o => o.Customer.Name == name && o.Customer.Id > id)
                .OrderBy(o => o.Customer.Name)
                .Select(o => o.Customer.Name),
            "SELECT \"t1\".\"Name\" FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Name\" = $1 AND \"t1\".\"Id\" > $2 ORDER BY \"t1\".\"Name\"",
            "Ann",
            3
        );
        Golden(
            shop,
            shop.Set<Rel.Line>().Where(l => l.Order.Customer.Name == name).Select(l => l.LineNo),
            "SELECT \"t0\".\"LineNo\" FROM \"Line\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"OrderId\" = \"t1\".\"Id\""
                + " INNER JOIN \"Customer\" AS \"t2\" ON \"t1\".\"CustomerId\" = \"t2\".\"Id\" WHERE \"t2\".\"Name\" = $1",
            "Ann"
        );
        Golden(
            shop,
            shop.Set<Rel.Order>().Skip(1).Where(o => o.Customer.Name == name).Select(o => o.Id),
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"CustomerId\" AS \"c1\", \"t0\".\"PlacedOn\" AS \"c2\","
                + " \"t0\".\"Total\" AS \"c3\" FROM \"Order\" AS \"t0\" OFFSET $1) AS \"t1\""
                + " INNER JOIN \"Customer\" AS \"t2\" ON \"t1\".\"c1\" = \"t2\".\"Id\" WHERE \"t2\".\"Name\" = $2",
            1L,
            "Ann"
        );
        Golden(
            shop,
            shop.Set<Rel.Order>().Include(o => o.Customer).Take(3),
            "SELECT \"t0\".\"Id\", \"t0\".\"CustomerId\", \"t0\".\"PlacedOn\", \"t0\".\"Total\", \"t1\".\"Id\", \"t1\".\"Name\""
                + " FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\" LIMIT $1",
            3L
        );
        Golden(
            blog,
            blog.Set<Rel.Post>().Include(p => p.Tags),
            "SELECT \"t0\".\"Id\", \"t0\".\"Title\", \"t2\".\"Id\", \"t2\".\"Label\", \"t1\".\"PostsId\", \"t1\".\"TagsId\""
                + " FROM \"Post\" AS \"t0\" LEFT JOIN (\"PostTag\" AS \"t1\" INNER JOIN \"Tag\" AS \"t2\" ON \"t1\".\"TagsId\" = \"t2\".\"Id\")"
                + " ON \"t0\".\"Id\" = \"t1\".\"PostsId\" ORDER BY \"t0\".\"Id\", \"t2\".\"Id\""
        );
        Golden(
            tree,
            tree.Set<Rel.Folder>().Join(tree.Set<Rel.Folder>(), a => a.ParentId, b => (int?)b.Id, (a, b) => b.Id),
            "SELECT \"t1\".\"Id\" FROM \"Folder\" AS \"t0\" INNER JOIN \"Folder\" AS \"t1\" ON \"t0\".\"ParentId\" = \"t1\".\"Id\""
        );
    }
}
