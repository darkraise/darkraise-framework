#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
#pragma warning disable CA1304, CA1311 // the translated side calls the culture member the module maps
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Paged SelectMany inners, collections and one element in a projection, operators after such a Select and per-group
// elements over the ledger model's seeded rows (LedgerOracle) and the blog's posts and tags (JoinOracle), each compared
// with LINQ to Objects over the same rows in memory. The golden SQL of each form is in the core suite's query tests.
public static class CollectionQueries
{
    private const string Executed = "Executed (";

    private const string SideBySide =
        "The query projects the collections Orders, Totals side by side, which multiplies rows; load one collection per query.";

    // The warning is claimed once per text in the process and each provider's model has texts of its own, so the rows of
    // one provider's servers take turns and the first logs it.
    private static readonly SemaphoreSlim WarningTurn = new(1, 1);
    private static readonly HashSet<string> Warned = [];

    // A16: the numbered join of a paged inner, over a navigation and a skip navigation.
    public static async Task Query_collections_PagedSelectMany(DatabaseServer server, CancellationToken cancellation)
    {
        int n = 2;
        int s = 1;
        await using (LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false))
        {
            await using Led.LedgerContext ledger = oracle.Ledger();
            IReadOnlyList<Led.Customer> customers = oracle.Customers;

            await Same(
                    customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(n)),
                    ledger.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(n)),
                    OrderText,
                    "each customer's two latest orders",
                    cancellation
                )
                .ConfigureAwait(false);
            await Same(
                    customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Skip(s).Take(n)),
                    ledger.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Skip(s).Take(n)),
                    OrderText,
                    "each customer's orders after the latest, two of them",
                    cancellation
                )
                .ConfigureAwait(false);
            await Same(
                    customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(n).DefaultIfEmpty()),
                    ledger.Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(n).DefaultIfEmpty()),
                    OrderText,
                    "the two latest orders, or null for a customer with none",
                    cancellation
                )
                .ConfigureAwait(false);
        }

        await using JoinOracle joins = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Rel.BlogContext blog = joins.Blog();
        await Same(
                joins.Posts.SelectMany(p => p.Tags.OrderBy(tag => tag.Label, StringComparer.Ordinal).Take(n)),
                blog.Set<Rel.Post>().SelectMany(p => p.Tags.OrderBy(tag => tag.Label).Take(n)),
                TagText,
                "each post's first two tags by label, through the join table",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // A18, A19: collections in a projection, bare and composed, as the whole result or a member, with each result's
    // identity a key or a row number.
    public static async Task Query_collections_Projected(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        var log = new QueryLog();
        await using Led.LedgerContext ledger = oracle.Ledger(log);

        IQueryable<NameOrdersTotals> projected = ledger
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
                .Select(c => new NameOrdersTotals(
                    c.Name,
                    c.Orders.OrderBy(o => o.PlacedOn).ToList(),
                    c.Orders.Select(o => o.Total).ToArray()
                ))
                .Select(ProjectedText),
        ];
        await WarningTurn.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            bool warned = Warned.Contains(oracle.Scope.Provider);
            int before = log.Statements;
            List<NameOrdersTotals> listed = await projected.ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(before + 1, log.Statements, "the two collections are read in one statement");
            List<NameOrdersTotals> again = await projected.ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(warned ? 0 : 1, log.Warnings(SideBySide), "the side-by-side Warning once after two executions");
            // A stream is a text of its own, which logs the warning once too.
            List<NameOrdersTotals> streamed = [];
            await foreach (
                NameOrdersTotals result in projected.AsAsyncEnumerable().WithCancellation(cancellation).ConfigureAwait(false)
            )
                streamed.Add(result);
            Check.Equal(warned ? 0 : 2, log.Warnings(SideBySide), "the side-by-side Warning once more for the stream");
            Warned.Add(oracle.Scope.Provider);

            LedgerOracle.SameOrder(expected, listed.Select(ProjectedText), "one result per customer in name order");
            LedgerOracle.SameOrder(expected, again.Select(ProjectedText), "the same results the second time");
            LedgerOracle.SameOrder(expected, streamed.Select(ProjectedText), "the same results streamed");
            NameOrdersTotals none = listed.Single(x => x.Name == "Cid");
            Check.True(none.Orders is { Count: 0 }, "an empty list for the customer with no order");
            Check.True(none.Totals is { Length: 0 }, "an empty array for the customer with no order");
        }
        finally
        {
            WarningTurn.Release();
        }

        await Composed(oracle, ledger, cancellation).ConfigureAwait(false);
        await Identified(oracle, ledger, cancellation).ConfigureAwait(false);

        await using JoinOracle joins = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Rel.BlogContext blog = joins.Blog();
        await Same(
                joins.Posts.Select(p => p.Tags),
                blog.Set<Rel.Post>().Select(p => p.Tags),
                TagsText,
                "each post's tags through the join table",
                cancellation
            )
            .ConfigureAwait(false);
        List<List<Rel.Tag>> labelled = await Same(
                joins.Posts.Select(p => p.Tags.OrderBy(tag => tag.Label, StringComparer.Ordinal).ToList()),
                blog.Set<Rel.Post>().Select(p => p.Tags.OrderBy(tag => tag.Label).ToList()),
                tags => string.Join(",", tags.Select(TagText)),
                "each post's tags in label order",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(labelled.Any(tags => tags.Count == 0), "a post with no tag has an empty list");
    }

    // A21: an entity-valued First or FirstOrDefault of a collection is the latest order, or null.
    public static async Task Query_collections_OneElement(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IEnumerable<NameLatest> expected = customers.Select(c => new NameLatest(
            c.Name,
            c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault()
        ));

        List<NameLatest> withDefault = await Same(
                expected,
                ledger.Customers.Select(c => new NameLatest(
                    c.Name,
                    c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault()
                )),
                LatestText,
                "FirstOrDefault: each customer's latest order",
                cancellation
            )
            .ConfigureAwait(false);
        List<NameLatest> first = await Same(
                expected,
                ledger.Customers.Select(c => new NameLatest(c.Name, c.Orders.OrderByDescending(o => o.PlacedOn).First())),
                LatestText,
                "First: each customer's latest order",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(withDefault.Single(x => x.Name == "Cid").Latest is null, "FirstOrDefault is null for no order");
        Check.True(first.Single(x => x.Name == "Cid").Latest is null, "First is null for no order");
    }

    // A22: a filter, an ordering, a page and a further Select after a Select that holds a collection.
    public static async Task Query_collections_AfterTheSelect(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        string n = "Bob";

        List<OrdersUpper> page = await ledger
            .Customers.Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()))
            .Where(x => x.Name != n)
            .OrderBy(x => x.Name)
            .Skip(1)
            .Take(2)
            .Select(x => new OrdersUpper(x.Orders, x.Name.ToUpper()))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameOrder(
            customers
                .Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()))
                .Where(x => x.Name != n)
                .OrderBy(x => x.Name, StringComparer.Ordinal)
                .Skip(1)
                .Take(2)
                .Select(x => new OrdersUpper(x.Orders, x.Name.ToUpperInvariant()))
                .Select(UpperText),
            page.Select(UpperText),
            "the page's two results with their whole collections"
        );
        Check.Equal(2, page.Count, "the page holds two results");

        Check.Equal(
            customers.Count,
            await ledger
                .Customers.Select(c => new NameOrders(c.Name, c.Orders.OrderBy(o => o.Id).ToList()))
                .CountAsync(cancellation)
                .ConfigureAwait(false),
            "CountAsync after the Select counts the customers"
        );
    }

    // A20: orders read through projected collections are tracked once per key; no navigation is marked loaded.
    public static async Task Query_collections_Tracking(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        decimal t = 20m;

        await using (Led.LedgerContext ledger = oracle.Ledger())
        {
            List<Owned> owned = await ledger
                .Customers.Select(c => new Owned(c, c.Orders.ToList(), c.Orders.Where(o => o.Total > t).ToList()))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            LedgerOracle.SameRows(
                customers.Select(c => new Owned(c, c.Orders, [.. c.Orders.Where(o => o.Total > t)])).Select(OwnedText),
                owned.Select(OwnedText),
                "each customer with its orders and its large orders"
            );
            foreach (IGrouping<int, Led.Order> same in owned.SelectMany(x => x.All.Concat(x.Large)).GroupBy(o => o.Id))
            {
                Check.Equal(
                    1,
                    same.Distinct(ReferenceEqualityComparer.Instance).Count(),
                    $"one object for order {same.Key} across the result"
                );
            }
            Check.True(
                owned.All(x => x.Large.All(large => x.All.Any(order => ReferenceEquals(order, large)))),
                "a large order is the object in the same customer's orders"
            );
            Check.Equal(
                customers.Count + customers.Sum(c => c.Orders.Count),
                ledger.StateManager.Entries.Count,
                "each customer and each of their orders tracked once"
            );
            foreach (Owned x in owned)
            {
                Check.True(
                    !ledger.Entry(x.Customer).Collection(c => c.Orders).IsLoaded,
                    $"customer {x.Customer.Id}'s orders are not marked loaded"
                );
            }
        }

        await using (Led.LedgerContext ledger = oracle.Ledger())
        {
            List<NameOrders> untracked = await ledger
                .Customers.AsNoTracking()
                .Select(c => new NameOrders(c.Name, c.Orders.ToList()))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(customers.Sum(c => c.Orders.Count), untracked.Sum(x => x.Orders.Count), "every order is read");
            Check.Equal(0, ledger.StateManager.Entries.Count, "a no-tracking query tracks nothing");
        }
    }

    // A23: a group's top orders, its best order and the best order's total, the NULL-key group included.
    public static async Task Query_collections_PerGroup(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Order> orders = oracle.Orders;

        List<GroupTop<int?>> byCustomer = await Same(
                orders
                    .GroupBy(o => o.CustomerId)
                    .Select(g => new GroupTop<int?>(
                        g.Key,
                        g.Count(),
                        g.OrderByDescending(o => o.Total).Take(2).ToList(),
                        g.OrderByDescending(o => o.Total).First(),
                        g.OrderByDescending(o => o.Total).First().Total
                    )),
                ledger
                    .Orders.GroupBy(o => o.CustomerId)
                    .Select(g => new GroupTop<int?>(
                        g.Key,
                        g.Count(),
                        g.OrderByDescending(o => o.Total).Take(2).ToList(),
                        g.OrderByDescending(o => o.Total).First(),
                        g.OrderByDescending(o => o.Total).First().Total
                    )),
                GroupText,
                "each customer's top two orders, best order and best total",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(byCustomer.Any(x => x.Key is null), "the orders with no customer are one group");

        await Same(
                orders.GroupBy(
                    o => o.CustomerId,
                    (k, g) =>
                        new GroupTop<int?>(
                            k,
                            g.Count(),
                            g.OrderByDescending(o => o.Total).Take(2).ToList(),
                            g.OrderByDescending(o => o.Total).First(),
                            g.OrderByDescending(o => o.Total).First().Total
                        )
                ),
                ledger.Orders.GroupBy(
                    o => o.CustomerId,
                    (k, g) =>
                        new GroupTop<int?>(
                            k,
                            g.Count(),
                            g.OrderByDescending(o => o.Total).Take(2).ToList(),
                            g.OrderByDescending(o => o.Total).First(),
                            g.OrderByDescending(o => o.Total).First().Total
                        )
                ),
                GroupText,
                "the same groups through GroupBy's result selector",
                cancellation
            )
            .ConfigureAwait(false);

        await Same(
                orders
                    .GroupBy(o => o.PlacedOn.Year)
                    .Select(g => new GroupTop<int>(
                        g.Key,
                        g.Count(),
                        g.OrderByDescending(o => o.Total).Take(2).ToList(),
                        g.OrderByDescending(o => o.Total).First(),
                        g.OrderByDescending(o => o.Total).First().Total
                    )),
                ledger
                    .Orders.GroupBy(o => o.PlacedOn.Year)
                    .Select(g => new GroupTop<int>(
                        g.Key,
                        g.Count(),
                        g.OrderByDescending(o => o.Total).Take(2).ToList(),
                        g.OrderByDescending(o => o.Total).First(),
                        g.OrderByDescending(o => o.Total).First().Total
                    )),
                GroupText,
                "each year's top two orders, best order and best total",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // UNION ALL keeps both copies of a customer the operands share: each copy holds its own whole collection, projected
    // or included, tracked or not.
    public static async Task Query_collections_Concatenated(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        decimal m = 0m;

        List<NameOrders> projected = await Same(
                customers.Concat(customers.Where(c => c.MinTotal > m)).Select(c => new NameOrders(c.Name, c.Orders)),
                ledger
                    .Customers.Concat(ledger.Customers.Where(c => c.MinTotal > m))
                    .Select(c => new NameOrders(c.Name, c.Orders)),
                NameOrdersText,
                "each copy of a customer the operands share, with its whole collection",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(
            projected.Count > customers.Count,
            "the operands share customers, so the result holds more rows than there are customers"
        );

        string expected(Led.Customer c) => $"{c.Id}|{OrdersText(c.Orders)}";
        IEnumerable<Led.Customer> both = customers.Concat(customers.Where(c => c.MinTotal > m));
        await using (Led.LedgerContext untracked = oracle.Ledger())
        {
            List<Led.Customer> copies = await untracked
                .Customers.AsNoTracking()
                .Concat(untracked.Customers.Where(c => c.MinTotal > m))
                .Include(c => c.Orders)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            LedgerOracle.SameRows(both.Select(expected), copies.Select(expected), "an untracked include after Concat");
        }
        await using (Led.LedgerContext tracked = oracle.Ledger())
        {
            List<Led.Customer> copies = await tracked
                .Customers.Concat(tracked.Customers.Where(c => c.MinTotal > m))
                .Include(c => c.Orders)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            LedgerOracle.SameRows(both.Select(expected), copies.Select(expected), "a tracked include after Concat");
        }
    }

    // A32: a projected list of each scalar kind the ledger's orders hold.
    public static async Task Query_collections_ScalarKinds(DatabaseServer server, CancellationToken cancellation)
    {
        await using LedgerOracle oracle = await LedgerOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Led.LedgerContext ledger = oracle.Ledger();
        IReadOnlyList<Led.Customer> c0 = oracle.Customers;
        IQueryable<Led.Customer> set = ledger.Customers;

        await Listed(
                c0,
                o => o.Id,
                set.Select(c => new IdValues<int>(c.Id, c.Orders.Select(o => o.Id).ToList())),
                "int",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.BackupId,
                set.Select(c => new IdValues<int?>(c.Id, c.Orders.Select(o => o.BackupId).ToList())),
                "int?",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => (long)o.Id,
                set.Select(c => new IdValues<long>(c.Id, c.Orders.Select(o => (long)o.Id).ToList())),
                "long",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.Total,
                set.Select(c => new IdValues<decimal>(c.Id, c.Orders.Select(o => o.Total).ToList())),
                "decimal",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.Note,
                set.Select(c => new IdValues<string?>(c.Id, c.Orders.Select(o => o.Note).ToList())),
                "string?",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.Reference,
                set.Select(c => new IdValues<Guid>(c.Id, c.Orders.Select(o => o.Reference).ToList())),
                "Guid",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.PlacedOn,
                set.Select(c => new IdValues<DateTime>(c.Id, c.Orders.Select(o => o.PlacedOn).ToList())),
                "DateTime",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.Stamped,
                set.Select(c => new IdValues<DateTimeOffset>(c.Id, c.Orders.Select(o => o.Stamped).ToList())),
                "DateTimeOffset",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.Day,
                set.Select(c => new IdValues<DateOnly>(c.Id, c.Orders.Select(o => o.Day).ToList())),
                "DateOnly",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.At,
                set.Select(c => new IdValues<TimeOnly>(c.Id, c.Orders.Select(o => o.At).ToList())),
                "TimeOnly",
                cancellation
            )
            .ConfigureAwait(false);
        await Listed(
                c0,
                o => o.Total > 0,
                set.Select(c => new IdValues<bool>(c.Id, c.Orders.Select(o => o.Total > 0).ToList())),
                "bool",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // A19: the bare navigation, a filtered selection holding nulls, a page, a filter through a reference navigation and
    // one reading the outer row.
    private static async Task Composed(LedgerOracle oracle, Led.LedgerContext ledger, CancellationToken cancellation)
    {
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        decimal t = 20m;
        int s = 1;
        int n = 2;
        string b = "Ann";

        List<List<Led.Order>> bare = await Same(
                customers.Select(c => c.Orders),
                ledger.Customers.Select(c => c.Orders),
                OrdersText,
                "each customer's orders",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(bare.Any(orders => orders.Count == 0), "the customer with no order has an empty list");

        List<IEnumerable<string?>> notes = await Same(
                customers.Select(c => c.Orders.Where(o => o.Total > t).Select(o => o.Note)),
                ledger.Customers.Select(c => c.Orders.Where(o => o.Total > t).Select(o => o.Note)),
                ValuesText,
                "the notes of each customer's large orders",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(notes.All(x => x is List<string?>), "a bare sequence is a list");
        Check.True(notes.Any(x => x.Contains(null)), "a NULL note is a null element");
        Check.True(notes.Any(x => !x.Any()), "a customer with no large order has an empty list");

        await Same(
                customers.Select(c => new IdOrders(c.Id, c.Orders.OrderBy(o => o.Id).Skip(s).Take(n).ToList())),
                ledger.Customers.Select(c => new IdOrders(c.Id, c.Orders.OrderBy(o => o.Id).Skip(s).Take(n).ToList())),
                x => $"{x.Id}:{string.Join(",", x.Orders.Select(o => o.Id))}",
                "a page of each customer's orders",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => c.Orders.Where(o => o.Backup?.Name == b).Select(o => o.Backup?.Name)),
                ledger.Customers.Select(c => c.Orders.Where(o => o.Backup!.Name == b).Select(o => o.Backup!.Name)),
                ValuesText,
                "a filter and a selection through the backup",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal)),
                ledger.Customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal)),
                OrdersText,
                "a filter reading the customer",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal).Select(o => o.Backup?.Name)),
                ledger.Customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal).Select(o => o.Backup!.Name)),
                ValuesText,
                "a filter reading the customer, then a selection through the backup",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // A19: the result's identity after a join, through an object holding the entity, over a distinct root, under a
    // page and for FirstAsync.
    private static async Task Identified(LedgerOracle oracle, Led.LedgerContext ledger, CancellationToken cancellation)
    {
        IReadOnlyList<Led.Customer> customers = oracle.Customers;
        IReadOnlyList<Led.Order> orders = oracle.Orders;
        int n = 3;

        await Same(
                customers
                    .Join(orders, c => (int?)c.Id, o => o.CustomerId, (c, o) => c)
                    .Select(c => new NameOrders(c.Name, c.Orders)),
                ledger
                    .Customers.Join(ledger.Orders, c => (int?)c.Id, o => o.CustomerId, (c, o) => c)
                    .Select(c => new NameOrders(c.Name, c.Orders)),
                NameOrdersText,
                "a customer per order after a join, each with its whole collection",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Select(c => new CustomerName(c, c.Name)).Select(x => new NameOrders(x.Name, x.Customer.Orders)),
                ledger.Customers.Select(c => new CustomerName(c, c.Name)).Select(x => new NameOrders(x.Name, x.Customer.Orders)),
                NameOrdersText,
                "the collection of an entity held in an object",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers.Distinct().Select(c => new NameOrders(c.Name, c.Orders)),
                ledger.Customers.Distinct().Select(c => new NameOrders(c.Name, c.Orders)),
                NameOrdersText,
                "a distinct root, each customer once",
                cancellation
            )
            .ConfigureAwait(false);
        await Same(
                customers
                    .Select(c => new CustomerName(c, c.Name))
                    .Distinct()
                    .Select(x => new NameOrders(x.Name, x.Customer.Orders)),
                ledger
                    .Customers.Select(c => new CustomerName(c, c.Name))
                    .Distinct()
                    .Select(x => new NameOrders(x.Name, x.Customer.Orders)),
                NameOrdersText,
                "a distinct projected root, each customer once",
                cancellation
            )
            .ConfigureAwait(false);

        List<NameOrders> paged = await ledger
            .Customers.OrderBy(c => c.Id)
            .Take(n)
            .Select(c => new NameOrders(c.Name, c.Orders))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        List<string> names = await ledger
            .Customers.OrderBy(c => c.Id)
            .Take(n)
            .Select(c => c.Name)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        LedgerOracle.SameOrder(
            names,
            paged.Select(x => x.Name),
            "Take(3) keeps the customers of the query without the collection"
        );
        LedgerOracle.SameOrder(
            customers.OrderBy(c => c.Id).Take(n).Select(c => new NameOrders(c.Name, c.Orders)).Select(NameOrdersText),
            paged.Select(NameOrdersText),
            "the first three customers with their whole collections"
        );

        NameOrders first = await ledger
            .Customers.OrderBy(c => c.Id)
            .Select(c => new NameOrders(c.Name, c.Orders))
            .FirstAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            NameOrdersText(new NameOrders(customers[0].Name, customers[0].Orders)),
            NameOrdersText(first),
            "FirstAsync returns the first customer with its whole collection"
        );
    }

    // The query's results, as text, equal the expected results in any order; returns them for further checks.
    private static async Task<List<T>> Same<T>(
        IEnumerable<T> expected,
        IQueryable<T> query,
        Func<T, string> text,
        string what,
        CancellationToken cancellation
    )
    {
        List<T> actual = await query.ToListAsync(cancellation).ConfigureAwait(false);
        LedgerOracle.SameRows(expected.Select(text), actual.Select(text), what);
        return actual;
    }

    private static Task<List<IdValues<T>>> Listed<T>(
        IEnumerable<Led.Customer> customers,
        Func<Led.Order, T> read,
        IQueryable<IdValues<T>> query,
        string kind,
        CancellationToken cancellation
    ) =>
        Same(
            customers.Select(c => new IdValues<T>(c.Id, [.. c.Orders.Select(read)])),
            query,
            x => $"{x.Id}:{ValuesText(x.Values)}",
            $"a list of {kind} per customer",
            cancellation
        );

    private sealed record NameOrdersTotals(string Name, List<Led.Order> Orders, decimal[] Totals);

    private sealed record NameOrders(string Name, List<Led.Order> Orders);

    private sealed record OrdersUpper(List<Led.Order> Orders, string Upper);

    private sealed record IdOrders(int Id, List<Led.Order> Orders);

    private sealed record CustomerName(Led.Customer Customer, string Name);

    private sealed record NameLatest(string Name, Led.Order? Latest);

    private sealed record Owned(Led.Customer Customer, List<Led.Order> All, List<Led.Order> Large);

    private sealed record GroupTop<TKey>(TKey Key, int N, List<Led.Order> Top, Led.Order Best, decimal BestTotal);

    private sealed record IdValues<T>(int Id, List<T> Values);

    private static string ProjectedText(NameOrdersTotals x) =>
        $"{x.Name}|{string.Join(",", x.Orders.Select(OrderText))}|{ValuesText(x.Totals)}";

    private static string NameOrdersText(NameOrders x) => $"{x.Name}|{OrdersText(x.Orders)}";

    private static string UpperText(OrdersUpper x) => $"{x.Upper}|{string.Join(",", x.Orders.Select(OrderText))}";

    private static string LatestText(NameLatest x) => $"{x.Name}|{OrderText(x.Latest)}";

    private static string OwnedText(Owned x) => $"{x.Customer.Id}|{OrdersText(x.All)}|{OrdersText(x.Large)}";

    private static string GroupText<TKey>(GroupTop<TKey> x) =>
        $"{Value(x.Key)}|{x.N}|{string.Join(",", x.Top.Select(OrderText))}|{OrderText(x.Best)}|{Value(x.BestTotal)}";

    // An unordered collection compares as a set: its elements' texts sorted.
    private static string OrdersText(IEnumerable<Led.Order> orders) =>
        string.Join(",", orders.Select(OrderText).Order(StringComparer.Ordinal));

    private static string ValuesText<T>(IEnumerable<T> values) =>
        string.Join(",", values.Select(v => Value(v)).Order(StringComparer.Ordinal));

    private static string TagsText(IEnumerable<Rel.Tag> tags) =>
        string.Join(",", tags.Select(TagText).Order(StringComparer.Ordinal));

    private static string TagText(Rel.Tag tag) => $"{tag.Id}:{tag.Label}";

    private static string Value(object? value) =>
        value switch
        {
            null => "null",
            decimal d => d.ToString("G29", CultureInfo.InvariantCulture),
            DateTime d => d.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset d => d.ToString("O", CultureInfo.InvariantCulture),
            TimeOnly at => at.Ticks.ToString(CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

    private static string OrderText(Led.Order? o) =>
        o is null
            ? "null"
            : string.Join(
                "|",
                o.Id,
                o.CustomerId,
                o.BackupId,
                Value(o.Total),
                Value(o.PlacedOn),
                Value(o.LocalStamp),
                Value(o.Stamped),
                Value(o.Day),
                Value(o.At),
                o.Status,
                o.Note ?? "null",
                o.Reference
            );

    // The statements a context sends and the warnings it logs.
    private sealed class QueryLog : ISimpleLogger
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

        public string CategoryName => "collection-queries";

        public int Warnings(string text)
        {
            lock (lines)
                return lines.Count(l => l.Level == LogLevel.Warning && l.Message == text);
        }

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
