#if DATA_DRIVER_POSTGRES
#pragma warning disable CA1304, CA1309, CA1310, CA1311, CA1862 // the oracle compares ordinal strings and the translated side calls the culture members the module maps
using System.Globalization;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

/// <summary>The ledger model under a context type of its own, so that the cache's once-per-shape Warning is this suite's.</summary>
public sealed class GsServerLedger(DbContextOptions<GsServerLedger> options) : DbContext(options)
{
    public DbSet<Led.Customer> Customers => Set<Led.Customer>();

    public DbSet<Led.Order> Orders => Set<Led.Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Led.Customer>().ToTable(nameof(Led.Customer));
        modelBuilder.Entity<Led.Order>().ToTable(nameof(Led.Order));
        modelBuilder.Entity<Led.Order>().HasOne(o => o.Customer).WithMany(c => c.Orders).HasForeignKey(o => o.CustomerId);
        modelBuilder.Entity<Led.Order>().HasOne(o => o.Backup).WithMany().HasForeignKey(o => o.BackupId);
        modelBuilder.Entity<Led.Order>().Property(o => o.LocalStamp).HasColumnType("timestamp");
    }
}

// Acceptance tests of docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md that need a server, written from
// its Acceptance section. Each runs over LedgerOracle's seeded rows and compares the query with the same operators
// applied to the oracle's in-memory rows by LINQ to Objects. No query here builds an anonymous type: the suite also runs
// as a NativeAOT app, so results are positional records.
public static class DataGroupingSubqueriesServerAcceptance
{
    private const string Executed = "Executed (";

    // The warning is claimed once per text in the process, so the rows of two servers take turns and the first logs it.
    private static readonly SemaphoreSlim WarningTurn = new(1, 1);
    private static bool warned;

    private static async Task Rows<T>(
        IEnumerable<T> expected,
        IQueryable<T> query,
        string what,
        CancellationToken cancellation
    ) => LedgerOracle.SameRows(expected, await query.ToListAsync(cancellation).ConfigureAwait(false), what);

    private static async Task Ordered<T>(
        IEnumerable<T> expected,
        IQueryable<T> query,
        string what,
        CancellationToken cancellation
    ) => LedgerOracle.SameOrder(expected, await query.ToListAsync(cancellation).ConfigureAwait(false), what);

    private static string Ids(IEnumerable<Led.Order>? orders) =>
        orders is null ? "null" : "[" + string.Join(",", orders.Select(o => o.Id)) + "]";

    private static string SortedIds(IEnumerable<Led.Order> orders) =>
        "[" + string.Join(",", orders.Select(o => o.Id).Order()) + "]";

    private static decimal Near(decimal value) => Math.Round(value, 6);

    // ---- A1, A2, A3 ----

    public static async Task a1_group_by_aggregates_equal_linq_to_objects(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;

        // A1: one statement of aggregates, the NULL-key group included.
        List<Totals> totals = (
            await db
                .Orders.GroupBy(o => o.CustomerId)
                .Select(g => new Totals(
                    g.Key,
                    g.Count(),
                    g.Sum(o => o.Total),
                    g.Min(o => o.Total),
                    g.Max(o => o.Total),
                    g.Average(o => o.Total)
                ))
                .ToListAsync(cancellation)
                .ConfigureAwait(false)
        )
            .Select(x => x with { Mean = Near(x.Mean) })
            .ToList();
        Check.True(totals.Any(x => x.Key is null), "the group whose key is NULL is returned");
        LedgerOracle.SameRows(
            orders
                .GroupBy(o => o.CustomerId)
                .Select(g => new Totals(
                    g.Key,
                    g.Count(),
                    g.Sum(o => o.Total),
                    g.Min(o => o.Total),
                    g.Max(o => o.Total),
                    Near(g.Average(o => o.Total))
                )),
            totals,
            "count, sum, min, max and average per customer"
        );
    }

    // ---- A2 ----

