#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Grouping, set operations and subqueries over the ledger model's seeded rows (LedgerOracle), each compared with LINQ to
// Objects over the same rows in memory. The golden SQL of each form is in the core suite's query tests.
public static class GroupingQueries
{
    // The seed reads back member by member, holds every case the later rows rely on, and the view reads its table.
    public static async Task Ledger_seed_round_trips(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();

        List<Led.Order> orders = await ledger.Orders.OrderBy(o => o.Id).ToListAsync(cancellation).ConfigureAwait(false);
        LedgerOracle.SameOrder(oracle.Orders.Select(OrderText), orders.Select(OrderText), "the orders, member by member");
        Check.True(orders.All(o => o.PlacedOn.Kind == DateTimeKind.Utc), "PlacedOn reads back as UTC");
        // MySQL's datetime(6) reads Utc (decision 6); PostgreSQL's timestamp reads Unspecified.
        DateTimeKind wallClock = oracle.Scope.Provider == "mysql" ? DateTimeKind.Utc : DateTimeKind.Unspecified;
        Check.True(orders.All(o => o.LocalStamp.Kind == wallClock), $"LocalStamp reads back {wallClock}");
        Check.True(orders.All(o => o.Stamped.Offset == TimeSpan.Zero), "Stamped reads back with offset zero");
        Check.True(orders.Any(o => o.Note is null), "a NULL note reads back as null");

        LedgerOracle.SameOrder(
            oracle.Customers.Select(CustomerText),
            (await ledger.Customers.OrderBy(c => c.Id).ToListAsync(cancellation).ConfigureAwait(false)).Select(CustomerText),
            "the customers, member by member"
        );
        LedgerOracle.SameOrder(
            oracle.Lines.Select(LineText),
            (await ledger.Lines.OrderBy(l => l.Id).ToListAsync(cancellation).ConfigureAwait(false)).Select(LineText),
            "the lines, member by member"
        );
        Check.Equal(
            oracle.Orders.Count,
            await ledger.OrderViews.CountAsync(cancellation).ConfigureAwait(false),
            "the view holds every order"
        );

        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> seeded = oracle.Orders;
        Check.True(customers.Any(c => c.Orders.Count == 0), "a customer with no order");
        Check.True(seeded.Any(o => o.CustomerId is null), "an order with no customer");
        Check.True(customers.Any(c => c.Orders.Count == 1), "a customer with exactly one order");
        Check.True(customers.Any(c => c.Orders.Count >= 3), "a customer with three or more orders");
        Check.True(
            seeded.Where(o => o.Note is not null).GroupBy(o => o.Note).Any(g => g.Count() > 1),
            "a note held by two orders"
        );
        Check.True(seeded.Any(o => o.Note is null), "an order with no note");
        Check.True(
            customers.Any(c => c.Orders.GroupBy(o => o.Total).Any(g => g.Count() > 1)),
            "a total held twice by one customer"
        );
        Check.True(
            seeded.Any(before =>
                before.PlacedOn.TimeOfDay == new TimeSpan(23, 30, 0)
                && seeded.Any(after => after.PlacedOn == before.PlacedOn.AddHours(1))
            ),
            "instants 30 minutes either side of a UTC midnight"
        );
        Check.True(seeded.Any(o => o.PlacedOn.DayOfWeek == DayOfWeek.Sunday), "an order placed on a Sunday");
        Check.True(seeded.Any(o => o.PlacedOn.Ticks % TimeSpan.TicksPerSecond != 0), "an instant with fractional seconds");
        Check.True(seeded.Select(o => o.PlacedOn.Year).Distinct().Count() >= 2, "instants in two years");
        Check.True(seeded.Select(o => o.PlacedOn.Month).Distinct().Count() >= 3, "instants in three months");
        Check.True(
            seeded.Any(o => o.CustomerId is not null && o.CustomerId == o.BackupId),
            "an order whose customer is its backup"
        );
        Check.True(seeded.Any(o => o.CustomerId is null && o.BackupId is null), "an order with neither customer nor backup");
    }

