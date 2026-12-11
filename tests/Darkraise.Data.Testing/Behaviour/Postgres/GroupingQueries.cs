#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Grouping, set operations and subqueries over the ledger model's seeded rows (LedgerOracle), each compared with LINQ to
// Objects over the same rows in memory. The golden SQL of each form is in the core suite's query tests.
public static class GroupingQueries
{
    // A35: a subquery inside a lambda over groups, read in the Select and in a Where, and a later lambda over the same
    // groups adding its aggregates.
    public static async Task Query_grouping_SubqueryOverGroups(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        IEnumerable<IGrouping<int, Led.Order>> memory = orders.GroupBy(o => o.PlacedOn.Year);
        IQueryable<IGrouping<int, Led.Order>> years = ledger.Orders.GroupBy(o => o.PlacedOn.Year);
        int n = 2;

        await Same(
                memory.Select(g => new YearCounts(g.Key, g.Count(), orders.Count(o => o.PlacedOn.Year == g.Key))),
                years.Select(g => new YearCounts(g.Key, g.Count(), ledger.Orders.Count(o => o.PlacedOn.Year == g.Key))),
                "a subquery beside the group's aggregate",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Where(g => orders.Count(o => o.PlacedOn.Year == g.Key) > n).Select(g => g.Key),
                years.Where(g => ledger.Orders.Count(o => o.PlacedOn.Year == g.Key) > n).Select(g => g.Key),
                "a subquery in a Where over groups",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory
                    .Where(g => orders.Count(o => o.PlacedOn.Year == g.Key) > n)
                    .Select(g => new Counted<int>(g.Key, g.Count())),
                years
                    .Where(g => ledger.Orders.Count(o => o.PlacedOn.Year == g.Key) > n)
                    .Select(g => new Counted<int>(g.Key, g.Count())),
                "a later lambda over the same groups",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // A6: the four set operations over scalars with duplicates and NULLs, entities and an anonymous type; a paged operand;
    // one tracked object per key; Include after a Union; a raw SqlQuery operand tracks nothing.
    public static async Task Query_sets_Operations(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        decimal m = 15m;

        await using (Led.LedgerContext ledger = oracle.Ledger())
        {
            IEnumerable<string?> notesIn = orders.Select(o => o.Note);
            IEnumerable<string?> highIn = orders.Where(o => o.Total > m).Select(o => o.Note);
            IQueryable<string?> notes = ledger.Orders.Select(o => o.Note);
            IQueryable<string?> high = ledger.Orders.Where(o => o.Total > m).Select(o => o.Note);
            await Same(notesIn.Union(highIn), notes.Union(high), "Union of notes", cancellation).ConfigureAwait(false);
            await Same(notesIn.Concat(highIn), notes.Concat(high), "Concat of notes", cancellation).ConfigureAwait(false);
            await Same(notesIn.Intersect(highIn), notes.Intersect(high), "Intersect of notes", cancellation)
                .ConfigureAwait(false);
            await Same(notesIn.Except(highIn), notes.Except(high), "Except of notes", cancellation).ConfigureAwait(false);

            await Same(
                    customers.Select(c => new IdName(c.Id, c.Name)).Union(orders.Select(o => new IdName(o.Id, o.Note!))),
                    ledger
                        .Customers.Select(c => new IdName(c.Id, c.Name))
                        .Union(ledger.Orders.Select(o => new IdName(o.Id, o.Note!))),
                    "Union of an anonymous type",
                    cancellation
                )
                .ConfigureAwait(false);

            int count = 3;
            string skipped = "Ann";
            int k = 5;
            IEnumerable<string> pagedIn = customers.OrderBy(c => c.Name, StringComparer.Ordinal).Take(count).Select(c => c.Name);
            LedgerOracle.SameOrder(
                pagedIn
                    .Union(customers.Select(c => c.Name))
                    .Where(x => x != skipped)
                    .OrderBy(x => x, StringComparer.Ordinal)
                    .Take(k),
                await ledger
                    .Customers.OrderBy(c => c.Name)
                    .Take(count)
                    .Select(c => c.Name)
                    .Union(ledger.Customers.OrderBy(c => c.Name).Select(c => c.Name))
                    .Where(x => x != skipped)
                    .OrderBy(x => x)
                    .Take(k)
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false),
                "a paged operand, then operators over the operation"
            );
        }

        await using (Led.LedgerContext ledger = oracle.Ledger())
        {
            List<Led.Customer> union = await ledger
                .Customers.Where(c => c.MinTotal > m)
                .Union(ledger.Customers)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            LedgerOracle.SameRows(customers.Select(c => c.Id), union.Select(c => c.Id), "Union of customers");
            List<Led.Customer> concat = await ledger
                .Customers.Where(c => c.MinTotal > m)
                .Concat(ledger.Customers)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            LedgerOracle.SameRows(
                customers.Where(c => c.MinTotal > m).Concat(customers).Select(c => c.Id),
                concat.Select(c => c.Id),
                "Concat of customers"
            );
            Check.Equal(customers.Count, concat.Distinct().Count(), "Concat yields one object per key");
            Check.True(union.All(concat.Contains), "a later query yields the objects already tracked");
            Check.Equal(customers.Count, ledger.StateManager.Entries.Count, "one tracked entry per customer");
            await Same(
                    customers.Intersect(customers.Where(c => c.MinTotal > m)).Select(c => c.Id),
                    ledger.Customers.Intersect(ledger.Customers.Where(c => c.MinTotal > m)).Select(c => c.Id),
                    "Intersect of customers",
                    cancellation
                )
                .ConfigureAwait(false);
            await Same(
                    customers.Except(customers.Where(c => c.MinTotal > m)).Select(c => c.Id),
                    ledger.Customers.Except(ledger.Customers.Where(c => c.MinTotal > m)).Select(c => c.Id),
                    "Except of customers",
                    cancellation
                )
                .ConfigureAwait(false);
        }

        await using (Led.LedgerContext ledger = oracle.Ledger())
        {
            List<Led.Customer> loaded = await ledger
                .Customers.Where(c => c.MinTotal > m)
                .Union(ledger.Customers)
                .Include(c => c.Orders)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            LedgerOracle.SameRows(customers.Select(OrdersOf), loaded.Select(OrdersOf), "Include after a Union loads the orders");
        }

        await using (Led.LedgerContext ledger = oracle.Ledger())
        {
            List<Led.Customer> mixed = await ledger
                .Customers.Where(c => c.MinTotal > m)
                .Union(ledger.Database.SqlQueryRaw<Led.Customer>("SELECT * FROM \"Customer\""))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            LedgerOracle.SameRows(customers.Select(c => c.Id), mixed.Select(c => c.Id), "Union with a SqlQuery of customers");
            await Same(
                    customers.Select(c => c.Id).Union(orders.Select(o => o.Id)),
                    ledger
                        .Customers.Select(c => c.Id)
                        .Union(ledger.Database.SqlQueryRaw<int>("SELECT \"Id\" AS \"Value\" FROM \"Order\"")),
                    "Union with a SqlQuery<int>",
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(0, ledger.StateManager.Entries.Count, "a set operation with a SqlQuery operand tracks nothing");
        }
    }

    // A28: with the session time zone set to Asia/Ho_Chi_Minh, every date and time member equals the C# member of the
    // value the module reads, and Date compares with a UTC value as LINQ to Objects does.
    public static async Task Query_dates_Members(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        await using IDbContextTransaction transaction = await ledger
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        await ledger.Database.ExecuteSqlRawAsync("SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh'", cancellation).ConfigureAwait(false);
        await SessionZone(ledger, "before the queries", cancellation).ConfigureAwait(false);

        List<Led.Order> read = await ledger.Orders.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        var placed = await Same(
                read.Select(o => new DateParts(
                    o.Id,
                    o.PlacedOn.Year,
                    o.PlacedOn.Month,
                    o.PlacedOn.Day,
                    o.PlacedOn.DayOfYear,
                    o.PlacedOn.DayOfWeek,
                    o.PlacedOn.Hour,
                    o.PlacedOn.Minute,
                    o.PlacedOn.Second,
                    o.PlacedOn.Date,
                    DateOnly.FromDateTime(o.PlacedOn)
                )),
                ledger.Orders.Select(o => new DateParts(
                    o.Id,
                    o.PlacedOn.Year,
                    o.PlacedOn.Month,
                    o.PlacedOn.Day,
                    o.PlacedOn.DayOfYear,
                    o.PlacedOn.DayOfWeek,
                    o.PlacedOn.Hour,
                    o.PlacedOn.Minute,
                    o.PlacedOn.Second,
                    o.PlacedOn.Date,
                    DateOnly.FromDateTime(o.PlacedOn)
                )),
                "the members of a timestamp with time zone read as DateTime",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(placed.All(x => x.Date.Kind == DateTimeKind.Utc), "PlacedOn.Date reads back as UTC");
        Check.True(placed.Any(x => x.DayOfWeek == DayOfWeek.Sunday), "DayOfWeek of the Sunday order is Sunday");
        await Same(
                read.Select(o => new DateParts(
                    o.Id,
                    o.LocalStamp.Year,
                    o.LocalStamp.Month,
                    o.LocalStamp.Day,
                    o.LocalStamp.DayOfYear,
                    o.LocalStamp.DayOfWeek,
                    o.LocalStamp.Hour,
                    o.LocalStamp.Minute,
                    o.LocalStamp.Second,
                    o.LocalStamp.Date,
                    DateOnly.FromDateTime(o.LocalStamp)
                )),
                ledger.Orders.Select(o => new DateParts(
                    o.Id,
                    o.LocalStamp.Year,
                    o.LocalStamp.Month,
                    o.LocalStamp.Day,
                    o.LocalStamp.DayOfYear,
                    o.LocalStamp.DayOfWeek,
                    o.LocalStamp.Hour,
                    o.LocalStamp.Minute,
                    o.LocalStamp.Second,
                    o.LocalStamp.Date,
                    DateOnly.FromDateTime(o.LocalStamp)
                )),
                "the members of a timestamp",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                read.Select(o => new OffsetParts(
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
                ledger.Orders.Select(o => new OffsetParts(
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
                "the members of a timestamp with time zone read as DateTimeOffset",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                read.Select(o => new DayParts(o.Id, o.Day.Year, o.Day.Month, o.Day.Day, o.Day.DayOfYear, o.Day.DayOfWeek)),
                ledger.Orders.Select(o => new DayParts(
                    o.Id,
                    o.Day.Year,
                    o.Day.Month,
                    o.Day.Day,
                    o.Day.DayOfYear,
                    o.Day.DayOfWeek
                )),
                "the members of a date",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                read.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second)),
                ledger.Orders.Select(o => new TimeParts(o.Id, o.At.Hour, o.At.Minute, o.At.Second)),
                "the members of a time",
                cancellation
            )
            .ConfigureAwait(false);
        DateTime value = new(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        await Same(
                read.Where(o => o.PlacedOn.Date == value).Select(o => o.Id),
                ledger.Orders.Where(o => o.PlacedOn.Date == value).Select(o => o.Id),
                "PlacedOn.Date compared with a UTC value",
                cancellation
            )
            .ConfigureAwait(false);
        await SessionZone(ledger, "after the queries", cancellation).ConfigureAwait(false);
    }

    // A26: entity equality by key, with a tracked and a detached customer, a null one, two navigations compared, and
    // Contains of an entity, each equal to LINQ to Objects over the oracle's instances.
    public static async Task Query_equality_Entities(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        Led.Customer known = customers[0];

        Led.Customer tracked = await ledger.Customers.SingleAsync(c => c.Id == known.Id, cancellation).ConfigureAwait(false);
        foreach (
            (string kind, Led.Customer customer) in new[]
            {
                ("tracked", tracked),
                ("detached", new Led.Customer { Id = known.Id }),
            }
        )
        {
            await Same(
                    orders.Where(o => o.Customer == known).Select(o => o.Id),
                    ledger.Orders.Where(o => o.Customer == customer).Select(o => o.Id),
                    $"orders of a {kind} customer",
                    cancellation
                )
                .ConfigureAwait(false);
            await Same(
                    orders.Where(o => o.Customer != known).Select(o => o.Id),
                    ledger.Orders.Where(o => o.Customer != customer).Select(o => o.Id),
                    $"orders of another customer than a {kind} one",
                    cancellation
                )
                .ConfigureAwait(false);
            await Same(
                    orders.Where(o => o.Customer == known).Select(o => o.Id),
                    ledger.Orders.Where(o => o.Customer!.Equals(customer)).Select(o => o.Id),
                    $"Equals with a {kind} customer",
                    cancellation
                )
                .ConfigureAwait(false);
            await Same(
                    customers.Where(c => c == known).Select(c => c.Id),
                    ledger.Customers.Where(c => c == customer).Select(c => c.Id),
                    $"the {kind} customer itself",
                    cancellation
                )
                .ConfigureAwait(false);
        }
        Led.Customer? nobody = null;
        await Same(
                orders.Where(o => o.Customer == nobody).Select(o => o.Id),
                ledger.Orders.Where(o => o.Customer == nobody).Select(o => o.Id),
                "orders of a null customer",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.Where(o => o.Customer == o.Backup).Select(o => o.Id),
                ledger.Orders.Where(o => o.Customer == o.Backup).Select(o => o.Id),
                "orders whose customer is their backup, two absent ones equal",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.Where(o => o.Customer != o.Backup).Select(o => o.Id),
                ledger.Orders.Where(o => o.Customer != o.Backup).Select(o => o.Id),
                "orders whose customer is not their backup",
                cancellation
            )
            .ConfigureAwait(false);

        Led.Order held = orders[1];
        Led.Order trackedOrder = await ledger.Orders.SingleAsync(o => o.Id == held.Id, cancellation).ConfigureAwait(false);
        decimal t = 20m;
        foreach (
            (string kind, Led.Order order) in new[] { ("tracked", trackedOrder), ("detached", new Led.Order { Id = held.Id }) }
        )
        {
            await Same(
                    customers.Where(c => c.Orders.Contains(held)).Select(c => c.Id),
                    ledger.Customers.Where(c => c.Orders.Contains(order)).Select(c => c.Id),
                    $"customers whose orders contain a {kind} order",
                    cancellation
                )
                .ConfigureAwait(false);
            await Same(
                    customers.Where(c => orders.Where(o => o.Total > t).Contains(held)).Select(c => c.Id),
                    ledger.Customers.Where(c => ledger.Orders.Where(o => o.Total > t).Contains(order)).Select(c => c.Id),
                    $"a set's Contains of a {kind} order",
                    cancellation
                )
                .ConfigureAwait(false);
        }
    }

    // The query's rows equal the expected rows in any order; returns them for further checks.
    private static async Task<List<T>> Same<T>(
        IEnumerable<T> expected,
        IQueryable<T> query,
        string what,
        CancellationToken cancellation
    )
    {
        List<T> actual = await query.ToListAsync(cancellation).ConfigureAwait(false);
        LedgerOracle.SameRows(expected, actual, what);
        return actual;
    }

    private static decimal Near(decimal value) => Math.Round(value, 9);

    private static decimal? Near(decimal? value) => value is { } v ? Math.Round(v, 9) : null;

    private static string OrdersOf(Led.Customer c) => $"{c.Id}:{string.Join(",", c.Orders.Select(o => o.Id).Order())}";

    private static async Task SessionZone(Led.LedgerContext ledger, string when, CancellationToken cancellation)
    {
        List<string> zone = await ledger
            .Database.SqlQueryRaw<string>("select current_setting('TimeZone') as \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("Asia/Ho_Chi_Minh", zone.Single(), $"the session time zone {when}");
    }

    private sealed record Counted<TKey>(TKey Key, int N);

    private sealed record YearCounts(int Key, int N, int Others);

    private sealed record IdName(int Id, string? Name);

    private sealed record DateParts(
        int Id,
        int Year,
        int Month,
        int Day,
        int DayOfYear,
        DayOfWeek DayOfWeek,
        int Hour,
        int Minute,
        int Second,
        DateTime Date,
        DateOnly Only
    );

    private sealed record OffsetParts(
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
}
#endif