    public static async Task a2_group_key_shapes_equal_linq_to_objects(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;

        await Rows(
                orders
                    .GroupBy(o => new CustomerYear(o.CustomerId, o.PlacedOn.Year))
                    .Select(g => new CustomerYearCount(g.Key.CustomerId, g.Key.Year, g.Count())),
                db.Orders.GroupBy(o => new CustomerYear(o.CustomerId, o.PlacedOn.Year))
                    .Select(g => new CustomerYearCount(g.Key.CustomerId, g.Key.Year, g.Count())),
                "a composite key of a column and a year",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.GroupBy(o => o.CustomerId, o => o.Total).Select(g => new KeyValue<decimal>(g.Key, g.Sum())),
                db.Orders.GroupBy(o => o.CustomerId, o => o.Total).Select(g => new KeyValue<decimal>(g.Key, g.Sum())),
                "the element selector overload",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.GroupBy(o => o.CustomerId, (k, g) => new KeyCount(k, g.Count())),
                db.Orders.GroupBy(o => o.CustomerId, (k, g) => new KeyCount(k, g.Count())),
                "the result selector overload",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.GroupBy(o => 1).Select(g => new KeyCount(g.Key, g.Count())),
                db.Orders.GroupBy(o => 1).Select(g => new KeyCount(g.Key, g.Count())),
                "a constant key is one group",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.Where(o => o.Customer != null).GroupBy(o => o.Customer!.Name).Select(g => new NameCount(g.Key, g.Count())),
                db.Orders.Where(o => o.Customer != null)
                    .GroupBy(o => o.Customer!.Name)
                    .Select(g => new NameCount(g.Key, g.Count())),
                "a key read through a reference navigation",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A3 ----

    public static async Task a3_filtered_and_distinct_aggregates_equal_linq_to_objects(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        decimal t = 20m;

        await Rows(
                orders
                    .GroupBy(o => o.CustomerId)
                    .Select(g => new Filtered(
                        g.Key,
                        g.Count(o => o.Total > t),
                        g.Where(o => o.Total > t).Sum(o => o.Total),
                        g.Select(o => o.Note).Distinct().Count(),
                        g.Select(o => o.Total).Distinct().Sum()
                    )),
                db.Orders.GroupBy(o => o.CustomerId)
                    .Select(g => new Filtered(
                        g.Key,
                        g.Count(o => o.Total > t),
                        g.Where(o => o.Total > t).Sum(o => o.Total),
                        g.Select(o => o.Note).Distinct().Count(),
                        g.Select(o => o.Total).Distinct().Sum()
                    )),
                "Count(p), Where(p).Sum, Distinct().Count over a nullable column and Distinct().Sum",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A4 ----

    public static async Task a4_having_paging_and_counting_groups(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        int n = 1;
        decimal t = 30m;

        await Rows(
                orders.GroupBy(o => o.CustomerId).Where(g => g.Count() > n).Select(g => new KeyCount(g.Key, g.Count())),
                db.Orders.GroupBy(o => o.CustomerId).Where(g => g.Count() > n).Select(g => new KeyCount(g.Key, g.Count())),
                "Where over the groups is HAVING",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders
                    .GroupBy(o => o.CustomerId)
                    .Select(g => new KeyValue<decimal>(g.Key, g.Sum(o => o.Total)))
                    .Where(x => x.Value > t),
                db.Orders.GroupBy(o => o.CustomerId)
                    .Select(g => new KeyValue<decimal>(g.Key, g.Sum(o => o.Total)))
                    .Where(x => x.Value > t),
                "Where after the grouped Select is HAVING",
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                orders
                    .GroupBy(o => o.CustomerId)
                    .Select(g => new KeyValue<decimal>(g.Key, g.Sum(o => o.Total)))
                    .OrderBy(x => x.Value)
                    .Skip(1)
                    .Take(2),
                db.Orders.GroupBy(o => o.CustomerId)
                    .Select(g => new KeyValue<decimal>(g.Key, g.Sum(o => o.Total)))
                    .OrderBy(x => x.Value)
                    .Skip(1)
                    .Take(2),
                "the groups are paged",
                cancellation
            )
            .ConfigureAwait(false);

        IQueryable<IGrouping<int?, Led.Order>> groups = db.Orders.GroupBy(o => o.CustomerId);
        int expectedGroups = orders.Select(o => o.CustomerId).Distinct().Count();
        Check.Equal(
            expectedGroups,
            await db
                .Orders.GroupBy(o => o.CustomerId)
                .Select(g => new KeyCount(g.Key, g.Count()))
                .CountAsync(cancellation)
                .ConfigureAwait(false),
            "CountAsync after the grouped Select counts the groups"
        );
        Check.Equal(expectedGroups, await groups.CountAsync(cancellation).ConfigureAwait(false), "GroupBy(k).CountAsync()");
        Check.Equal((long)expectedGroups, await groups.LongCountAsync(cancellation).ConfigureAwait(false), "LongCountAsync");
        Check.True(await groups.AnyAsync(cancellation).ConfigureAwait(false), "AnyAsync over the groups");
        Check.Equal(
            orders.GroupBy(o => o.CustomerId).Count(g => g.Count() > 1),
            await groups.Where(g => g.Count() > 1).CountAsync(cancellation).ConfigureAwait(false),
            "the duplicated keys"
        );
    }

    // ---- A6 ----

    public static async Task a6_set_operations_equal_linq_to_objects(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        IReadOnlyList<Led.Customer> customers = oracle.Customers;

        // Scalars with duplicates and NULLs on both sides.
        IEnumerable<int?> leftMem = orders.Where(o => o.Total >= 25m).Select(o => o.CustomerId);
        IEnumerable<int?> rightMem = orders.Where(o => o.Total <= 30m).Select(o => o.CustomerId);
        IQueryable<int?> left = db.Orders.Where(o => o.Total >= 25m).Select(o => o.CustomerId);
        IQueryable<int?> right = db.Orders.Where(o => o.Total <= 30m).Select(o => o.CustomerId);
        await Rows(leftMem.Union(rightMem), left.Union(right), "Union of scalars", cancellation).ConfigureAwait(false);
        await Rows(leftMem.Concat(rightMem), left.Concat(right), "Concat of scalars", cancellation).ConfigureAwait(false);
        await Rows(leftMem.Intersect(rightMem), left.Intersect(right), "Intersect of scalars", cancellation)
            .ConfigureAwait(false);
        await Rows(leftMem.Except(rightMem), left.Except(right), "Except of scalars", cancellation).ConfigureAwait(false);

        // One constructed type.
        await Rows(
                customers
                    .Where(c => c.Id <= 2)
                    .Select(c => new IdName(c.Id, c.Name))
                    .Union(customers.Where(c => c.Id >= 2).Select(c => new IdName(c.Id, c.Name))),
                db.Customers.Where(c => c.Id <= 2)
                    .Select(c => new IdName(c.Id, c.Name))
                    .Union(db.Customers.Where(c => c.Id >= 2).Select(c => new IdName(c.Id, c.Name))),
                "Union of one constructed type",
                cancellation
            )
            .ConfigureAwait(false);

        // Entities.
        IEnumerable<int> expectedIds = customers.Where(c => c.Id <= 2).Union(customers.Where(c => c.Id >= 2)).Select(c => c.Id);
        await Rows(
                expectedIds,
                db.Customers.Where(c => c.Id <= 2).Union(db.Customers.Where(c => c.Id >= 2)).Select(c => c.Id),
                "Union of entities, projected",
                cancellation
            )
            .ConfigureAwait(false);
        List<Led.Customer> unioned = await db
            .Customers.Where(c => c.Id <= 2)
            .Union(db.Customers.Where(c => c.Id >= 2))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(expectedIds, unioned.Select(c => c.Id), "Union of entities");
        Check.True(unioned.All(c => db.Entry(c).State == EntityState.Unchanged), "entities from a Union are tracked");
        List<Led.Customer> concatenated = await db
            .Customers.Where(c => c.Id <= 2)
            .Concat(db.Customers.Where(c => c.Id >= 2))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(5, concatenated.Count, "Concat keeps the customer in both operands twice");
        Check.True(
            ReferenceEquals(concatenated.First(c => c.Id == 2), concatenated.Last(c => c.Id == 2)),
            "an entity read twice is one tracked object per key"
        );

        // An operand that pages keeps its own order and limit.
        await Rows(
                orders
                    .OrderBy(o => o.Id)
                    .Take(2)
                    .Select(o => o.Id)
                    .Union(orders.OrderByDescending(o => o.Id).Take(2).Select(o => o.Id)),
                db.Orders.OrderBy(o => o.Id)
                    .Take(2)
                    .Select(o => o.Id)
                    .Union(db.Orders.OrderByDescending(o => o.Id).Take(2).Select(o => o.Id)),
                "paged operands",
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                orders
                    .OrderBy(o => o.Id)
                    .Take(2)
                    .Select(o => o.Id)
                    .Union(orders.OrderByDescending(o => o.Id).Take(2).Select(o => o.Id))
                    .OrderBy(x => x),
                db.Orders.OrderBy(o => o.Id)
                    .Take(2)
                    .Select(o => o.Id)
                    .Union(db.Orders.OrderByDescending(o => o.Id).Take(2).Select(o => o.Id))
                    .OrderBy(x => x),
                "an ordering after the operation reads the result",
                cancellation
            )
            .ConfigureAwait(false);

        // Include after the operation loads the orders of the result's customers.
        await using Led.LedgerContext included = oracle.Ledger();
        List<Led.Customer> withOrders = await included
            .Customers.Where(c => c.Id <= 2)
            .Union(included.Customers.Where(c => c.Id >= 2 && c.Id <= 3))
            .Include(c => c.Orders)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            customers.Where(c => c.Id <= 3).Select(c => c.Id + ":" + SortedIds(c.Orders)),
            withOrders.Select(c => c.Id + ":" + SortedIds(c.Orders)),
            "Include after a Union loads the orders of the result's customers"
        );

        // A SqlQuery root as an operand tracks nothing.
        await using Led.LedgerContext raw = oracle.Ledger();
        List<Led.Customer> mixed = await raw
            .Customers.Where(c => c.Id <= 2)
            .Union(raw.Database.SqlQueryRaw<Led.Customer>("SELECT * FROM \"Customer\""))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(customers.Select(c => c.Id), mixed.Select(c => c.Id), "Union with a SqlQuery of customers");
        Check.True(mixed.All(c => raw.Entry(c).State == EntityState.Detached), "a SqlQuery operand makes the result untracked");
        await using Led.LedgerContext rawFirst = oracle.Ledger();
        List<Led.Customer> reversed = await rawFirst
            .Database.SqlQueryRaw<Led.Customer>("SELECT * FROM \"Customer\" WHERE \"Id\" <= 2")
            .Union(rawFirst.Customers)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(
            reversed.All(c => rawFirst.Entry(c).State == EntityState.Detached),
            "a SqlQuery as the first operand makes the result untracked"
        );
    }

    // ---- A8 ----

    public static async Task a8_collection_subqueries_in_predicates_and_projections(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        decimal t = 30m;
        int n = 1;

        await Rows(
                customers.Where(c => c.Orders.Any(o => o.Total > t)).Select(c => c.Id),
                db.Customers.Where(c => c.Orders.Any(o => o.Total > t)).Select(c => c.Id),
                "Any",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Where(c => c.Orders.All(o => o.Total > t)).Select(c => c.Id),
                db.Customers.Where(c => c.Orders.All(o => o.Total > t)).Select(c => c.Id),
                "All, true for a customer with no order",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Where(c => c.Orders.Count > n).Select(c => c.Id),
                db.Customers.Where(c => c.Orders.Count() > n).Select(c => c.Id),
                "Count in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Where(c => c.Orders.Sum(o => o.Total) > t).Select(c => c.Id),
                db.Customers.Where(c => c.Orders.Sum(o => o.Total) > t).Select(c => c.Id),
                "Sum in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Where(c => c.Orders.Count > 0 && c.Orders.Max(o => o.Total) > t).Select(c => c.Id),
                db.Customers.Where(c => c.Orders.Max(o => o.Total) > t).Select(c => c.Id),
                "Max in a predicate is false over no order",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<decimal>(c.Id, c.Orders.Sum(o => o.Total))),
                db.Customers.Select(c => new IdValue<decimal>(c.Id, c.Orders.Sum(o => o.Total))),
                "Sum in a projection is 0 for no order",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<int>(c.Id, c.Orders.Count)),
                db.Customers.Select(c => new IdValue<int>(c.Id, c.Orders.Count())),
                "Count in a projection",
                cancellation
            )
            .ConfigureAwait(false);
        List<IdValue<decimal?>> max = await db
            .Customers.Select(c => new IdValue<decimal?>(c.Id, c.Orders.Max(o => (decimal?)o.Total)))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            customers.Select(c => new IdValue<decimal?>(c.Id, c.Orders.Max(o => (decimal?)o.Total))),
            max,
            "Max in a projection is null over no order"
        );
        Check.True(max.Any(x => x.Value is null), "a customer with no order reads a null maximum");

        await Rows(
                customers.Where(c => oracle.Orders.Where(o => o.CustomerId == c.Id).Any(o => o.Total > t)).Select(c => c.Id),
                db.Customers.Where(c => db.Orders.Where(o => o.CustomerId == c.Id).Any(o => o.Total > t)).Select(c => c.Id),
                "Any over a set correlated by a predicate",
                cancellation
            )
            .ConfigureAwait(false);

        // Max, Min and Average over no order into a non-nullable member fail when the row is read.
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () =>
                    await db
                        .Customers.Select(c => new IdValue<decimal>(c.Id, c.Orders.Max(o => o.Total)))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "Max over no order into a non-nullable member"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () =>
                    await db
                        .Customers.Select(c => new IdValue<decimal>(c.Id, c.Orders.Min(o => o.Total)))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "Min over no order into a non-nullable member"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () =>
                    await db
                        .Customers.Select(c => new IdValue<decimal>(c.Id, c.Orders.Average(o => o.Total)))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "Average over no order into a non-nullable member"
            )
            .ConfigureAwait(false);