    // A1, A2, A3, A29: aggregates per group, the NULL-key group included, composite, computed, constant, navigation and
    // date keys, the element and result selector overloads, and the CASE and DISTINCT forms of a group aggregate.
    public static async Task Query_grouping_Aggregates(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        decimal t = 30m;

        LedgerOracle.SameRows(
            orders
                .GroupBy(o => o.CustomerId)
                .Select(g => new GroupTotals(
                    g.Key,
                    g.Count(),
                    g.Sum(o => o.Total),
                    g.Min(o => o.Total),
                    g.Max(o => o.Total),
                    Near(g.Average(o => o.Total))
                )),
            (
                await ledger
                    .Orders.GroupBy(o => o.CustomerId)
                    .Select(g => new GroupTotals(
                        g.Key,
                        g.Count(),
                        g.Sum(o => o.Total),
                        g.Min(o => o.Total),
                        g.Max(o => o.Total),
                        g.Average(o => o.Total)
                    ))
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false)
            ).Select(x => x with { Mean = Near(x.Mean) }),
            "aggregates per customer, the orders with no customer as one group"
        );
        await Same(
                orders.GroupBy(o => o.CustomerId).Select(g => g.LongCount()),
                ledger.Orders.GroupBy(o => o.CustomerId).Select(g => g.LongCount()),
                "LongCount per group",
                cancellation
            )
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            oracle.Lines.GroupBy(l => l.OrderId).Select(g => Math.Round(g.Average(l => l.Quantity), 9)),
            (
                await ledger
                    .Lines.GroupBy(l => l.OrderId)
                    .Select(g => g.Average(l => l.Quantity))
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false)
            ).Select(x => Math.Round(x, 9)),
            "the average of an integer per group"
        );

        await Same(
                orders
                    .GroupBy(o => new CustomerYear(o.CustomerId, o.PlacedOn.Year))
                    .Select(g => new CustomerYearCount(g.Key.CustomerId, g.Key.Year, g.Count())),
                ledger
                    .Orders.GroupBy(o => new CustomerYear(o.CustomerId, o.PlacedOn.Year))
                    .Select(g => new CustomerYearCount(g.Key.CustomerId, g.Key.Year, g.Count())),
                "a composite key of a column and a year",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders
                    .GroupBy(o => new YearMonth(o.PlacedOn.Year, o.PlacedOn.Month))
                    .Select(g => new YearMonthCount(g.Key.Year, g.Key.Month, g.Count())),
                ledger
                    .Orders.GroupBy(o => new YearMonth(o.PlacedOn.Year, o.PlacedOn.Month))
                    .Select(g => new YearMonthCount(g.Key.Year, g.Key.Month, g.Count())),
                "a year-and-month key",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.GroupBy(o => o.Total > t).Select(g => new Counted<bool>(g.Key, g.Count())),
                ledger.Orders.GroupBy(o => o.Total > t).Select(g => new Counted<bool>(g.Key, g.Count())),
                "a computed key",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.GroupBy(o => 1).Select(g => new Counted<int>(g.Key, g.Count())),
                ledger.Orders.GroupBy(o => 1).Select(g => new Counted<int>(g.Key, g.Count())),
                "a constant key",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.GroupBy(o => o.CustomerId, o => o.Total).Select(g => new KeySum(g.Key, g.Sum())),
                ledger.Orders.GroupBy(o => o.CustomerId, o => o.Total).Select(g => new KeySum(g.Key, g.Sum())),
                "an element selector",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.GroupBy(o => o.CustomerId, (k, g) => new Counted<int?>(k, g.Count())),
                ledger.Orders.GroupBy(o => o.CustomerId, (k, g) => new Counted<int?>(k, g.Count())),
                "a result selector",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.GroupBy(o => o.CustomerId, o => o.Total, (k, totals) => new KeySum(k, totals.Sum())),
                ledger.Orders.GroupBy(o => o.CustomerId, o => o.Total, (k, totals) => new KeySum(k, totals.Sum())),
                "an element and a result selector",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                orders.GroupBy(o => o.Customer?.Name).Select(g => new Counted<string?>(g.Key, g.Count())),
                ledger.Orders.GroupBy(o => (string?)o.Customer!.Name).Select(g => new Counted<string?>(g.Key, g.Count())),
                "a key read through an optional navigation",
                cancellation
            )
            .ConfigureAwait(false);
        List<DateTime> days = await Same(
                orders.GroupBy(o => o.PlacedOn.Date).Select(g => g.Key),
                ledger.Orders.GroupBy(o => o.PlacedOn.Date).Select(g => g.Key),
                "a PlacedOn.Date key",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(days.All(d => d.Kind == DateTimeKind.Utc), "a PlacedOn.Date key reads back as UTC");

        IEnumerable<IGrouping<int?, Led.Order>> memory = orders.GroupBy(o => o.CustomerId);
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);
        await Same(
                memory.Select(g => g.Count(o => o.Total > t)),
                groups.Select(g => g.Count(o => o.Total > t)),
                "Count with a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => g.Where(o => o.Total > t).Count()),
                groups.Select(g => g.Where(o => o.Total > t).Count()),
                "Where then Count",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => g.Where(o => o.Total > t).Sum(o => o.Total)),
                groups.Select(g => g.Where(o => o.Total > t).Sum(o => o.Total)),
                "Where then Sum, zero for a group the filter empties",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => g.Select(o => o.Note).Distinct().Count()),
                groups.Select(g => g.Select(o => o.Note).Distinct().Count()),
                "distinct notes, NULL counted once",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => g.Select(o => o.Total).Distinct().Count()),
                groups.Select(g => g.Select(o => o.Total).Distinct().Count()),
                "distinct totals",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => g.Select(o => o.Total).Distinct().Sum()),
                groups.Select(g => g.Select(o => o.Total).Distinct().Sum()),
                "the sum of distinct totals",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => g.Select(o => o.Total).Distinct().Max()),
                groups.Select(g => g.Select(o => o.Total).Distinct().Max()),
                "the maximum of distinct totals",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => g.Where(o => o.Total > t).Where(o => o.Note != null).Count()),
                groups.Select(g => g.Where(o => o.Total > t).Where(o => o.Note != null).Count()),
                "two filters then Count",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // A4: HAVING before and after the Select, ordering and paging groups, terminals over groups, and an aggregate over a
    // filter that leaves a group empty.
    public static async Task Query_grouping_HavingAndPaging(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        int n = 1;
        decimal t = 50m;
        IEnumerable<IGrouping<int?, Led.Order>> memory = oracle.Orders.GroupBy(o => o.CustomerId);
        IQueryable<IGrouping<int?, Led.Order>> groups = ledger.Orders.GroupBy(o => o.CustomerId);

        await Same(
                memory.Where(g => g.Count() > n).Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total))),
                groups.Where(g => g.Count() > n).Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total))),
                "a Where over groups before the Select",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total))).Where(x => x.Total > t),
                groups.Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total))).Where(x => x.Total > t),
                "a Where over the aggregate after the Select",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                memory.Where(g => g.Count() > n).Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total))).Where(x => x.Total > t),
                groups.Where(g => g.Count() > n).Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total))).Where(x => x.Total > t),
                "a Where before and after the Select",
                cancellation
            )
            .ConfigureAwait(false);

        int a = 1;
        int b = 2;
        decimal low = 20m;
        LedgerOracle.SameOrder(
            memory.Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total))).OrderBy(x => x.Total).Skip(a).Take(b),
            await groups
                .Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total)))
                .OrderBy(x => x.Total)
                .Skip(a)
                .Take(b)
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "groups ordered by their sum and paged"
        );
        await Same(
                memory
                    .Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total)))
                    .OrderBy(x => x.Total)
                    .Take(b)
                    .Where(x => x.Total > low),
                groups
                    .Select(g => new KeyTotal(g.Key, g.Sum(o => o.Total)))
                    .OrderBy(x => x.Total)
                    .Take(b)
                    .Where(x => x.Total > low),
                "a Where after paged groups",
                cancellation
            )
            .ConfigureAwait(false);

        Check.Equal(
            memory.Count(),
            await groups.Select(g => new Counted<int?>(g.Key, g.Count())).CountAsync(cancellation).ConfigureAwait(false),
            "Count over the projected groups"
        );
        Check.Equal(memory.Count(), await groups.CountAsync(cancellation).ConfigureAwait(false), "Count over groups");
        Check.Equal(memory.LongCount(), await groups.LongCountAsync(cancellation).ConfigureAwait(false), "LongCount over groups");
        Check.Equal(memory.Any(), await groups.AnyAsync(cancellation).ConfigureAwait(false), "Any over groups");
        Check.Equal(
            memory.All(g => g.Count() > n),
            await groups.AllAsync(g => g.Count() > n, cancellation).ConfigureAwait(false),
            "All over groups"
        );
        Check.Equal(
            memory.Count(g => g.Count() > n),
            await groups.Where(g => g.Count() > n).CountAsync(cancellation).ConfigureAwait(false),
            "Count over filtered groups"
        );

        List<decimal?> highs = await Same(
                memory.Select(g => g.Where(o => o.Total > t).Max(o => (decimal?)o.Total)),
                groups.Select(g => g.Where(o => o.Total > t).Max(o => (decimal?)o.Total)),
                "the maximum over a filter, null for a group it empties",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(highs.Contains(null), "a group the filter empties has no maximum");
    }

    // A8, A9, A12, A13: subqueries over navigations and sets in predicates and projections, Contains over a subquery,
    // composed subqueries and GroupJoin groups, for customers with and without orders.
    public static async Task Query_subqueries_Predicates(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        IReadOnlyList<Led.Line> lines = oracle.Lines;
        decimal t = 20m;
        int n = 1;

        await Same(
                customers.Where(c => c.Orders.Any(o => o.Total > t)).Select(c => c.Id),
                ledger.Customers.Where(c => c.Orders.Any(o => o.Total > t)).Select(c => c.Id),
                "Any with a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Where(c => c.Orders.Count != 0).Select(c => c.Id),
                ledger.Customers.Where(c => c.Orders.Any()).Select(c => c.Id),
                "Any",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Where(c => c.Orders.All(o => o.Total > t)).Select(c => c.Id),
                ledger.Customers.Where(c => c.Orders.All(o => o.Total > t)).Select(c => c.Id),
                "All, true for a customer with no order",
                cancellation
            )
            .ConfigureAwait(false);
        await using (JoinOracle joins = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false))
        await using (Rel.BlogContext blog = joins.Blog())
        {
            string label = joins.Tags[0].Label;
            await Same(
                    joins.Posts.Where(p => p.Tags.Any(tag => tag.Label == label)).Select(p => p.Id),
                    blog.Set<Rel.Post>().Where(p => p.Tags.Any(tag => tag.Label == label)).Select(p => p.Id),
                    "Any over a skip navigation",
                    cancellation
                )
                .ConfigureAwait(false);
        }

        await Same(
                customers.Where(c => c.Orders.Count > n).Select(c => c.Id),
                ledger.Customers.Where(c => c.Orders.Count() > n).Select(c => c.Id),
                "Count in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        LedgerOracle.SameRows(
            customers.Select(c => new CustomerAggregates(
                c.Id,
                c.Orders.Count,
                (long)c.Orders.Count,
                c.Orders.Sum(o => o.Total),
                c.Orders.Max(o => (decimal?)o.Total),
                c.Orders.Min(o => (decimal?)o.Total),
                Near(c.Orders.Average(o => (decimal?)o.Total)),
                c.Orders.Count(o => o.Total > t)
            )),
            (
                await ledger
                    .Customers.Select(c => new CustomerAggregates(
                        c.Id,
                        c.Orders.Count(),
                        c.Orders.LongCount(),
                        c.Orders.Sum(o => o.Total),
                        c.Orders.Max(o => (decimal?)o.Total),
                        c.Orders.Min(o => (decimal?)o.Total),
                        c.Orders.Average(o => (decimal?)o.Total),
                        c.Orders.Count(o => o.Total > t)
                    ))
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false)
            ).Select(x => x with { Mean = Near(x.Mean) }),
            "scalar aggregates per customer, null over no order"
        );
        InvalidOperationException noMaximum = await Check
            .ThrowsAsync<InvalidOperationException>(
                () =>
                    ledger
                        .Customers.Select(c => new IdValue<decimal>(c.Id, c.Orders.Max(o => o.Total)))
                        .ToListAsync(cancellation),
                "a maximum over no order read into a non-nullable member"
            )
            .ConfigureAwait(false);
        Check.True(noMaximum.Message.Contains("Value", StringComparison.Ordinal), "the failure names the member");
        await Same(
                customers.Select(c => orders.Count(o => o.CustomerId == c.Id)),
                ledger.Customers.Select(c => ledger.Orders.Where(o => o.CustomerId == c.Id).Count()),
                "a correlated subquery over a set",
                cancellation
            )
            .ConfigureAwait(false);

        decimal m = 15m;
        await Same(
                orders
                    .Where(o => customers.Where(c => c.MinTotal > m).Select(c => (int?)c.Id).Contains(o.CustomerId))
                    .Select(o => o.Id),
                ledger
                    .Orders.Where(o => ledger.Customers.Where(c => c.MinTotal > m).Select(c => (int?)c.Id).Contains(o.CustomerId))
                    .Select(o => o.Id),
                "Contains over a subquery",
                cancellation
            )
            .ConfigureAwait(false);
        int?[] ids = [1, 2];
        await Same(
                orders.Where(o => ids.Contains(o.CustomerId)).Select(o => o.Id),
                ledger.Orders.Where(o => ids.Contains(o.CustomerId)).Select(o => o.Id),
                "Contains over a captured array",
                cancellation
            )
            .ConfigureAwait(false);

        await Same(
                customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2).Sum(o => o.Total)
                )),
                ledger.Customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2).Sum(o => o.Total)
                )),
                "the sum of a paged subquery",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => new IdValue<int>(c.Id, c.Orders.Select(o => o.Status).Distinct().Count())),
                ledger.Customers.Select(c => new IdValue<int>(c.Id, c.Orders.Select(o => o.Status).Distinct().Count())),
                "the count of distinct statuses",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => new IdValue<int>(
                    c.Id,
                    c.Orders.Join(lines, o => o.Id, l => l.OrderId, (o, l) => l.Quantity).Sum()
                )),
                ledger.Customers.Select(c => new IdValue<int>(
                    c.Id,
                    c.Orders.Join(ledger.Lines, o => o.Id, l => l.OrderId, (o, l) => l.Quantity).Sum()
                )),
                "the sum over a joined subquery",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => new IdValue<int>(c.Id, c.Orders.GroupBy(o => o.Status).Count())),
                ledger.Customers.Select(c => new IdValue<int>(c.Id, c.Orders.GroupBy(o => o.Status).Count())),
                "the count of groups in a subquery",
                cancellation
            )
            .ConfigureAwait(false);

        await Same(
                customers.GroupJoin(
                    orders,
                    c => c.Id,
                    o => o.CustomerId,
                    (c, g) => new NameTotals(c.Name, g.Count(), g.Sum(o => o.Total))
                ),
                ledger.Customers.GroupJoin(
                    ledger.Orders,
                    c => c.Id,
                    o => o.CustomerId,
                    (c, g) => new NameTotals(c.Name, g.Count(), g.Sum(o => o.Total))
                ),
                "aggregates of GroupJoin groups",
                cancellation
            )
            .ConfigureAwait(false);
        var carriedIn = customers.GroupJoin(orders, c => c.Id, o => o.CustomerId, (c, g) => new Carried(c, g));
        var carried = ledger.Customers.GroupJoin(ledger.Orders, c => c.Id, o => o.CustomerId, (c, g) => new Carried(c, g));
        await Same(
                carriedIn.Where(x => x.G.Any()).Select(x => x.C.Name),
                carried.Where(x => x.G.Any()).Select(x => x.C.Name),
                "a carried group read by a later Where",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                carriedIn.SelectMany(x => x.G.DefaultIfEmpty(), (x, o) => new NameId(x.C.Name, o == null ? null : (int?)o.Id)),
                carried.SelectMany(x => x.G.DefaultIfEmpty(), (x, o) => new NameId(x.C.Name, (int?)o!.Id)),
                "a carried group flattened with DefaultIfEmpty",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                carriedIn.SelectMany(x => x.C.Orders, (x, o) => o.Id),
                carried.SelectMany(x => x.C.Orders, (x, o) => o.Id),
                "the navigation of a carried customer flattened",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // A10, A11: one element of a sequence as a value: First and FirstOrDefault forms, First over no row read into a
    // non-nullable member, Single for one order and the server's failure for two, SingleOrDefault over no order.
    public static async Task Query_subqueries_OneElement(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        decimal t = 20m;

        await Same(
                customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault()
                )),
                ledger.Customers.Select(c => new IdValue<decimal>(
                    c.Id,
                    c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault()
                )),
                "FirstOrDefault of a total, zero over no order",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers
                    .Where(c => c.Orders.Count != 0)
                    .Select(c => new IdValue<decimal>(c.Id, c.Orders.OrderBy(o => o.Id).First().Total)),
                ledger
                    .Customers.Where(c => c.Orders.Any())
                    .Select(c => new IdValue<decimal>(c.Id, c.Orders.OrderBy(o => o.Id).First().Total)),
                "a member of First",
                cancellation
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () =>
                    ledger
                        .Customers.Select(c => new IdValue<decimal>(c.Id, c.Orders.OrderBy(o => o.Id).First().Total))
                        .ToListAsync(cancellation),
                "First over no order read into a non-nullable member"
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => new IdValue<Guid?>(
                    c.Id,
                    c.Orders.OrderBy(o => o.Id).Select(o => (Guid?)o.Reference).FirstOrDefault()
                )),
                ledger.Customers.Select(c => new IdValue<Guid?>(
                    c.Id,
                    c.Orders.OrderBy(o => o.Id).Select(o => (Guid?)o.Reference).FirstOrDefault()
                )),
                "FirstOrDefault of a nullable Guid",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => new IdValue<bool>(
                    c.Id,
                    c.Orders.OrderBy(o => o.Id).Select(o => o.Total > t).FirstOrDefault()
                )),
                ledger.Customers.Select(c => new IdValue<bool>(
                    c.Id,
                    c.Orders.OrderBy(o => o.Id).Select(o => o.Total > t).FirstOrDefault()
                )),
                "FirstOrDefault of a comparison, false over no order",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Where(c => c.Orders.Count != 0).Select(c => new IdValue<string>(c.Id, c.Orders.First().Customer!.Name)),
                ledger
                    .Customers.Where(c => c.Orders.Any())
                    .Select(c => new IdValue<string>(c.Id, c.Orders.First().Customer!.Name)),
                "a navigation read from First",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers
                    .Where(c => c.Orders.Any(o => o.Total > t))
                    .Select(c => new IdValue<int>(c.Id, c.Orders.OrderBy(o => o.Id).First(o => o.Total > t).Id)),
                ledger
                    .Customers.Where(c => c.Orders.Any(o => o.Total > t))
                    .Select(c => new IdValue<int>(c.Id, c.Orders.OrderBy(o => o.Id).First(o => o.Total > t).Id)),
                "First with a predicate",
                cancellation
            )
            .ConfigureAwait(false);

        await Same(
                customers.Where(c => c.Orders.Count == 1).Select(c => c.Orders.Select(o => o.Total).Single()),
                ledger.Customers.Where(c => c.Orders.Count() == 1).Select(c => c.Orders.Select(o => o.Total).Single()),
                "Single for a customer with one order",
                cancellation
            )
            .ConfigureAwait(false);
        DatabaseServerException twoRows = await Check
            .ThrowsAsync<DatabaseServerException>(
                () =>
                    ledger
                        .Customers.Where(c => c.Orders.Any())
                        .Select(c => c.Orders.Select(o => o.Total).Single())
                        .ToListAsync(cancellation),
                "Single over a customer with two orders"
            )
            .ConfigureAwait(false);
        Check.Equal("21000", twoRows.SqlState, "the server's SQLSTATE for a subquery of more than one row");
        await Same(
                customers.Where(c => c.Orders.Count == 0).Select(c => c.Orders.Select(o => o.Total).SingleOrDefault()),
                ledger.Customers.Where(c => !c.Orders.Any()).Select(c => c.Orders.Select(o => o.Total).SingleOrDefault()),
                "SingleOrDefault over no order is zero",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // A14, A15: captured queries spliced into the outer query: one text for two values, a captured query capturing
    // another, operators composed inside the lambda; a captured query of another context fails before any statement.
    public static async Task Query_captured_Queries(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        var log = new StatementLog();
        await using Led.LedgerContext ledger = oracle.Ledger(log);

        DateTime since = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IQueryable<Led.Order> recent = ledger.Orders.Where(o => o.PlacedOn > since);
        IQueryable<int> buying = ledger.Customers.Where(c => recent.Any(o => o.CustomerId == c.Id)).Select(c => c.Id);
        await Same(
                customers.Where(c => orders.Any(o => o.PlacedOn > since && o.CustomerId == c.Id)).Select(c => c.Id),
                buying,
                "customers with a recent order",
                cancellation
            )
            .ConfigureAwait(false);
        since = new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        await Same(
                customers.Where(c => orders.Any(o => o.PlacedOn > since && o.CustomerId == c.Id)).Select(c => c.Id),
                buying,
                "customers with an order after another instant",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(log.Statements[^2], log.Statements[^1], "two values of the captured query share one text");

        decimal m = 15m;
        IQueryable<Led.Customer> rich = ledger.Customers.Where(c => c.MinTotal > m);
        IQueryable<Led.Order> ofRich = ledger.Orders.Where(o => rich.Any(c => c.Id == o.CustomerId));
        await Same(
                customers
                    .Where(c => orders.Any(o => customers.Any(r => r.MinTotal > m && r.Id == o.CustomerId) && o.BackupId == c.Id))
                    .Select(c => c.Id),
                ledger.Customers.Where(c => ofRich.Any(o => o.BackupId == c.Id)).Select(c => c.Id),
                "a captured query that captures a query",
                cancellation
            )
            .ConfigureAwait(false);

        decimal t = 20m;
        IQueryable<int> composed = ledger
            .Customers.Where(c => recent.Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))
            .Select(c => c.Id);
        await Same(
                customers
                    .Where(c => orders.Any(o => o.PlacedOn > since && o.Total > t && o.CustomerId == c.Id))
                    .Select(c => c.Id),
                composed,
                "operators composed on a captured query inside the lambda",
                cancellation
            )
            .ConfigureAwait(false);
        t = 50m;
        await Same(
                customers
                    .Where(c => orders.Any(o => o.PlacedOn > since && o.Total > t && o.CustomerId == c.Id))
                    .Select(c => c.Id),
                composed,
                "the composed query with another value",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(log.Statements[^2], log.Statements[^1], "two values of the composed query share one text");

        var quiet = new StatementLog();
        await using Led.LedgerContext first = oracle.Ledger(quiet);
        await using Led.LedgerContext second = oracle.Ledger();
        IQueryable<Led.Order> foreign = second.Orders.Where(o => o.Total > t);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => first.Customers.Where(c => foreign.Any(o => o.CustomerId == c.Id)).ToListAsync(cancellation),
                "a captured query of another context"
            )
            .ConfigureAwait(false);
        Check.Equal(0, quiet.Count, "no statement is sent for a captured query of another context");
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

    private sealed record Counted<TKey>(TKey Key, int N);

    private sealed record KeySum(int? Key, decimal Sum);

    private sealed record KeyTotal(int? Key, decimal Total);

    private sealed record GroupTotals(int? Key, int N, decimal Total, decimal Low, decimal High, decimal Mean);

    private sealed record CustomerYear(int? CustomerId, int Year);

    private sealed record CustomerYearCount(int? CustomerId, int Year, int N);

    private sealed record YearMonth(int Year, int Month);

    private sealed record YearMonthCount(int Year, int Month, int N);

    private sealed record IdValue<T>(int Id, T Value);

    private sealed record CustomerAggregates(
        int Id,
        int N,
        long L,
        decimal S,
        decimal? High,
        decimal? Low,
        decimal? Mean,
        int Over
    );

    private sealed record NameTotals(string Name, int N, decimal Total);

    private sealed record NameId(string Name, int? Id);

    private sealed record Carried(Led.Customer C, IEnumerable<Led.Order> G);

    private static string OrderText(Led.Order o) =>
        string.Join(
            "|",
            o.Id,
            o.CustomerId,
            o.BackupId,
            o.Total.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
            o.PlacedOn.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            o.LocalStamp.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            o.Stamped.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            o.Day,
            o.At.Ticks,
            o.Status,
            o.Note ?? "null",
            o.Reference
        );

    private static string CustomerText(Led.Customer c) =>
        $"{c.Id}|{c.Name}|{c.MinTotal.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}";

    private static string LineText(Led.Line l) =>
        $"{l.Id}|{l.OrderId}|{l.Quantity}|{l.Price.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}";
}
#endif
