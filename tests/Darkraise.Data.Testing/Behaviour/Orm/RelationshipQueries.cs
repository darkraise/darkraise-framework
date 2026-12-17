#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Testing.Query;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Queries and loads over the relationship model's seeded rows (JoinOracle), each compared with LINQ to Objects over the
// same rows in memory. The golden SQL of each form is in the core suite's query tests; these rows check what the server
// returns and what the context tracks.
public static class RelationshipQueries
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    // A14: navigation access joins the principal (INNER for a required relationship, LEFT for an optional one); reading
    // through a missing optional principal yields null, and a reference navigation projected is a tracked entity or null.
    public static async Task Query_graph_NavigationJoins(DatabaseServer server, CancellationToken cancellation)
    {
        await using JoinOracle oracle = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        string name = "Ann";
        await using (Rel.ShopContext shop = oracle.Shop())
        {
            JoinOracle.SameRows(
                oracle.Orders.Where(o => o.Customer.Name == name).Select(o => o.Id),
                await shop.Set<Rel.Order>()
                    .Where(o => o.Customer.Name == name)
                    .Select(o => o.Id)
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false),
                "orders filtered through their required customer"
            );
            JoinOracle.SameRows(
                oracle.Notes.Where(n => n.Customer?.Name == name).Select(n => n.Id),
                await shop.Set<Rel.Note>()
                    .Where(n => n.Customer!.Name == name)
                    .Select(n => n.Id)
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false),
                "notes filtered through their optional customer"
            );
            JoinOracle.SameRows(
                oracle.Notes.Select(n => $"{n.Id}:{n.Customer?.Name}"),
                (
                    await shop.Set<Rel.Note>()
                        .Select(n => new NoteName(n.Id, n.Customer!.Name))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false)
                ).Select(x => $"{x.Id}:{x.Name}"),
                "a projection through an optional customer reads null where there is none"
            );
            JoinOracle.SameOrder(
                oracle.Orders.OrderBy(o => o.Customer.Name).ThenByDescending(o => o.Id).Select(o => o.Id),
                await shop.Set<Rel.Order>()
                    .OrderBy(o => o.Customer.Name)
                    .ThenByDescending(o => o.Id)
                    .Select(o => o.Id)
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false),
                "orders ordered through their customer"
            );
            JoinOracle.SameRows(
                oracle.Notes.Where(n => n.Customer == null).Select(n => n.Id),
                await shop.Set<Rel.Note>()
                    .Where(n => n.Customer == null)
                    .Select(n => n.Id)
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false),
                "notes compared with null through their navigation"
            );
        }

        await using (Rel.ShopContext shop = oracle.Shop())
        {
            List<Rel.Customer?> customers = await shop.Set<Rel.Note>()
                .OrderBy(n => n.Id)
                .Select(n => n.Customer)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            JoinOracle.SameOrder(
                oracle.Notes.OrderBy(n => n.Id).Select(n => n.Customer?.Id),
                customers.Select(c => c?.Id),
                "the projected customers, null for a note with none"
            );
            foreach (Rel.Customer customer in customers.OfType<Rel.Customer>())
                Check.Equal(EntityState.Unchanged, shop.Entry(customer).State, $"projected customer {customer.Id} is tracked");
            Rel.Customer[] ann = [.. customers.OfType<Rel.Customer>().Where(c => c.Id == 1)];
            Check.Equal(2, ann.Length, "two notes name the first customer");
            Check.True(ReferenceEquals(ann[0], ann[1]), "one object per key across the projected customers");
        }
    }

    // A15: every row of §3.6's table returns what LINQ to Objects returns over the same rows, NULL keys included, and a
    // composite key with a NULL member on both sides matches as C# equality does.
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "An anonymous composite join key binds the constructor the query tree references (spec §3.6)."
    )]
    public static async Task Query_graph_JoinForms(DatabaseServer server, CancellationToken cancellation)
    {
        await using JoinOracle oracle = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using (JoinPairs pairs = oracle.Pairs())
        {
            DbSet<JoinLeft> lefts = pairs.Set<JoinLeft>();
            DbSet<JoinRight> rights = pairs.Set<JoinRight>();

            JoinOracle.SameRows(
                oracle.Lefts.Join(oracle.Rights, l => l.A, r => r.A, (l, r) => $"{l.Id}:{r.Id}"),
                Pairs(
                    await lefts
                        .Join(rights, l => l.A, r => r.A, (l, r) => new Pair(l.Id, (int?)r.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "Join on a nullable key"
            );
            JoinOracle.SameRows(
                oracle.Lefts.Join(oracle.Rights, l => new { l.A, l.B }, r => new { r.A, r.B }, (l, r) => $"{l.Id}:{r.Id}"),
                Pairs(
                    await lefts
                        .Join(rights, l => new { l.A, l.B }, r => new { r.A, r.B }, (l, r) => new Pair(l.Id, (int?)r.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "Join on a composite key with NULL members"
            );
            JoinOracle.SameRows(
                oracle
                    .Lefts.GroupJoin(oracle.Rights, l => l.A, r => r.A, (l, g) => new { l, g })
                    .SelectMany(x => x.g.DefaultIfEmpty(), (x, r) => $"{x.l.Id}:{r?.Id}"),
                Pairs(
                    await lefts
                        .GroupJoin(rights, l => l.A, r => r.A, (l, g) => new { l, g })
                        .SelectMany(x => x.g.DefaultIfEmpty(), (x, r) => new Pair(x.l.Id, (int?)r!.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "GroupJoin then SelectMany over DefaultIfEmpty"
            );
            JoinOracle.SameRows(
                oracle.Lefts.SelectMany(l => oracle.Rights.Where(r => r.A == l.A), (l, r) => $"{l.Id}:{r.Id}"),
                Pairs(
                    await lefts
                        .SelectMany(l => rights.Where(r => r.A == l.A), (l, r) => new Pair(l.Id, (int?)r.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a correlated set, NULL equal to NULL as in C#"
            );
            JoinOracle.SameRows(
                oracle.Lefts.SelectMany(
                    l => oracle.Rights.Where(r => r.A == l.A && r.Id > 2).DefaultIfEmpty(),
                    (l, r) => $"{l.Id}:{r?.Id}"
                ),
                Pairs(
                    await lefts
                        .SelectMany(
                            l => rights.Where(r => r.A == l.A && r.Id > 2).DefaultIfEmpty(),
                            (l, r) => new Pair(l.Id, (int?)r!.Id)
                        )
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a correlated set with DefaultIfEmpty"
            );
            JoinOracle.SameRows(
                oracle.Lefts.SelectMany(l => oracle.Rights, (l, r) => $"{l.Id}:{r.Id}"),
                Pairs(
                    await lefts
                        .SelectMany(l => rights, (l, r) => new Pair(l.Id, (int?)r.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over an uncorrelated set"
            );
        }

        decimal total = 15m;
        await using (Rel.ShopContext shop = oracle.Shop())
        {
            IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();
            JoinOracle.SameRows(
                oracle.Customers.SelectMany(c => c.Orders, (c, o) => $"{c.Id}:{o.Id}"),
                Pairs(
                    await customers
                        .SelectMany(c => c.Orders, (c, o) => new Pair(c.Id, (int?)o.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a collection navigation"
            );
            JoinOracle.SameRows(
                oracle.Customers.SelectMany(c => c.Orders.DefaultIfEmpty(), (c, o) => $"{c.Id}:{o?.Id}"),
                Pairs(
                    await customers
                        .SelectMany(c => c.Orders.DefaultIfEmpty(), (c, o) => new Pair(c.Id, (int?)o!.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a collection navigation with DefaultIfEmpty"
            );
            JoinOracle.SameRows(
                oracle.Customers.SelectMany(c => c.Orders.Where(o => o.Total > total), (c, o) => $"{c.Id}:{o.Id}"),
                Pairs(
                    await customers
                        .SelectMany(c => c.Orders.Where(o => o.Total > total), (c, o) => new Pair(c.Id, (int?)o.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a filtered collection navigation"
            );
            JoinOracle.SameRows(
                oracle.Customers.SelectMany(
                    c => c.Orders.Where(o => o.Total > total).DefaultIfEmpty(),
                    (c, o) => $"{c.Id}:{o?.Id}"
                ),
                Pairs(
                    await customers
                        .SelectMany(
                            c => c.Orders.Where(o => o.Total > total).DefaultIfEmpty(),
                            (c, o) => new Pair(c.Id, (int?)o!.Id)
                        )
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a filtered collection navigation with DefaultIfEmpty"
            );
            JoinOracle.SameRows(
                oracle.Orders.Join(oracle.Customers, o => o.CustomerId, c => c.Id, (o, c) => $"{o.Id}:{c.Id}"),
                Pairs(
                    await shop.Set<Rel.Order>()
                        .Join(customers, o => o.CustomerId, c => c.Id, (o, c) => new Pair(o.Id, (int?)c.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "Join of the shop's tables"
            );
        }

        await using (Rel.BlogContext blog = oracle.Blog())
        {
            IQueryable<Rel.Post> posts = blog.Set<Rel.Post>();
            JoinOracle.SameRows(
                oracle.Posts.SelectMany(p => p.Tags, (p, t) => $"{p.Id}:{t.Id}"),
                Pairs(
                    await posts
                        .SelectMany(p => p.Tags, (p, t) => new Pair(p.Id, (int?)t.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a skip navigation"
            );
            JoinOracle.SameRows(
                oracle.Posts.SelectMany(p => p.Tags.DefaultIfEmpty(), (p, t) => $"{p.Id}:{t?.Id}"),
                Pairs(
                    await posts
                        .SelectMany(p => p.Tags.DefaultIfEmpty(), (p, t) => new Pair(p.Id, (int?)t!.Id))
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false),
                    x => (x.L, x.R)
                ),
                "SelectMany over a skip navigation with DefaultIfEmpty"
            );
        }
    }

    // A17 and A18: an include tree is one statement; the graph holds each row once, a page and First count roots, and
    // tracking resolves one object per key while no-tracking tracks nothing.
    public static async Task Query_graph_Include(DatabaseServer server, CancellationToken cancellation)
    {
        await using JoinOracle oracle = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new StatementLog();
        await using (Rel.ShopContext shop = oracle.Shop(log: log))
        {
            List<Rel.Customer> customers = await shop.Set<Rel.Customer>()
                .Include(c => c.Orders)
                    .ThenInclude(o => o.Lines)
                .Include(c => c.Profile)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, log.Count, "one statement for the include tree");
            Check.Equal(JoinOracle.Graph(oracle.Customers), JoinOracle.Graph(customers.OrderBy(c => c.Id)), "the included graph");
            foreach (Rel.Customer customer in customers)
            {
                EntityEntry<Rel.Customer> entry = shop.Entry(customer);
                Check.True(entry.Collection(c => c.Orders).IsLoaded, $"customer {customer.Id}'s orders are loaded");
                Check.True(entry.Reference(c => c.Profile).IsLoaded, $"customer {customer.Id}'s profile is loaded");
                foreach (Rel.Order order in customer.Orders)
                {
                    Check.True(shop.Entry(order).Collection(o => o.Lines).IsLoaded, $"order {order.Id}'s lines are loaded");
                    Check.True(ReferenceEquals(customer, order.Customer), $"order {order.Id} holds its customer");
                }
            }
        }

        await using (Rel.ShopContext shop = oracle.Shop(log: log))
        {
            List<int> page = await shop.Set<Rel.Customer>()
                .OrderBy(c => c.Name)
                .Skip(2)
                .Take(3)
                .Select(c => c.Id)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            List<Rel.Customer> included = await Included(shop.Set<Rel.Customer>())
                .OrderBy(c => c.Name)
                .Skip(2)
                .Take(3)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            JoinOracle.SameOrder(page, included.Select(c => c.Id), "a page with the include holds the same roots");
            Check.Equal(
                JoinOracle.Graph(oracle.Customers.OrderBy(c => c.Name).Skip(2).Take(3)),
                JoinOracle.Graph(included),
                "the paged graph"
            );
        }

        await using (Rel.ShopContext shop = oracle.Shop())
        {
            Rel.Customer first = await shop.Set<Rel.Customer>()
                .Include(c => c.Orders)
                .OrderBy(c => c.Name)
                .FirstAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(
                JoinOracle.Graph(oracle.Customers.OrderBy(c => c.Name).Take(1).Select(c => Unlined(c))),
                JoinOracle.Graph([first]),
                "FirstAsync returns the first customer with all its orders"
            );
        }

        await using (Rel.ShopContext shop = oracle.Shop())
        {
            // A customer repeats once per order; each occurrence is one result holding all of the customer's orders.
            List<Rel.Customer> repeated = await shop.Set<Rel.Order>()
                .OrderBy(o => o.Id)
                .Select(o => o.Customer)
                .Include(c => c.Orders)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            JoinOracle.SameOrder(
                oracle.Orders.OrderBy(o => o.Id).Select(o => o.CustomerId),
                repeated.Select(c => c.Id),
                "one customer per order, in the orders' order"
            );
            foreach (Rel.Customer customer in repeated)
            {
                Check.Equal(
                    oracle.Orders.Count(o => o.CustomerId == customer.Id),
                    customer.Orders.Count,
                    $"customer {customer.Id} holds all its orders"
                );
            }
        }

        await using (Rel.ShopContext shop = oracle.Shop())
        {
            List<Rel.Order> orders = await shop.Set<Rel.Order>()
                .Include(o => o.Customer)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            foreach (IGrouping<int, Rel.Order> group in orders.GroupBy(o => o.CustomerId))
            {
                Check.Equal(
                    1,
                    group.Select(o => o.Customer).Distinct(ReferenceEqualityComparer.Instance).Count(),
                    $"one object for customer {group.Key} across the result"
                );
            }
            Check.Equal(
                oracle.Orders.Count + oracle.Orders.Select(o => o.CustomerId).Distinct().Count(),
                shop.StateManager.Entries.Count,
                "every order and each customer once are tracked"
            );
        }

        await using (Rel.ShopContext shop = oracle.Shop())
        {
            List<Rel.Customer> customers = await shop.Set<Rel.Customer>()
                .AsNoTracking()
                .Include(c => c.Orders)
                    .ThenInclude(o => o.Lines)
                .Include(c => c.Profile)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(0, shop.StateManager.Entries.Count, "a no-tracking include tracks nothing");
            Check.Equal(
                JoinOracle.Graph(oracle.Customers),
                JoinOracle.Graph(customers.OrderBy(c => c.Id)),
                "each collection holds each key once"
            );
            Check.True(
                customers.All(c => c.Orders.All(o => ReferenceEquals(c, o.Customer))),
                "an included order's customer is the customer holding it"
            );
        }
    }

    // A19: a filtered include loads per customer exactly the orders LINQ to Objects selects, and its values are
    // parameters: other values send the same text.
    public static async Task Query_graph_FilteredInclude(DatabaseServer server, CancellationToken cancellation)
    {
        await using JoinOracle oracle = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new StatementLog();
        foreach ((decimal total, int skip, int take) in new[] { (9m, 1, 2), (0m, 0, 1), (30m, 1, 5) })
        {
            await using Rel.ShopContext shop = oracle.Shop(log: log);
            List<Rel.Customer> customers = await shop.Set<Rel.Customer>()
                .Include(c => c.Orders.Where(o => o.Total > total).OrderBy(o => o.PlacedOn).Skip(skip).Take(take))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            string what = $"Total > {total}, Skip({skip}), Take({take})";
            Check.Equal(oracle.Customers.Count, customers.Count, $"{what}: every customer");
            foreach (Rel.Customer customer in customers)
            {
                JoinOracle.SameRows(
                    oracle
                        .Customers[customer.Id - 1]
                        .Orders.Where(o => o.Total > total)
                        .OrderBy(o => o.PlacedOn)
                        .Skip(skip)
                        .Take(take)
                        .Select(o => o.Id),
                    customer.Orders.Select(o => o.Id),
                    $"{what}: customer {customer.Id}'s orders"
                );
            }
        }
        IReadOnlyList<string> statements = log.Statements;
        Check.Equal(3, statements.Count, "one statement per query");
        Check.True(
            statements[0].Contains("ROW_NUMBER() OVER (PARTITION BY", StringComparison.Ordinal),
            "a ROW_NUMBER() statement"
        );
        Check.True(statements.All(s => s == statements[0]), "the filter's values are parameters: one text for all three");
    }

    // A20: a split query sends one statement per collection include plus the root's and returns the single query's graph;
    // the option makes it the default, AsSingleQuery overrides it, and streaming yields the same entities.
    public static async Task Query_graph_SplitQuery(DatabaseServer server, CancellationToken cancellation)
    {
        await using JoinOracle oracle = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        string expected = JoinOracle.Graph(oracle.Customers);

        var log = new StatementLog();
        await using (Rel.ShopContext shop = oracle.Shop(log: log))
        {
            List<Rel.Customer> customers = await Included(shop.Set<Rel.Customer>())
                .AsSplitQuery()
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(3, log.Count, "AsSplitQuery with two collection includes sends three statements");
            Check.Equal(expected, JoinOracle.Graph(customers.OrderBy(c => c.Id)), "the split graph");
        }

        log = new StatementLog();
        await using (Rel.ShopContext shop = oracle.Shop(log: log))
        {
            List<Rel.Customer> page = await Included(shop.Set<Rel.Customer>())
                .OrderBy(c => c.Name)
                .Skip(1)
                .Take(3)
                .AsSplitQuery()
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(3, log.Count, "a paged split query sends three statements");
            Check.Equal(
                JoinOracle.Graph(oracle.Customers.OrderBy(c => c.Name).Skip(1).Take(3)),
                JoinOracle.Graph(page),
                "the paged split graph"
            );
        }

        log = new StatementLog();
        await using (Rel.ShopContext shop = oracle.Shop(QuerySplittingBehavior.SplitQuery, log))
        {
            List<Rel.Customer> customers = await Included(shop.Set<Rel.Customer>())
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(3, log.Count, "UseQuerySplittingBehavior(SplitQuery) makes splitting the default");
            Check.Equal(expected, JoinOracle.Graph(customers.OrderBy(c => c.Id)), "the default split graph");
        }

        log = new StatementLog();
        await using (Rel.ShopContext shop = oracle.Shop(QuerySplittingBehavior.SplitQuery, log))
        {
            List<Rel.Customer> customers = await Included(shop.Set<Rel.Customer>())
                .AsSingleQuery()
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, log.Count, "AsSingleQuery overrides the option");
            Check.Equal(expected, JoinOracle.Graph(customers.OrderBy(c => c.Id)), "the single graph");
        }

        await using (Rel.ShopContext shop = oracle.Shop())
        {
            // The raw text lists two columns of one type the other way round: the split root still reads them by name.
            List<Rel.Order> raw = await shop.Set<Rel.Order>()
                .FromSqlRaw(oracle.Scope.Quoted("SELECT \"CustomerId\", \"Id\", \"Total\", \"PlacedOn\" FROM \"Order\""))
                .Include(o => o.Lines)
                .AsSplitQuery()
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            JoinOracle.SameRows(
                oracle.Orders.Select(o => $"{o.Id}:{o.CustomerId}:{string.Join(',', o.Lines.Select(l => l.LineNo).Order())}"),
                raw.Select(o => $"{o.Id}:{o.CustomerId}:{string.Join(',', o.Lines.Select(l => l.LineNo).Order())}"),
                "a raw root split from its collection"
            );
        }

        await using (Rel.ShopContext shop = oracle.Shop())
        {
            List<Rel.Customer> streamed = [];
            await foreach (
                Rel.Customer customer in Included(shop.Set<Rel.Customer>())
                    .AsSplitQuery()
                    .AsAsyncEnumerable()
                    .WithCancellation(cancellation)
                    .ConfigureAwait(false)
            )
            {
                streamed.Add(customer);
            }
            Check.Equal(expected, JoinOracle.Graph(streamed.OrderBy(c => c.Id)), "the streamed split graph");
        }
    }

    // A21: reference, collection and skip-navigation loads track, fix up and set IsLoaded; Query() composes; a detached
    // entry throws; a null foreign key or a loaded navigation sends nothing.
    public static async Task Query_graph_ExplicitLoading(DatabaseServer server, CancellationToken cancellation)
    {
        await using JoinOracle oracle = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new StatementLog();
        await using (Rel.ShopContext shop = oracle.Shop(log: log))
        {
            Rel.Order order = await shop.Set<Rel.Order>().SingleAsync(o => o.Id == 5, cancellation).ConfigureAwait(false);
            ReferenceEntry<Rel.Order, Rel.Customer> reference = shop.Entry(order).Reference(o => o.Customer);
            Check.True(!reference.IsLoaded, "the reference starts unloaded");
            await reference.LoadAsync(cancellation).ConfigureAwait(false);
            Check.Equal(2, order.Customer?.Id ?? 0, "the loaded customer");
            Check.Equal(EntityState.Unchanged, shop.Entry(order.Customer!).State, "the loaded customer is tracked");
            Check.True(order.Customer!.Orders.Contains(order), "fix-up puts the order in its customer's orders");
            Check.True(reference.IsLoaded, "the reference is loaded");

            CollectionEntry<Rel.Customer, Rel.Order> orders = shop.Entry(order.Customer).Collection(c => c.Orders);
            await orders.LoadAsync(cancellation).ConfigureAwait(false);
            JoinOracle.SameRows(
                oracle.Customers[1].Orders.Select(o => o.Id),
                order.Customer.Orders.Select(o => o.Id),
                "the loaded collection"
            );
            Check.True(orders.IsLoaded, "the collection is loaded");

            int sent = log.Count;
            await orders.LoadAsync(cancellation).ConfigureAwait(false);
            await reference.LoadAsync(cancellation).ConfigureAwait(false);
            Check.Equal(sent, log.Count, "a loaded navigation's LoadAsync sends nothing");

            decimal total = 20m;
            JoinOracle.SameRows(
                oracle.Customers[0].Orders.Where(o => o.Total > total).Select(o => o.Id),
                (
                    await shop.Entry(
                            await shop.Set<Rel.Customer>().SingleAsync(c => c.Id == 1, cancellation).ConfigureAwait(false)
                        )
                        .Collection(c => c.Orders)
                        .Query()
                        .Where(o => o.Total > total)
                        .ToListAsync(cancellation)
                        .ConfigureAwait(false)
                ).Select(o => o.Id),
                "Query() composed with Where"
            );

            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => shop.Entry(new Rel.Order()).Reference(o => o.Customer).LoadAsync(cancellation),
                    "a detached entry's reference load"
                )
                .ConfigureAwait(false);
            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => shop.Entry(new Rel.Customer()).Collection(c => c.Orders).LoadAsync(cancellation),
                    "a detached entry's collection load"
                )
                .ConfigureAwait(false);

            var note = new Rel.Note();
            shop.Add(note);
            sent = log.Count;
            ReferenceEntry<Rel.Note, Rel.Customer> noteCustomer = shop.Entry(note).Reference(n => n.Customer);
            await noteCustomer.LoadAsync(cancellation).ConfigureAwait(false);
            Check.Equal(sent, log.Count, "an added note with a null foreign key sends nothing");
            Check.True(noteCustomer.IsLoaded && note.Customer is null, "and is loaded, with no customer");

            var added = new Rel.Order
            {
                CustomerId = 3,
                Total = 1m,
                PlacedOn = Day,
            };
            shop.Add(added);
            await shop.Entry(added).Reference(o => o.Customer).LoadAsync(cancellation).ConfigureAwait(false);
            Check.Equal(3, added.Customer?.Id ?? 0, "an added order's existing customer is loaded");
            Check.Equal(EntityState.Unchanged, shop.Entry(added.Customer!).State, "and tracked");
        }

        await using (Rel.BlogContext blog = oracle.Blog())
        {
            Rel.Post post = await blog.Set<Rel.Post>().SingleAsync(p => p.Id == 1, cancellation).ConfigureAwait(false);
            CollectionEntry<Rel.Post, Rel.Tag> tags = blog.Entry(post).Collection(p => p.Tags);
            await tags.LoadAsync(cancellation).ConfigureAwait(false);
            JoinOracle.SameRows(
                oracle.Posts[0].Tags.Select(t => t.Id),
                post.Tags.Select(t => t.Id),
                "the loaded skip navigation"
            );
            Check.True(tags.IsLoaded, "the skip navigation is loaded");
            Check.True(post.Tags.All(t => t.Posts.Contains(post)), "fix-up puts the post in each tag's posts");
            Check.True(
                blog.StateManager.Entries.Count(e => e.EntityType.Name == "PostTag" && e.State == EntityState.Unchanged)
                    == post.Tags.Count,
                "the join rows are tracked Unchanged"
            );
        }
    }

    // A12, the query half: a shadow foreign key filters, projects and includes through EF.Property, its name is part of
    // the query's shape, and a name that is not a constant is refused before any statement.
    public static async Task Query_graph_ShadowKeyQuery(DatabaseServer server, CancellationToken cancellation)
    {
        await using JoinOracle oracle = await JoinOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new StatementLog();
        await using Rel.ShopContext shop = oracle.Shop(log: log);
        int id = 1;

        List<Rel.Note> notes = await shop.Set<Rel.Note>()
            .Where(n => EF.Property<int?>(n, "CustomerId") == id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        JoinOracle.SameRows(
            oracle.Notes.Where(n => n.Customer?.Id == id).Select(n => n.Id),
            notes.Select(n => n.Id),
            "notes filtered by their shadow key"
        );
        foreach (Rel.Note note in notes)
        {
            Check.Equal(EntityState.Unchanged, shop.Entry(note).State, $"note {note.Id} is tracked");
            Check.Equal<object?>(id, shop.Entry(note).Property("CustomerId").CurrentValue, $"note {note.Id}'s shadow key");
        }

        JoinOracle.SameRows(
            oracle.Notes.Where(n => n.Customer is null).Select(n => n.Id),
            await shop.Set<Rel.Note>()
                .Where(n => EF.Property<int?>(n, "CustomerId") == null)
                .Select(n => n.Id)
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "notes whose shadow key is null"
        );
        JoinOracle.SameRows(
            oracle.Notes.Select(n => n.Customer?.Id),
            await shop.Set<Rel.Note>()
                .Select(n => EF.Property<int?>(n, "CustomerId"))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the shadow key projected"
        );
        JoinOracle.SameRows(
            oracle.Notes.Where(n => n.Id == id).Select(n => n.Id),
            await shop.Set<Rel.Note>()
                .Where(n => EF.Property<int>(n, "Id") == id)
                .Select(n => n.Id)
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the same filter naming another property"
        );

        await using (Rel.ShopContext fresh = oracle.Shop())
        {
            List<Rel.Note> included = await fresh
                .Set<Rel.Note>()
                .Include(n => n.Customer)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            JoinOracle.SameRows(
                oracle.Notes.Select(n => $"{n.Id}:{n.Customer?.Id}"),
                included.Select(n => $"{n.Id}:{n.Customer?.Id}"),
                "notes with their included customers, none where the shadow key is null"
            );
        }

        string name = "CustomerId";
        int sent = log.Count;
        await Check
            .ThrowsAsync<NotSupportedException>(
                () => shop.Set<Rel.Note>().Where(n => EF.Property<int?>(n, name) == id).ToListAsync(cancellation),
                "a property name that is not a constant"
            )
            .ConfigureAwait(false);
        Check.Equal(sent, log.Count, "the refusal sends nothing");
    }

    private static IQueryable<Rel.Customer> Included(IQueryable<Rel.Customer> customers) =>
        customers.Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Profile);

    // A seeded customer's orders without their lines, for a query that includes the orders alone.
    private static Rel.Customer Unlined(Rel.Customer customer) =>
        new() { Id = customer.Id, Orders = [.. customer.Orders.Select(o => new Rel.Order { Id = o.Id })] };

    // Constructor projections: an anonymous type's tree raises IL2026 in the NativeAOT host.
    private sealed record Pair(int L, int? R);

    private sealed record NoteName(int Id, string? Name);

    private static IEnumerable<string> Pairs<T>(IEnumerable<T> rows, Func<T, (int L, int? R)> pair) =>
        rows.Select(row => pair(row) is var (l, r) ? $"{l}:{r}" : "");
}
#endif