        // A skip navigation.
        await using JoinOracle joins = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Rel.BlogContext blog = joins.Blog();
        string label = joins.Tags[0].Label;
        await Rows(
                joins.Posts.Where(p => p.Tags.Any(tag => tag.Label == label)).Select(p => p.Id),
                blog.Set<Rel.Post>().Where(p => p.Tags.Any(tag => tag.Label == label)).Select(p => p.Id),
                "Any over a skip navigation",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                joins.Posts.Select(p => new IdValue<int>(p.Id, p.Tags.Count)),
                blog.Set<Rel.Post>().Select(p => new IdValue<int>(p.Id, p.Tags.Count())),
                "Count over a skip navigation",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A9 ----

    public static async Task a9_contains_over_a_subquery_matches_nulls_as_linq_does(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;

        // The subquery yields a NULL (orders with no customer): a NULL CustomerId matches.
        List<int?> withNull = [.. orders.Select(o => o.CustomerId)];
        await Rows(
                orders.Where(o => withNull.Contains(o.CustomerId)).Select(o => o.Id),
                db.Orders.Where(o => db.Orders.Select(x => x.CustomerId).Contains(o.CustomerId)).Select(o => o.Id),
                "Contains over a subquery that yields a NULL",
                cancellation
            )
            .ConfigureAwait(false);
        // The subquery yields no NULL: a NULL CustomerId does not match.
        List<int?> noNull = [.. orders.Where(o => o.Total > 30m && o.CustomerId != null).Select(o => o.CustomerId)];
        IQueryable<int?> ids = db.Orders.Where(o => o.Total > 30m && o.CustomerId != null).Select(o => o.CustomerId);
        List<int> matched = await db
            .Orders.Where(o => ids.Contains(o.CustomerId))
            .Select(o => o.Id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            orders.Where(o => noNull.Contains(o.CustomerId)).Select(o => o.Id),
            matched,
            "Contains over a subquery with no NULL"
        );
        Check.True(!matched.Contains(6), "an order with no customer does not match a subquery without a NULL");

        // Over an array value.
        int[] array = [1, 2, 3];
        await Rows(
                orders.Where(o => array.Contains(o.Id)).Select(o => o.Id),
                db.Orders.Where(o => array.Contains(o.Id)).Select(o => o.Id),
                "Contains over an array value",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A10, A11 ----

    public static async Task a10_first_in_a_subquery(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;

        await Rows(
                customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault()
                )),
                db.Customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault()
                )),
                "FirstOrDefault of a decimal is 0 for no order",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers
                    .Where(c => c.Orders.Count > 0)
                    .Select(c => new IdValue<decimal>(c.Id, c.Orders.OrderBy(o => o.PlacedOn).First().Total)),
                db.Customers.Where(c => c.Orders.Any())
                    .Select(c => new IdValue<decimal>(c.Id, c.Orders.OrderBy(o => o.PlacedOn).First().Total)),
                "First().Total",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<Guid?>(
                    c.Id,
                    c.Orders.OrderBy(o => o.Id).Select(o => (Guid?)o.Reference).FirstOrDefault()
                )),
                db.Customers.Select(c => new IdValue<Guid?>(
                    c.Id,
                    c.Orders.OrderBy(o => o.Id).Select(o => (Guid?)o.Reference).FirstOrDefault()
                )),
                "a nullable Guid is null for no order",
                cancellation
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () =>
                    await db
                        .Customers.Where(c => c.Id == 3)
                        .Select(c => new IdValue<decimal>(c.Id, c.Orders.OrderBy(o => o.Id).First().Total))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "First() over no row read into a non-nullable member"
            )
            .ConfigureAwait(false);
    }

    // ---- A11 ----

    public static async Task a11_single_in_a_subquery_fails_with_21000_on_a_second_row(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        List<IdValue<decimal>> single = await db
            .Customers.Where(c => c.Id == 2)
            .Select(c => new IdValue<decimal>(c.Id, c.Orders.Select(o => o.Total).Single()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows([new IdValue<decimal>(2, 12m)], single, "Single for a customer with one order");
        DatabaseException failure = await Check
            .ThrowsAsync<DatabaseException>(
                async () =>
                    await db
                        .Customers.Where(c => c.Id == 4)
                        .Select(c => new IdValue<decimal>(c.Id, c.Orders.Select(o => o.Total).Single()))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "Single for a customer with two orders"
            )
            .ConfigureAwait(false);
        Check.Equal("21000", SqlStateOf(failure), "the server's SQLSTATE of a second row");
        LedgerOracle.SameRows(
            [new IdValue<decimal>(3, 0m)],
            await db
                .Customers.Where(c => c.Id == 3)
                .Select(c => new IdValue<decimal>(c.Id, c.Orders.Select(o => o.Total).SingleOrDefault()))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "SingleOrDefault over no order yields 0"
        );
    }

    private static string? SqlStateOf(Exception? exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
            if (e is DatabaseServerException server)
                return server.SqlState;
        return null;
    }

    // ---- A12 ----

    public static async Task a12_subqueries_that_page_distinct_join_group_or_combine(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;

        await Rows(
                customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2).Sum(o => o.Total)
                )),
                db.Customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2).Sum(o => o.Total)
                )),
                "Sum over a paged sequence",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<int>(c.Id, c.Orders.Select(o => o.Status).Distinct().Count())),
                db.Customers.Select(c => new IdValue<int>(c.Id, c.Orders.Select(o => o.Status).Distinct().Count())),
                "Count of distinct statuses",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<int>(c.Id, c.Orders.Select(o => o.Note).Distinct().Count())),
                db.Customers.Select(c => new IdValue<int>(c.Id, c.Orders.Select(o => o.Note).Distinct().Count())),
                "Count of distinct nullable notes",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<int>(c.Id, c.Orders.Count(o => o.Backup != null && o.Backup.Name == "Ann"))),
                db.Customers.Select(c => new IdValue<int>(c.Id, c.Orders.Count(o => o.Backup!.Name == "Ann"))),
                "Count over a predicate that joins",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<int>(c.Id, c.Orders.GroupBy(o => o.Status).Count())),
                db.Customers.Select(c => new IdValue<int>(c.Id, c.Orders.GroupBy(o => o.Status).Count())),
                "Count of the groups of a sequence",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Select(c => new IdValue<int>(
                    c.Id,
                    c.Orders.Select(o => o.Id).Union(c.Orders.Select(o => o.Id + 100)).Count()
                )),
                db.Customers.Select(c => new IdValue<int>(
                    c.Id,
                    c.Orders.Select(o => o.Id).Union(c.Orders.Select(o => o.Id + 100)).Count()
                )),
                "Count over a set operation",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A13 ----

    public static async Task a13_group_join_groups_reduced_in_the_result_selector(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> orders = oracle.Orders;

        await Rows(
                customers.GroupJoin(
                    orders,
                    c => c.Id,
                    o => o.CustomerId,
                    (c, g) => new NameTotals(c.Name, g.Count(), g.Sum(o => o.Total))
                ),
                db.Customers.GroupJoin(
                    db.Orders,
                    c => c.Id,
                    o => o.CustomerId,
                    (c, g) => new NameTotals(c.Name, g.Count(), g.Sum(o => o.Total))
                ),
                "GroupJoin with aggregates of the group",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers
                    .GroupJoin(orders, c => c.Id, o => o.CustomerId, (c, g) => new GroupCarry(c, g))
                    .Where(x => x.G.Any())
                    .Select(x => x.C.Id),
                db.Customers.GroupJoin(db.Orders, c => c.Id, o => o.CustomerId, (c, g) => new GroupCarry(c, g))
                    .Where(x => x.G.Any())
                    .Select(x => x.C.Id),
                "a group carried in a projection and reduced later",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A14 ----

    public static async Task a14_captured_queries_equal_linq_to_objects(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> orders = oracle.Orders;

        DateTime since = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IQueryable<Led.Order> recent = db.Orders.Where(o => o.PlacedOn > since);
        IQueryable<int> query = db.Customers.Where(c => recent.Any(o => o.CustomerId == c.Id)).Select(c => c.Id);
        await Rows(
                customers.Where(c => orders.Where(o => o.PlacedOn > since).Any(o => o.CustomerId == c.Id)).Select(c => c.Id),
                query,
                "a captured query in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        since = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        await Rows(
                customers.Where(c => orders.Where(o => o.PlacedOn > since).Any(o => o.CustomerId == c.Id)).Select(c => c.Id),
                query,
                "the second execution with another value",
                cancellation
            )
            .ConfigureAwait(false);

        decimal big = 20m;
        IQueryable<Led.Order> large = db.Orders.Where(o => o.Total > big && recent.Any(r => r.Id == o.Id));
        await Rows(
                customers
                    .Where(c =>
                        orders
                            .Where(o => o.Total > big && orders.Where(r => r.PlacedOn > since).Any(r => r.Id == o.Id))
                            .Any(o => o.CustomerId == c.Id)
                    )
                    .Select(c => c.Id),
                db.Customers.Where(c => large.Any(o => o.CustomerId == c.Id)).Select(c => c.Id),
                "a captured query that captures a query",
                cancellation
            )
            .ConfigureAwait(false);

        decimal t = 10m;
        IQueryable<int> composed = db
            .Customers.Where(c => recent.Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))
            .Select(c => c.Id);
        await Rows(
                customers
                    .Where(c => orders.Where(o => o.PlacedOn > since).Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))
                    .Select(c => c.Id),
                composed,
                "operators composed on a captured query inside the lambda",
                cancellation
            )
            .ConfigureAwait(false);
        t = 40m;
        await Rows(
                customers
                    .Where(c => orders.Where(o => o.PlacedOn > since).Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))
                    .Select(c => c.Id),
                composed,
                "the same composed query with another value",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A16 ----

    public static async Task a16_paged_select_many_inners(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        int take = 2;
        int skip = 1;

        await Rows(
                customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(take)).Select(o => o.Id),
                db.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(take)).Select(o => o.Id),
                "SelectMany over the latest two orders",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Skip(skip).Take(take)).Select(o => o.Id),
                db.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Skip(skip).Take(take)).Select(o => o.Id),
                "SelectMany with Skip and Take",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.SelectMany(
                    c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(take).DefaultIfEmpty(),
                    (c, o) => new IdValue<int?>(c.Id, o != null ? o.Id : null)
                ),
                db.Customers.SelectMany(
                    c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(take).DefaultIfEmpty(),
                    (c, o) => new IdValue<int?>(c.Id, o != null ? o.Id : null)
                ),
                "SelectMany with DefaultIfEmpty keeps the customer with no order",
                cancellation
            )
            .ConfigureAwait(false);

        await using JoinOracle joins = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Rel.BlogContext blog = joins.Blog();
        await Rows(
                joins.Posts.SelectMany(p => p.Tags.OrderBy(tag => tag.Label).Take(take)).Select(tag => tag.Id),
                blog.Set<Rel.Post>().SelectMany(p => p.Tags.OrderBy(tag => tag.Label).Take(take)).Select(tag => tag.Id),
                "SelectMany over a skip navigation",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A18, A19, A20, A21, A22 ----

    public static async Task a18_collections_in_a_projection_in_one_statement(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new CountingLog();
        await using Led.LedgerContext db = oracle.Ledger(log);
        IReadOnlyList<Led.Customer> customers = oracle.Customers;

        IQueryable<NameOrdersTotals> projected = db
            .Customers.OrderBy(c => c.Name)
            .Select(c => new NameOrdersTotals(
                c.Name,
                c.Orders.OrderBy(o => o.PlacedOn).ToList(),
                c.Orders.Select(o => o.Total).ToArray()
            ));
        List<string> expected =
        [
            .. customers
                .OrderBy(c => c.Name, StringComparer.Ordinal)
                .Select(c =>
                    c.Name + "|" + Ids(c.Orders.OrderBy(o => o.PlacedOn)) + "|" + string.Join(",", c.Orders.Select(o => o.Total))
                ),
        ];
        static string Text(NameOrdersTotals x) => x.Name + "|" + Ids(x.Orders) + "|" + string.Join(",", x.Totals);

        await WarningTurn.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            int before = log.Statements;
            List<NameOrdersTotals> listed = await projected.ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(before + 1, log.Statements, "the two collections are read in one statement");
            List<NameOrdersTotals> again = await projected.ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(warned ? 0 : 1, log.Warnings, "the multiple-collection Warning once after two executions");
            List<NameOrdersTotals> streamed = [];
            await foreach (
                NameOrdersTotals x in projected.AsAsyncEnumerable().WithCancellation(cancellation).ConfigureAwait(false)
            )
                streamed.Add(x);
            warned = true;

            LedgerOracle.SameOrder(expected, listed.Select(Text), "one result per customer in name order, each element once");
            LedgerOracle.SameOrder(expected, again.Select(Text), "the second execution");
            LedgerOracle.SameOrder(expected, streamed.Select(Text), "AsAsyncEnumerable yields the same results");
            NameOrdersTotals none = listed.Single(x => x.Name == "Cid");
            Check.True(
                none.Orders.Count == 0 && none.Totals.Length == 0,
                "an empty list and an empty array for a customer with no order"
            );
        }
        finally
        {
            WarningTurn.Release();
        }
    }

    public static async Task a19_collections_in_a_projection_kinds(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        decimal t = 20m;

        // A19: the navigation's own collection type.
        List<List<Led.Order>> whole = await db
            .Customers.OrderBy(c => c.Id)
            .Select(c => c.Orders)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameOrder(
            customers.OrderBy(c => c.Id).Select(c => SortedIds(c.Orders)),
            whole.Select(SortedIds),
            "Select(c => c.Orders) yields each customer's orders"
        );
        Check.True(whole.All(x => x.GetType() == typeof(List<Led.Order>)), "the lists are the navigation's collection type");

        List<IEnumerable<string?>> notes = await db
            .Customers.OrderBy(c => c.Id)
            .Select(c => c.Orders.Where(o => o.Total > t).Select(o => o.Note))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        static string NoteText(IEnumerable<string?> xs) =>
            "[" + string.Join(",", xs.Select(x => x ?? "<null>").Order(StringComparer.Ordinal)) + "]";
        LedgerOracle.SameOrder(
            customers.OrderBy(c => c.Id).Select(c => NoteText(c.Orders.Where(o => o.Total > t).Select(o => o.Note))),
            notes.Select(NoteText),
            "lists that hold a null for an order whose note is NULL, and an empty list for a customer with none"
        );
        Check.True(notes.Any(x => x.Any(n => n is null)), "a null element is read");

        List<List<Led.Order>> pagedCollections = await db
            .Customers.OrderBy(c => c.Id)
            .Select(c => c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2).ToList())
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameOrder(
            customers.OrderBy(c => c.Id).Select(c => Ids(c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2))),
            pagedCollections.Select(x => Ids(x)),
            "a paged collection"
        );

        List<NameOrders> firstThree = await db
            .Customers.OrderBy(c => c.Id)
            .Take(3)
            .Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameOrder(
            customers.OrderBy(c => c.Id).Take(3).Select(c => c.Name + Ids(c.Orders.OrderBy(o => o.Id))),
            firstThree.Select(x => x.Name + Ids(x.Orders)),
            "Take(3) before the Select keeps the same three customers with their whole collections"
        );
        NameOrders first = await db
            .Customers.OrderBy(c => c.Id)
            .Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()))
            .FirstAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            customers[0].Name + Ids(customers[0].Orders.OrderBy(o => o.Id)),
            first.Name + Ids(first.Orders),
            "FirstAsync returns the first customer's whole result"
        );

        string n = "Ann";
        List<List<string>> viaReference = await db
            .Customers.OrderBy(c => c.Id)
            .Select(c => c.Orders.Where(o => o.Backup!.Name == n).Select(o => o.Backup!.Name).ToList())
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameOrder(
            customers.OrderBy(c => c.Id).Select(c => c.Orders.Count(o => o.Backup?.Name == n)),
            viaReference.Select(x => x.Count),
            "a collection whose Where and Select read a reference navigation"
        );
        Check.True(viaReference.SelectMany(x => x).All(x => x == n), "the projected names are the backup's");

        List<NameOrders> distinctRoot = await db
            .Orders.Where(o => o.CustomerId != null)
            .Select(o => o.Customer!)
            .Distinct()
            .Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            customers.Where(c => c.Orders.Count > 0).Select(c => c.Name + Ids(c.Orders.OrderBy(o => o.Id))),
            distinctRoot.Select(x => x.Name + Ids(x.Orders)),
            "a collection projected from a Distinct() root, each distinct root once"
        );
    }

    // ---- A20 ----

    public static async Task a20_collections_in_a_projection_tracking(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;

        await using Led.LedgerContext tracked = oracle.Ledger();
        List<PairLists> pairs = await tracked
            .Customers.Select(c => new PairLists(
                c.Orders.OrderBy(o => o.Id).ToList(),
                c.Orders.OrderByDescending(o => o.Id).ToList()
            ))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        foreach (PairLists pair in pairs)
        {
            Check.True(
                pair.First.All(o => tracked.Entry(o).State == EntityState.Unchanged),
                "the orders in projected collections are tracked"
            );
            Check.True(
                pair.First.All(o => ReferenceEquals(o, pair.Second.Single(x => x.Id == o.Id))),
                "one object per key across the result"
            );
        }
        await using Led.LedgerContext loaded = oracle.Ledger();
        List<CustomerOrders> withCustomer = await loaded
            .Customers.Select(c => new CustomerOrders(c, c.Orders.OrderBy(o => o.Id).ToList()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(
            withCustomer.All(x => !loaded.Entry(x.C).Collection(c => c.Orders).IsLoaded),
            "no navigation is marked loaded by a projected collection"
        );
        await using Led.LedgerContext untracked = oracle.Ledger();
        List<NameOrders> detached = await untracked
            .Customers.Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()))
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(detached.Count == customers.Count, "AsNoTracking after a Select that holds a collection translates");
        Check.True(
            detached.SelectMany(x => x.Orders).All(o => untracked.Entry(o).State == EntityState.Detached),
            "under AsNoTracking the context tracks nothing"
        );
        await using Led.LedgerContext outer = oracle.Ledger();
        IQueryable<Led.Order> noTracking = outer.Orders.AsNoTracking().Where(o => o.Total > 1m);
        List<Led.Customer> outerCustomers = await outer
            .Customers.Where(c => noTracking.Any(o => o.CustomerId == c.Id))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(outerCustomers.Count > 0, "the outer query returns customers");
        Check.True(
            outerCustomers.All(c => outer.Entry(c).State == EntityState.Detached),
            "a captured AsNoTracking query makes the outer entities untracked"
        );
    }

    public static async Task a21_one_element_of_a_collection_in_a_projection(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new CountingLog();
        await using Led.LedgerContext db = oracle.Ledger(log);
        IReadOnlyList<Led.Customer> customers = oracle.Customers;

        int before = log.Statements;
        List<NameLatest> latest = await db
            .Customers.Select(c => new NameLatest(c.Name, c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(before + 1, log.Statements, "the latest order is read in one statement");
        LedgerOracle.SameRows(
            customers.Select(c =>
                c.Name
                + ":"
                + (
                    c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault()?.Id.ToString(CultureInfo.InvariantCulture)
                    ?? "null"
                )
            ),
            latest.Select(x => x.Name + ":" + (x.Latest?.Id.ToString(CultureInfo.InvariantCulture) ?? "null")),
            "FirstOrDefault of a collection, null for a customer with none"
        );
        List<NameLatest> firstOf = await db
            .Customers.Select(c => new NameLatest(c.Name, c.Orders.OrderByDescending(o => o.PlacedOn).First()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(firstOf.Single(x => x.Name == "Cid").Latest is null, "First() yields null for a customer with no order");
        LedgerOracle.SameRows(
            latest.Select(x => x.Name + ":" + (x.Latest?.Id.ToString(CultureInfo.InvariantCulture) ?? "null")),
            firstOf.Select(x => x.Name + ":" + (x.Latest?.Id.ToString(CultureInfo.InvariantCulture) ?? "null")),
            "First() yields what FirstOrDefault() does"
        );
    }

    // ---- A22 ----

    public static async Task a22_operators_after_a_collection_select(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        string name = "Ann";
        IQueryable<NameOrders> carried = db.Customers.Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()));
        List<OrdersUpper> page = await carried
            .Where(x => x.Name != name)
            .OrderBy(x => x.Name)
            .Skip(1)
            .Take(2)
            .Select(x => new OrdersUpper(x.Orders, x.Name.ToUpper()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameOrder(
            customers
                .Where(c => c.Name != name)
                .OrderBy(c => c.Name, StringComparer.Ordinal)
                .Skip(1)
                .Take(2)
                .Select(c => c.Name.ToUpper() + Ids(c.Orders.OrderBy(o => o.Id))),
            page.Select(x => x.Upper + Ids(x.Orders)),
            "the page holds two results with their whole collections"
        );
        Check.Equal(customers.Count, await carried.CountAsync(cancellation).ConfigureAwait(false), "CountAsync counts customers");
    }

    // ---- A23 ----

    public static async Task a23_top_n_per_group_in_one_statement(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new CountingLog();
        await using Led.LedgerContext db = oracle.Ledger(log);
        IReadOnlyList<Led.Order> orders = oracle.Orders;

        int before = log.Statements;
        List<TopPerGroup<int?>> byCustomer = await db
            .Orders.GroupBy(o => o.CustomerId)
            .Select(g => new TopPerGroup<int?>(
                g.Key,
                g.Count(),
                g.OrderByDescending(o => o.Total).Take(2).ToList(),
                g.OrderByDescending(o => o.Total).First(),
                g.OrderByDescending(o => o.Total).First().Total
            ))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(before + 1, log.Statements, "top-N per group is one statement");
        static string Text<TKey>(TopPerGroup<TKey> x) => $"{x.Key}|{x.N}|{Ids(x.Top)}|{x.Best.Id}|{x.BestTotal}";
        LedgerOracle.SameRows(
            orders
                .GroupBy(o => o.CustomerId)
                .Select(g => new TopPerGroup<int?>(
                    g.Key,
                    g.Count(),
                    g.OrderByDescending(o => o.Total).Take(2).ToList(),
                    g.OrderByDescending(o => o.Total).First(),
                    g.OrderByDescending(o => o.Total).First().Total
                ))
                .Select(Text),
            byCustomer.Select(Text),
            "top two, best and best total per customer, the NULL-key group included"
        );
        Check.True(byCustomer.Any(x => x.Key is null), "the NULL-key group is returned");

        List<TopPerGroup<int>> byYear = await db
            .Orders.GroupBy(o => o.PlacedOn.Year)
            .Select(g => new TopPerGroup<int>(
                g.Key,
                g.Count(),
                g.OrderByDescending(o => o.Total).Take(2).ToList(),
                g.OrderByDescending(o => o.Total).First(),
                g.OrderByDescending(o => o.Total).First().Total
            ))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            orders
                .GroupBy(o => o.PlacedOn.Year)
                .Select(g => new TopPerGroup<int>(
                    g.Key,
                    g.Count(),
                    g.OrderByDescending(o => o.Total).Take(2).ToList(),
                    g.OrderByDescending(o => o.Total).First(),
                    g.OrderByDescending(o => o.Total).First().Total
                ))
                .Select(Text),
            byYear.Select(Text),
            "the same with a key that is an expression"
        );
    }

    // ---- A24 ----

    public static async Task a24_a_paged_group_source_is_refused_for_elements_and_counts_for_aggregates(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        await Check
            .ThrowsAsync<NotSupportedException>(
                async () =>
                    await db
                        .Orders.OrderBy(o => o.Id)
                        .Take(100)
                        .GroupBy(o => o.CustomerId)
                        .Select(g => new KeyItems(g.Key, g.ToList()))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "per-group elements over a paged source"
            )
            .ConfigureAwait(false);
        await Rows(
                oracle.Orders.OrderBy(o => o.Id).Take(5).GroupBy(o => o.CustomerId).Select(g => new KeyCount(g.Key, g.Count())),
                db.Orders.OrderBy(o => o.Id).Take(5).GroupBy(o => o.CustomerId).Select(g => new KeyCount(g.Key, g.Count())),
                "key and count over a paged source translate",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A26 ----

    public static async Task a26_entity_equality_compares_keys(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        IReadOnlyList<Led.Customer> customers = oracle.Customers;

        Led.Customer tracked = await db.Customers.FirstAsync(c => c.Id == 1, cancellation).ConfigureAwait(false);
        Led.Customer detached = new() { Id = 2, Name = "Bob" };
        Led.Customer? none = null;
        await Rows(
                orders.Where(o => o.CustomerId == 1).Select(o => o.Id),
                db.Orders.Where(o => o.Customer == tracked).Select(o => o.Id),
                "== a tracked customer",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.Where(o => o.CustomerId == 2).Select(o => o.Id),
                db.Orders.Where(o => o.Customer == detached).Select(o => o.Id),
                "== a detached customer",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.Where(o => o.Customer == none).Select(o => o.Id),
                db.Orders.Where(o => o.Customer == none).Select(o => o.Id),
                "== a null customer",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.Where(o => o.Customer == o.Backup).Select(o => o.Id),
                db.Orders.Where(o => o.Customer == o.Backup).Select(o => o.Id),
                "== between two navigations, two absent entities equal",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.Where(o => o.Customer != o.Backup).Select(o => o.Id),
                db.Orders.Where(o => o.Customer != o.Backup).Select(o => o.Id),
                "!= between two navigations",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.Where(o => Equals(o.Customer, o.Backup)).Select(o => o.Id),
                db.Orders.Where(o => o.Customer!.Equals(o.Backup)).Select(o => o.Id),
                "Equals between two navigations",
                cancellation
            )
            .ConfigureAwait(false);

        Led.Order wanted = new() { Id = 3 };
        await Rows(
                customers.Where(c => c.Orders.Any(o => o.Id == 3)).Select(c => c.Id),
                db.Customers.Where(c => c.Orders.Contains(wanted)).Select(c => c.Id),
                "Contains over a collection navigation",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                customers.Where(c => orders.Any(o => o.Total > 20m && o.CustomerId == c.Id && o.Id == 3)).Select(c => c.Id),
                db.Customers.Where(c => db.Orders.Where(o => o.Total > 20m && o.CustomerId == c.Id).Contains(wanted))
                    .Select(c => c.Id),
                "Contains over a set",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A28 ----

    public static async Task a28_date_and_time_members_under_a_non_utc_session_zone(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        await using IDbContextTransaction transaction = await db
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh'", cancellation).ConfigureAwait(false);

        List<Led.Order> read = await db.Orders.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        List<StampParts> placed = await db
            .Orders.Select(o => new StampParts(
                o.Id,
                o.PlacedOn.Year,
                o.PlacedOn.Month,
                o.PlacedOn.Day,
                o.PlacedOn.DayOfYear,
                o.PlacedOn.DayOfWeek,
                o.PlacedOn.Hour,
                o.PlacedOn.Minute,
                o.PlacedOn.Second,
                o.PlacedOn.Date
            ))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            read.Select(o => new StampParts(
                o.Id,
                o.PlacedOn.Year,
                o.PlacedOn.Month,
                o.PlacedOn.Day,
                o.PlacedOn.DayOfYear,
                o.PlacedOn.DayOfWeek,
                o.PlacedOn.Hour,
                o.PlacedOn.Minute,
                o.PlacedOn.Second,
                o.PlacedOn.Date
            )),
            placed,
            "the members of a timestamp with time zone read as DateTime"
        );
        Check.True(placed.Any(x => x.DayOfWeek == DayOfWeek.Sunday), "a Sunday reads back as DayOfWeek.Sunday");

        LedgerOracle.SameRows(
            read.Select(o => new StampParts(
                o.Id,
                o.LocalStamp.Year,
                o.LocalStamp.Month,
                o.LocalStamp.Day,
                o.LocalStamp.DayOfYear,
                o.LocalStamp.DayOfWeek,
                o.LocalStamp.Hour,
                o.LocalStamp.Minute,
                o.LocalStamp.Second,
                o.LocalStamp.Date
            )),
            await db
                .Orders.Select(o => new StampParts(
                    o.Id,
                    o.LocalStamp.Year,
                    o.LocalStamp.Month,
                    o.LocalStamp.Day,
                    o.LocalStamp.DayOfYear,
                    o.LocalStamp.DayOfWeek,
                    o.LocalStamp.Hour,
                    o.LocalStamp.Minute,
                    o.LocalStamp.Second,
                    o.LocalStamp.Date
                ))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a timestamp"
        );
        LedgerOracle.SameRows(
            read.Select(o => new StampParts(
                o.Id,
                o.Stamped.Year,
                o.Stamped.Month,
                o.Stamped.Day,
                o.Stamped.DayOfYear,
                o.Stamped.DayOfWeek,
                o.Stamped.Hour,
                o.Stamped.Minute,
                o.Stamped.Second,
                o.Stamped.Date
            )),
            await db
                .Orders.Select(o => new StampParts(
                    o.Id,
                    o.Stamped.Year,
                    o.Stamped.Month,
                    o.Stamped.Day,
                    o.Stamped.DayOfYear,
                    o.Stamped.DayOfWeek,
                    o.Stamped.Hour,
                    o.Stamped.Minute,
                    o.Stamped.Second,
                    o.Stamped.Date
                ))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a timestamp with time zone read as DateTimeOffset"
        );
        LedgerOracle.SameRows(
            read.Select(o => new DayParts(o.Id, o.Day.Year, o.Day.Month, o.Day.Day, o.Day.DayOfYear, o.Day.DayOfWeek)),
            await db
                .Orders.Select(o => new DayParts(o.Id, o.Day.Year, o.Day.Month, o.Day.Day, o.Day.DayOfYear, o.Day.DayOfWeek))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a date"
        );
        LedgerOracle.SameRows(
            read.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second)),
            await db
                .Orders.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the members of a time"
        );

        // Date compared with a value of the kind the result's store type takes.
        DateTime utcDay = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        await Rows(
                read.Where(o => o.PlacedOn.Date == utcDay).Select(o => o.Id),
                db.Orders.Where(o => o.PlacedOn.Date == utcDay).Select(o => o.Id),
                "PlacedOn.Date against a UTC value",
                cancellation
            )
            .ConfigureAwait(false);
        DateTime wallDay = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Unspecified);
        await Rows(
                read.Where(o => o.LocalStamp.Date == wallDay).Select(o => o.Id),
                db.Orders.Where(o => o.LocalStamp.Date == wallDay).Select(o => o.Id),
                "LocalStamp.Date against an unspecified value",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                read.Where(o => o.Stamped.Date == wallDay).Select(o => o.Id),
                db.Orders.Where(o => o.Stamped.Date == wallDay).Select(o => o.Id),
                "Stamped.Date against an unspecified value",
                cancellation
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentException>(
                async () =>
                    await db
                        .Orders.Where(o => o.PlacedOn.Date == wallDay)
                        .Select(o => o.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "PlacedOn.Date against a value of the other kind"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentException>(
                async () =>
                    await db
                        .Orders.Where(o => o.LocalStamp.Date == utcDay)
                        .Select(o => o.Id)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                "LocalStamp.Date against a value of the other kind"
            )
            .ConfigureAwait(false);
    }

    // ---- A29 ----

    public static async Task a29_groups_by_date_parts(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        await Rows(
                orders
                    .GroupBy(o => new YearMonth(o.PlacedOn.Year, o.PlacedOn.Month))
                    .Select(g => new YearMonthTotal(g.Key.Year, g.Key.Month, g.Sum(o => o.Total))),
                db.Orders.GroupBy(o => new YearMonth(o.PlacedOn.Year, o.PlacedOn.Month))
                    .Select(g => new YearMonthTotal(g.Key.Year, g.Key.Month, g.Sum(o => o.Total))),
                "orders per year and month",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders.GroupBy(o => o.PlacedOn.Date).Select(g => new DateCount(g.Key, g.Count())),
                db.Orders.GroupBy(o => o.PlacedOn.Date).Select(g => new DateCount(g.Key, g.Count())),
                "orders per date",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---- A35 ----

    public static async Task a35_a_subquery_over_the_groups_of_a_grouped_select(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext db = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        int n = 2;
        await Rows(
                orders
                    .GroupBy(o => o.PlacedOn.Year)
                    .Select(g => new YearCounts(g.Key, g.Count(), orders.Count(o => o.PlacedOn.Year == g.Key))),
                db.Orders.GroupBy(o => o.PlacedOn.Year)
                    .Select(g => new YearCounts(g.Key, g.Count(), db.Orders.Count(o => o.PlacedOn.Year == g.Key))),
                "a subquery in the select over the groups",
                cancellation
            )
            .ConfigureAwait(false);
        await Rows(
                orders
                    .GroupBy(o => o.PlacedOn.Year)
                    .Where(g => orders.Count(o => o.PlacedOn.Year == g.Key) > n)
                    .Select(g => g.Key),
                db.Orders.GroupBy(o => o.PlacedOn.Year)
                    .Where(g => db.Orders.Count(o => o.PlacedOn.Year == g.Key) > n)
                    .Select(g => g.Key),
                "a subquery in a Where over the groups",
                cancellation
            )
            .ConfigureAwait(false);
    }

    private sealed record Totals(int? Key, int N, decimal Total, decimal Low, decimal High, decimal Mean);

    private sealed record KeyCount(int? Key, int N);

    private sealed record KeyValue<T>(int? Key, T Value);

    private sealed record IdValue<T>(int Id, T Value);

    private sealed record CustomerYear(int? CustomerId, int Year);

    private sealed record CustomerYearCount(int? CustomerId, int Year, int N);

    private sealed record NameCount(string? Name, int N);

    private sealed record Filtered(int? Key, int Big, decimal BigSum, int Notes, decimal DistinctSum);

    private sealed record IdName(int Id, string Name);

    private sealed record NameTotals(string Name, int N, decimal Total);

    private sealed record GroupCarry(Led.Customer C, IEnumerable<Led.Order> G);

    private sealed record NameOrders(string Name, List<Led.Order> Orders);

    private sealed record NameOrdersTotals(string Name, List<Led.Order> Orders, decimal[] Totals);

    private sealed record NameLatest(string Name, Led.Order? Latest);

    private sealed record OrdersUpper(List<Led.Order> Orders, string Upper);

    private sealed record TopPerGroup<TKey>(TKey Key, int N, List<Led.Order> Top, Led.Order Best, decimal BestTotal);

    private sealed record KeyItems(int? Key, List<Led.Order> Items);

    private sealed record PairLists(List<Led.Order> First, List<Led.Order> Second);

    private sealed record CustomerOrders(Led.Customer C, List<Led.Order> Orders);

    private sealed record YearMonth(int Year, int Month);

    private sealed record YearMonthTotal(int Year, int Month, decimal Total);

    private sealed record DateCount(DateTime Date, int N);

    private sealed record YearCounts(int Key, int N, int Others);

    private sealed record StampParts(
        int Id,
        int Year,
        int Month,
        int Day,
        int DayOfYear,
        DayOfWeek DayOfWeek,
        int Hour,
        int Minute,
        int Second,
        DateTime Date
    );

    private sealed record DayParts(int Id, int Year, int Month, int Day, int DayOfYear, DayOfWeek DayOfWeek);

    private sealed record TimeParts(int Id, int Hour, int Minute, int Second);

    // The statements a context sends and the warnings it logs.
    private sealed class CountingLog : ISimpleLogger
    {
        private readonly List<(LogLevel Level, string Message)> lines = [];

        public int Statements
        {
            get
            {
                lock (lines)
                    return lines.Count(l =>
                        l.Level == LogLevel.Information && l.Message.StartsWith(Executed, StringComparison.Ordinal)
                    );
            }
        }

        public int Warnings
        {
            get
            {
                lock (lines)
                    return lines.Count(l => l.Level == LogLevel.Warning);
            }
        }

        public string CategoryName => "grouping-subqueries-acceptance";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (lines)
                lines.Add((level, message));
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent)
        {
            ArgumentNullException.ThrowIfNull(logEvent);
            Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
        }
    }
}
#endif
