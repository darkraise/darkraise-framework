#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Logging;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Saving graphs of the relationship model against the server. Each row but Fixup runs twice: with the PostgreSQL default,
// which chains a save's statements, and as <name>_round_trip with UseChainedSaves(false), a round trip per level.
public static class Relationships
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    public static Task Save_graph_GraphInsert(DatabaseServer server, CancellationToken cancellation) =>
        GraphInsert(server, true, cancellation);

    public static Task Save_graph_GraphInsert_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        GraphInsert(server, false, cancellation);

    public static Task Save_graph_NavigationChanges(DatabaseServer server, CancellationToken cancellation) =>
        NavigationChanges(server, true, cancellation);

    public static Task Save_graph_NavigationChanges_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        NavigationChanges(server, false, cancellation);

    public static Task Save_graph_Cascade(DatabaseServer server, CancellationToken cancellation) =>
        Cascade(server, true, cancellation);

    public static Task Save_graph_Cascade_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        Cascade(server, false, cancellation);

    public static Task Save_graph_SetNullAndRestrict(DatabaseServer server, CancellationToken cancellation) =>
        SetNullAndRestrict(server, true, cancellation);

    public static Task Save_graph_SetNullAndRestrict_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        SetNullAndRestrict(server, false, cancellation);

    public static Task Save_graph_Severed(DatabaseServer server, CancellationToken cancellation) =>
        Severed(server, true, cancellation);

    public static Task Save_graph_Severed_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        Severed(server, false, cancellation);

    public static Task Save_graph_Cycles(DatabaseServer server, CancellationToken cancellation) =>
        Cycles(server, true, cancellation);

    public static Task Save_graph_Cycles_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        Cycles(server, false, cancellation);

    public static Task Save_graph_ShadowKeys(DatabaseServer server, CancellationToken cancellation) =>
        ShadowKeys(server, true, cancellation);

    public static Task Save_graph_ShadowKeys_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        ShadowKeys(server, false, cancellation);

    public static Task Save_graph_ManyToMany(DatabaseServer server, CancellationToken cancellation) =>
        ManyToMany(server, true, cancellation);

    public static Task Save_graph_ManyToMany_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        ManyToMany(server, false, cancellation);

    public static Task Save_graph_ChainFailures(DatabaseServer server, CancellationToken cancellation) =>
        ChainFailures(server, true, cancellation);

    public static Task Save_graph_ChainFailures_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        ChainFailures(server, false, cancellation);

    public static Task Save_graph_ForeignKeyViolation(DatabaseServer server, CancellationToken cancellation) =>
        ForeignKeyViolation(server, true, cancellation);

    public static Task Save_graph_ForeignKeyViolation_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        ForeignKeyViolation(server, false, cancellation);

    // A6: tracking queries connect orders and customers in either order; a no-tracking query connects nothing.
    public static async Task Save_graph_Fixup(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using (var seed = Shop(scope, true))
        {
            await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            for (int c = 0; c < 2; c++)
                seed.Add(Customer("c" + c, orders: 2));
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }

        await using (var context = Shop(scope, true))
        {
            List<Rel.Order> orders = await context.Set<Rel.Order>().ToListAsync(cancellation).ConfigureAwait(false);
            List<Rel.Customer> customers = await context.Set<Rel.Customer>().ToListAsync(cancellation).ConfigureAwait(false);
            CheckConnected(customers, orders, "orders, then customers");
        }
        await using (var context = Shop(scope, true))
        {
            List<Rel.Customer> customers = await context.Set<Rel.Customer>().ToListAsync(cancellation).ConfigureAwait(false);
            List<Rel.Order> orders = await context.Set<Rel.Order>().ToListAsync(cancellation).ConfigureAwait(false);
            CheckConnected(customers, orders, "customers, then orders");
        }
        await using (var context = Shop(scope, true))
        {
            List<Rel.Customer> customers = await context.Set<Rel.Customer>().ToListAsync(cancellation).ConfigureAwait(false);
            List<Rel.Order> loose = await context.Set<Rel.Order>().AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(4, loose.Count, "orders the no-tracking query returns");
            Check.True(customers.All(c => c.Orders.Count == 0), "a no-tracking query adds no order to a tracked customer");
            Check.True(loose.All(o => o.Customer is null), "a no-tracking query connects no order to a tracked customer");
        }
        await RequiredStateChangesAsync(scope, cancellation).ConfigureAwait(false);
        await RefusedEditsTakenBackAsync(scope, cancellation).ConfigureAwait(false);
        await OrphansDeletedAtTheSaveAsync(scope, cancellation).ConfigureAwait(false);
        await using ServerScope trees = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await OptionalStateChangesAsync(trees, cancellation).ConfigureAwait(false);
    }

    // A changed reference, collection or foreign key is saved although Update or a state follows it, Unchanged discards an
    // edit, and a saved delete leaves its principal's collection.
    private static async Task RequiredStateChangesAsync(ServerScope scope, CancellationToken cancellation)
    {
        foreach (string change in (string[])["reference", "collection", "key"])
        {
            await using var context = Shop(scope, true);
            List<Rel.Customer> customers = await context
                .Set<Rel.Customer>()
                .Include(c => c.Orders)
                .OrderBy(c => c.Id)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            (Rel.Customer from, Rel.Customer to) =
                customers[0].Orders.Count > 0 ? (customers[0], customers[1]) : (customers[1], customers[0]);
            Rel.Order order = from.Orders.First();
            switch (change)
            {
                case "reference":
                    order.Customer = to;
                    break;
                case "collection":
                    from.Orders.Remove(order);
                    to.Orders.Add(order);
                    break;
                default:
                    order.CustomerId = to.Id;
                    break;
            }
            context.Update(order);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(
                order.Customer == to && to.Orders.Contains(order) && !from.Orders.Contains(order),
                $"both sides of a {change}"
            );
            Check.Equal(
                1L,
                await CountAsync(scope, $"\"Order\" WHERE \"Id\" = {order.Id} AND \"CustomerId\" = {to.Id}", cancellation)
                    .ConfigureAwait(false),
                $"the row of a changed {change} followed by Update"
            );

            order.Customer = from;
            order.Total += 1m;
            decimal total = order.Total - 1m;
            context.Entry(order).State = EntityState.Unchanged;
            Check.Equal(0, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows a discarded edit writes");
            Check.True(
                order.Customer == to && order.Total == total && order.CustomerId == to.Id,
                "the discarded edit is restored"
            );
        }

        await using (var context = Shop(scope, true))
        {
            Rel.Order order = await context
                .Set<Rel.Order>()
                .Include(o => o.Customer)
                .OrderBy(o => o.Id)
                .FirstAsync(cancellation)
                .ConfigureAwait(false);
            Rel.Customer customer = order.Customer;
            context.Remove(order);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(!customer.Orders.Contains(order), "a saved delete leaves its principal's collection");
        }
    }

    // Edits a refused save applied in part, taken back before the next save: the rows keep their keys and none is lost.
    private static async Task RefusedEditsTakenBackAsync(ServerScope scope, CancellationToken cancellation)
    {
        await using (var seed = Shop(scope, true))
        {
            foreach (Rel.Customer customer in await seed.Set<Rel.Customer>().ToListAsync(cancellation).ConfigureAwait(false))
                customer.Profile = new Rel.Profile { Bio = customer.Name };
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        const string Orders = "SELECT \"Id\", \"CustomerId\" FROM \"Order\" ORDER BY \"Id\"";
        const string Profiles = "SELECT \"CustomerId\", \"Bio\" FROM \"Profile\" ORDER BY \"CustomerId\"";
        string orders = await ListAsync(scope, Orders, cancellation).ConfigureAwait(false);
        string profiles = await ListAsync(scope, Profiles, cancellation).ConfigureAwait(false);

        await using var context = Shop(scope, true);
        List<Rel.Customer> customers = await context
            .Set<Rel.Customer>()
            .Include(c => c.Orders)
            .Include(c => c.Profile)
            .OrderBy(c => c.Id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Rel.Customer from = customers.OrderByDescending(c => c.Orders.Count).First();
        Rel.Customer to = customers.First(c => c != from);
        Check.True(from.Orders.Count >= 2, "a customer with two orders to move");
        (Rel.Order byReference, Rel.Order byCollections) = (from.Orders.ElementAt(0), from.Orders.ElementAt(1));
        // Tracked after the edited entries, so the detection applies their edits before this one's refusal.
        var refuser = new Rel.Customer { Id = -1, Name = "refuser" };
        context.Attach(refuser);

        byReference.Customer = to;
        from.Orders.Remove(byCollections);
        to.Orders.Add(byCollections);
        var duplicate = new Rel.Order { Id = byReference.Id };
        refuser.Orders.Add(duplicate);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => context.SaveChangesAsync(cancellation),
                "a duplicate key refuses the save"
            )
            .ConfigureAwait(false);
        refuser.Orders.Remove(duplicate);
        context.Entry(refuser).State = EntityState.Detached;
        byReference.Customer = from;
        to.Orders.Remove(byCollections);
        from.Orders.Add(byCollections);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            orders,
            await ListAsync(scope, Orders, cancellation).ConfigureAwait(false),
            "orders moved back after a refused save"
        );

        Rel.Profile kept = from.Profile!;
        from.Profile = to.Profile;
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => context.SaveChangesAsync(cancellation),
                "a profile cannot change its key"
            )
            .ConfigureAwait(false);
        from.Profile = kept;
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            profiles,
            await ListAsync(scope, Profiles, cancellation).ConfigureAwait(false),
            "profiles after a refused move"
        );
    }

    // Orphans of required Cascade relationships wait for the save: an order put back keeps its row, one left out is
    // deleted with its lines, and a displaced passport set back keeps its row while its replacement is not inserted.
    private static async Task OrphansDeletedAtTheSaveAsync(ServerScope scope, CancellationToken cancellation)
    {
        int customerId;
        await using (var seed = Shop(scope, true))
        {
            Rel.Customer seeded = Customer("orphans", orders: 2, lines: 2);
            seeded.Passport = new Rel.Passport { Number = "kept" };
            seed.Add(seeded);
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
            customerId = seeded.Id;
        }

        await using var context = Shop(scope, true);
        Rel.Customer customer = await context
            .Set<Rel.Customer>()
            .Include(c => c.Orders)
                .ThenInclude(o => o.Lines)
            .Include(c => c.Passport)
            .Where(c => c.Id == customerId)
            .SingleAsync(cancellation)
            .ConfigureAwait(false);
        Rel.Order[] orders = [.. customer.Orders.OrderBy(o => o.Id)];
        (Rel.Order putBack, Rel.Order orphan) = (orders[0], orders[1]);
        Rel.Passport passport = customer.Passport!;
        var displacing = new Rel.Passport { Number = "displacing" };

        customer.Orders.Remove(putBack);
        customer.Orders.Remove(orphan);
        customer.Passport = displacing;
        context.StateManager.DetectChanges();
        Check.Equal(EntityState.Unchanged, context.Entry(putBack).State, "an orphaned order waits for the save");
        Check.Equal(EntityState.Unchanged, context.Entry(passport).State, "a displaced passport waits for the save");
        customer.Orders.Add(putBack);
        customer.Passport = passport;

        Check.Equal(
            3,
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false),
            "rows the save writes: the orphan and its two lines"
        );
        Check.True(
            putBack.Customer == customer && customer.Orders.Contains(putBack) && !customer.Orders.Contains(orphan),
            "the order put back is connected and the orphan is gone"
        );
        Check.Equal(EntityState.Detached, context.Entry(displacing).State, "the displacing passport is not inserted");
        Check.Equal(
            $"{putBack.Id}:{customerId}",
            await ListAsync(
                    scope,
                    $"SELECT \"Id\", \"CustomerId\" FROM \"Order\" WHERE \"CustomerId\" = {customerId}",
                    cancellation
                )
                .ConfigureAwait(false),
            "the order put back keeps its row and the orphan's is deleted"
        );
        Check.Equal(
            $"{putBack.Id}:1,{putBack.Id}:2",
            await ListAsync(
                    scope,
                    $"SELECT \"OrderId\", \"LineNo\" FROM \"Line\" WHERE \"OrderId\" IN ({putBack.Id}, {orphan.Id}) ORDER BY \"OrderId\", \"LineNo\"",
                    cancellation
                )
                .ConfigureAwait(false),
            "the orphan's lines are deleted with it"
        );
        Check.Equal(
            $"{passport.Id}:kept",
            await ListAsync(
                    scope,
                    $"SELECT \"Id\", \"Number\" FROM \"Passport\" WHERE \"CustomerId\" = {customerId}",
                    cancellation
                )
                .ConfigureAwait(false),
            "the passport set back keeps its row"
        );
    }

    private static async Task OptionalStateChangesAsync(ServerScope scope, CancellationToken cancellation)
    {
        var child = new Rel.Folder();
        var root = new Rel.Folder { Children = { child } };
        await using var context = new Rel.TreeContext(Options<Rel.TreeContext>(scope, true));
        await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        context.Add(root);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

        foreach (bool byReference in (bool[])[true, false])
        {
            if (byReference)
                child.Parent = null;
            else
                root.Children.Remove(child);
            context.Entry(child).State = EntityState.Modified;
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(child is { Parent: null, ParentId: null } && root.Children.Count == 0, "both sides of a severed folder");
            Check.Equal(
                1L,
                await CountAsync(scope, $"\"Folder\" WHERE \"Id\" = {child.Id} AND \"ParentId\" IS NULL", cancellation)
                    .ConfigureAwait(false),
                "the row of a severed folder followed by a state change"
            );

            child.ParentId = root.Id;
            context.Update(child);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(child.Parent == root && root.Children.Contains(child), "both sides of a folder joined by its key");
        }
    }

    // A5 and A22: a seven-entity graph inserts with its keys flowing; a mixed graph of identity, Guid keys, a generated
    // timestamp and an update saves.
    private static async Task GraphInsert(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var log = new RoundTrips();
        int firstId;
        await using (var context = Shop(scope, chained, log))
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            Rel.Customer customer = Customer("Ann", orders: 2, lines: 2);
            context.Add(customer);
            Check.Equal(
                7,
                context.StateManager.Entries.Count(entry => entry.State == EntityState.Added),
                "Added entries the graph tracks"
            );

            int before = log.Count;
            Check.Equal(7, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows the save writes");
            // Chained saves are PostgreSQL's alone: the others save a round trip per level.
            Check.Equal(
                chained && scope.By(postgres: true, mysql: false, sqlserver: false) ? 2 : 4,
                log.Count - before,
                "round trips of the save: its batches and the COMMIT"
            );
            Check.True(customer.Id > 0, "the customer's generated key is read back");
            foreach (Rel.Order order in customer.Orders)
            {
                Check.Equal(customer.Id, order.CustomerId, "an order's foreign key");
                Check.True(order.Lines.All(line => line.OrderId == order.Id), "each line's foreign key is its order's key");
            }
            firstId = customer.Id;
        }
        Check.Equal(
            4L,
            await CountAsync(
                    scope,
                    $"\"Line\" l JOIN \"Order\" o ON o.\"Id\" = l.\"OrderId\" WHERE o.\"CustomerId\" = {firstId}",
                    cancellation
                )
                .ConfigureAwait(false),
            "lines on the server under the customer's orders"
        );

        await using (var context = Shop(scope, chained))
        {
            Rel.Customer existing = await context
                .Set<Rel.Customer>()
                .SingleAsync(c => c.Id == firstId, cancellation)
                .ConfigureAwait(false);
            existing.Name = "Ann B";
            var fresh = new Rel.Customer { Name = "Bob" };
            var item = new Rel.Item { Customer = fresh };
            var badge = new Rel.Badge { Item = item };
            context.Add(badge);

            Check.Equal(4, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows the mixed save writes");
            Check.True(item.Id != Guid.Empty, "the item's Guid key is assigned");
            Check.True(item.Stamp != default, "the generated timestamp is read back");
            Check.Equal(fresh.Id, item.CustomerId, "the item's foreign key is the new customer's generated key");
            Check.Equal(item.Id, badge.ItemId, "the badge's foreign key is the item's Guid key");
            Check.True(badge.Id > 0, "the badge's generated key is read back");
            Check.Equal(
                1L,
                await CountAsync(
                        scope,
                        $"\"Badge\" b JOIN \"Item\" i ON i.\"Id\" = b.\"ItemId\" WHERE i.\"CustomerId\" = {fresh.Id} "
                            + $"AND b.\"Id\" = {badge.Id}",
                        cancellation
                    )
                    .ConfigureAwait(false),
                "the badge on the server under the new customer's item"
            );
        }
        Check.Equal(
            1L,
            await CountAsync(scope, $"\"Customer\" WHERE \"Id\" = {firstId} AND \"Name\" = 'Ann B'", cancellation)
                .ConfigureAwait(false),
            "the update in the mixed save"
        );
    }

    // A7: navigation, foreign-key and collection changes are detected and saved.
    private static async Task NavigationChanges(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using (var seed = Shop(scope, chained))
        {
            await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            Rel.Customer first = Customer("a", orders: 2);
            seed.Add(first);
            seed.Add(Customer("b", orders: 1));
            seed.Add(new Rel.Note { Customer = first });
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }

        await using var context = Shop(scope, chained);
        List<Rel.Customer> customers = await context
            .Set<Rel.Customer>()
            .OrderBy(c => c.Name)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        List<Rel.Order> orders = await context
            .Set<Rel.Order>()
            .OrderBy(o => o.Id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Rel.Note note = await context.Set<Rel.Note>().SingleAsync(cancellation).ConfigureAwait(false);
        (Rel.Customer a, Rel.Customer b) = (customers[0], customers[1]);
        Rel.Order[] ofA = [.. orders.Where(o => o.CustomerId == a.Id)];
        (Rel.Order byNavigation, Rel.Order byKey) = (ofA[0], ofA[1]);
        Rel.Order toNew = orders.Single(o => o.CustomerId == b.Id);
        Check.True(ReferenceEquals(a, note.Customer), "the note is connected to its customer");

        byNavigation.Customer = b;
        byKey.CustomerId = b.Id;
        var added = new Rel.Order { Total = 3m, PlacedOn = Day };
        a.Orders.Add(added);
        note.Customer = null;
        var fresh = new Rel.Customer { Name = "c" };
        toNew.Customer = fresh;
        context.StateManager.DetectChanges();

        Check.Equal(b.Id, byNavigation.CustomerId, "a set navigation sets the foreign key");
        Check.True(b.Orders.Contains(byNavigation) && !a.Orders.Contains(byNavigation), "a set navigation moves the order");
        Check.True(ReferenceEquals(b, byKey.Customer), "a set foreign key sets the navigation");
        Check.True(b.Orders.Contains(byKey) && !a.Orders.Contains(byKey), "a set foreign key moves the order");
        Check.Equal(EntityState.Modified, context.Entry(byKey).State, "a moved order is Modified");
        Check.Equal(EntityState.Added, context.Entry(added).State, "an order added to a collection is Added");
        Check.True(ReferenceEquals(a, added.Customer), "an order added to a collection gets its navigation");
        Check.Equal(EntityState.Modified, context.Entry(note).State, "a note whose navigation is cleared is Modified");
        Check.Equal<object?>(null, context.Entry(note).Property("CustomerId").CurrentValue, "the shadow foreign key is null");
        Check.Equal(EntityState.Added, context.Entry(fresh).State, "a new principal set on a navigation is Added");
        Check.True(fresh.Orders.Contains(toNew), "the new principal's collection holds the order");

        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(fresh.Id, toNew.CustomerId, "the order's foreign key is the new principal's generated key");
        Check.Equal(a.Id, added.CustomerId, "the added order's foreign key");
        (int Id, int CustomerId)[] expected = [(byNavigation.Id, b.Id), (byKey.Id, b.Id), (toNew.Id, fresh.Id), (added.Id, a.Id)];
        Check.Equal(
            string.Join(",", expected.OrderBy(o => o.Id).Select(o => $"{o.Id}:{o.CustomerId}")),
            await ListAsync(scope, "SELECT \"Id\", \"CustomerId\" FROM \"Order\" ORDER BY \"Id\"", cancellation)
                .ConfigureAwait(false),
            "the orders' foreign keys on the server"
        );
        Check.Equal(
            1L,
            await CountAsync(scope, "\"Note\" WHERE \"CustomerId\" IS NULL", cancellation).ConfigureAwait(false),
            "the note's cleared foreign key on the server"
        );
    }

    // A8: a removed customer's tracked orders are deleted at once and before it; untracked ones by ON DELETE CASCADE.
    private static async Task Cascade(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        (int tracked, int untracked) = await SeedTwoAsync(scope, chained, cancellation).ConfigureAwait(false);

        await using (var context = Shop(scope, chained))
        {
            Rel.Customer customer = await context
                .Set<Rel.Customer>()
                .Include(c => c.Orders)
                .SingleAsync(c => c.Id == tracked, cancellation)
                .ConfigureAwait(false);
            context.Remove(customer);
            Check.True(
                customer.Orders.Count == 2 && customer.Orders.All(o => context.Entry(o).State == EntityState.Deleted),
                "the tracked orders are Deleted at once"
            );
            Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows the cascade deletes");
        }
        await using (var context = Shop(scope, chained))
        {
            Rel.Customer customer = await context
                .Set<Rel.Customer>()
                .SingleAsync(c => c.Id == untracked, cancellation)
                .ConfigureAwait(false);
            context.Remove(customer);
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows the save deletes");
        }
        Check.Equal(0L, await CountAsync(scope, "\"Customer\"", cancellation).ConfigureAwait(false), "customers left");
        Check.Equal(0L, await CountAsync(scope, "\"Order\"", cancellation).ConfigureAwait(false), "orders left");
        Check.Equal(0L, await CountAsync(scope, "\"Line\"", cancellation).ConfigureAwait(false), "lines left");
    }

    // A9: ClientSetNull and Restrict on an optional relationship null the tracked dependents before the delete; removing
    // an untracked customer attaches its loaded graph first.
    private static async Task SetNullAndRestrict(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await NullsNotesAsync<Rel.ShopContext>(server, o => new Rel.ShopContext(o), chained, cancellation).ConfigureAwait(false);
        await NullsNotesAsync<RestrictShop>(server, o => new RestrictShop(o), chained, cancellation).ConfigureAwait(false);

        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        (int loaded, _) = await SeedTwoAsync(scope, chained, cancellation).ConfigureAwait(false);
        Rel.Customer detached;
        await using (var reader = Shop(scope, chained))
        {
            detached = await reader
                .Set<Rel.Customer>()
                .AsNoTracking()
                .Include(c => c.Orders)
                .SingleAsync(c => c.Id == loaded, cancellation)
                .ConfigureAwait(false);
        }
        await using (var context = Shop(scope, chained))
        {
            context.Remove(detached);
            Check.True(
                detached.Orders.Count == 2 && detached.Orders.All(o => context.Entry(o).State == EntityState.Deleted),
                "the untracked customer's loaded orders are attached and Deleted"
            );
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            0L,
            await CountAsync(scope, $"\"Order\" WHERE \"CustomerId\" = {loaded}", cancellation).ConfigureAwait(false),
            "orders of the removed customer left"
        );
    }

    private static async Task NullsNotesAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(DatabaseServer server, Func<DbContextOptions<TContext>, TContext> create, bool chained, CancellationToken cancellation)
        where TContext : DbContext
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        string what = typeof(TContext).Name;
        await using (TContext seed = create(Options<TContext>(scope, chained)))
        {
            await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            var customer = new Rel.Customer { Name = "a" };
            seed.AddRange(new Rel.Note { Customer = customer }, new Rel.Note { Customer = customer });
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        await using (TContext context = create(Options<TContext>(scope, chained)))
        {
            Rel.Customer customer = await context.Set<Rel.Customer>().SingleAsync(cancellation).ConfigureAwait(false);
            List<Rel.Note> notes = await context.Set<Rel.Note>().ToListAsync(cancellation).ConfigureAwait(false);
            context.Remove(customer);
            foreach (Rel.Note note in notes)
            {
                Check.True(note.Customer is null, $"{what}: a dependent's navigation is cleared at once");
                Check.Equal<object?>(
                    null,
                    context.Entry(note).Property("CustomerId").CurrentValue,
                    $"{what}: a dependent's foreign key"
                );
                Check.Equal(EntityState.Modified, context.Entry(note).State, $"{what}: a dependent's state");
            }
            Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), $"{what}: rows the save writes");
        }
        Check.Equal(
            2L,
            await CountAsync(scope, "\"Note\" WHERE \"CustomerId\" IS NULL", cancellation).ConfigureAwait(false),
            $"{what}: notes on the server with a NULL foreign key"
        );
        Check.Equal(0L, await CountAsync(scope, "\"Customer\"", cancellation).ConfigureAwait(false), $"{what}: customers left");
    }

    // A10 as ruled by R5: a required ClientSetNull severing fails before any statement; a required Cascade severing
    // deletes the order; an optional Cascade severing saves the dependent with a NULL foreign key.
    private static async Task Severed(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using (ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false))
        {
            var log = new RoundTrips();
            int id = await SeedOneAsync<ClientSetNullShop>(scope, o => new ClientSetNullShop(o), chained, cancellation)
                .ConfigureAwait(false);
            await using var context = new ClientSetNullShop(Options<ClientSetNullShop>(scope, chained, log));
            Rel.Customer customer = await context
                .Set<Rel.Customer>()
                .Include(c => c.Orders)
                .SingleAsync(c => c.Id == id, cancellation)
                .ConfigureAwait(false);
            Rel.Order cut = customer.Orders.First();
            customer.Orders.Remove(cut);
            int before = log.Count;

            InvalidOperationException refusal = await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => context.SaveChangesAsync(cancellation),
                    "the save of a severed required dependent"
                )
                .ConfigureAwait(false);
            Check.True(
                refusal.Message.Contains("severed", StringComparison.Ordinal)
                    && refusal.Message.Contains("Customer", StringComparison.Ordinal)
                    && refusal.Message.Contains("Order", StringComparison.Ordinal),
                $"the refusal names the relationship: {refusal.Message}"
            );
            Check.Equal(before, log.Count, "the refusal sends no statement");
            Check.Equal(EntityState.Unchanged, context.Entry(cut).State, "the severed order stays Unchanged");
            Check.Equal(id, cut.CustomerId, "the severed order keeps its foreign key");
            Check.Equal(2L, await CountAsync(scope, "\"Order\"", cancellation).ConfigureAwait(false), "orders left");
        }

        await using (ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false))
        {
            int id = await SeedOneAsync<Rel.ShopContext>(scope, o => new Rel.ShopContext(o), chained, cancellation)
                .ConfigureAwait(false);
            await using var context = Shop(scope, chained);
            Rel.Customer customer = await context
                .Set<Rel.Customer>()
                .Include(c => c.Orders)
                .SingleAsync(c => c.Id == id, cancellation)
                .ConfigureAwait(false);
            Rel.Order cut = customer.Orders.First();
            customer.Orders.Remove(cut);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                0L,
                await CountAsync(scope, $"\"Order\" WHERE \"Id\" = {cut.Id}", cancellation).ConfigureAwait(false),
                "a required Cascade severing deletes the order"
            );
            Check.Equal(1L, await CountAsync(scope, "\"Order\"", cancellation).ConfigureAwait(false), "orders left");
        }

        await SeveredOptionalAsync(server, chained, cancellation).ConfigureAwait(false);
    }

    private static async Task SeveredOptionalAsync(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var child = new Rel.Folder();
        await using (var seed = new CascadeTree(Options<CascadeTree>(scope, chained)))
        {
            if (scope.By(postgres: true, mysql: true, sqlserver: false))
            {
                await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            }
            else
            {
                // SQL Server refuses a cascade from a table to itself, so the table is created without one: the save
                // severs the folder itself and never relies on the server's cascade.
                DatabaseServerException refused = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => seed.Database.EnsureCreatedAsync(cancellation),
                        "the creation of a self-referencing cascade"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1785, refused.ErrorNumber, "the error of a self-referencing cascade");
                await scope
                    .ExecuteAsync(
                        "CREATE TABLE [Folder] ([Id] int IDENTITY(1,1) PRIMARY KEY, [ParentId] int NULL REFERENCES [Folder] ([Id]))",
                        cancellation
                    )
                    .ConfigureAwait(false);
            }
            seed.Add(new Rel.Folder { Children = { child } });
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        await using var context = new CascadeTree(Options<CascadeTree>(scope, chained));
        List<Rel.Folder> folders = await context.Set<Rel.Folder>().ToListAsync(cancellation).ConfigureAwait(false);
        Rel.Folder root = folders.Single(f => f.ParentId is null);
        root.Children.Remove(folders.Single(f => f.Id == child.Id));
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            1L,
            await CountAsync(scope, $"\"Folder\" WHERE \"Id\" = {child.Id} AND \"ParentId\" IS NULL", cancellation)
                .ConfigureAwait(false),
            "an optional Cascade severing keeps the dependent with a NULL foreign key"
        );
    }

    // A11: a required cycle fails before any I/O; an optional cycle, a three-level tree and a one-to-one swap save.
    private static async Task Cycles(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var log = new RoundTrips();
        await using (var context = new RequiredCycle(Options<RequiredCycle>(scope, chained, log)))
        {
            var hen = new Hen();
            var egg = new Egg { Hen = hen };
            hen.Egg = egg;
            context.Add(hen);
            InvalidOperationException refusal = await Check
                .ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(cancellation), "a required cycle")
                .ConfigureAwait(false);
            Check.True(
                refusal.Message.StartsWith("The save holds a cycle of required foreign keys: ", StringComparison.Ordinal)
                    && refusal.Message.Contains("Hen.Egg", StringComparison.Ordinal)
                    && refusal.Message.Contains("Egg.Hen", StringComparison.Ordinal),
                $"the refusal names both types: {refusal.Message}"
            );
            Check.Equal(0, log.Count, "the refusal sends nothing");
        }

        await using (var context = new OptionalCycle(Options<OptionalCycle>(scope, chained)))
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            var hen = new Hen();
            var egg = new Egg { Hen = hen };
            hen.Egg = egg;
            context.Add(hen);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                1L,
                await CountAsync(
                        scope,
                        $"\"Hen\" h JOIN \"Egg\" e ON e.\"HenId\" = h.\"Id\" WHERE h.\"EggId\" = e.\"Id\" AND h.\"Id\" = {hen.Id}",
                        cancellation
                    )
                    .ConfigureAwait(false),
                "the optional cycle on the server"
            );
        }

        await using (var context = new Rel.TreeContext(Options<Rel.TreeContext>(scope, chained)))
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            var leaf = new Rel.Folder();
            var middle = new Rel.Folder { Children = { leaf } };
            var root = new Rel.Folder { Children = { middle } };
            context.Add(leaf);
            context.Add(root);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                string.Join(
                    ',',
                    new[] { (root.Id, ""), (middle.Id, $"{root.Id}"), (leaf.Id, $"{middle.Id}") }
                        .OrderBy(f => f.Item1)
                        .Select(f => $"{f.Item1}:{f.Item2}")
                ),
                await ListAsync(scope, "SELECT \"Id\", \"ParentId\" FROM \"Folder\" ORDER BY \"Id\"", cancellation)
                    .ConfigureAwait(false),
                "the tree on the server"
            );
        }

        await SwapAsync(server, chained, takerFirst: false, cancellation).ConfigureAwait(false);
        await SwapAsync(server, chained, takerFirst: true, cancellation).ConfigureAwait(false);
    }

    // A passport moves to a new customer while another passport takes its old customer: the unique foreign-key index
    // holds whichever passport was tracked first.
    private static async Task SwapAsync(DatabaseServer server, bool chained, bool takerFirst, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using (var seed = Shop(scope, chained))
        {
            await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            seed.Add(
                new Rel.Customer
                {
                    Name = "owner",
                    Passport = new Rel.Passport { Number = "moved" },
                }
            );
            seed.Add(
                new Rel.Customer
                {
                    Name = "other",
                    Passport = new Rel.Passport { Number = "taker" },
                }
            );
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        await using var context = Shop(scope, chained);
        Rel.Customer owner = await context
            .Set<Rel.Customer>()
            .SingleAsync(c => c.Name == "owner", cancellation)
            .ConfigureAwait(false);
        await context.Set<Rel.Customer>().SingleAsync(c => c.Name == "other", cancellation).ConfigureAwait(false);
        List<Rel.Passport> passports = takerFirst
            ? await context.Set<Rel.Passport>().OrderByDescending(p => p.Number).ToListAsync(cancellation).ConfigureAwait(false)
            : await context.Set<Rel.Passport>().OrderBy(p => p.Number).ToListAsync(cancellation).ConfigureAwait(false);
        Rel.Passport moved = passports.Single(p => p.Number == "moved");
        Rel.Passport taker = passports.Single(p => p.Number == "taker");

        var fresh = new Rel.Customer { Name = "fresh" };
        moved.Customer = fresh;
        context.StateManager.DetectChanges();
        taker.Customer = owner;
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

        Check.Equal(
            $"moved:{fresh.Id},taker:{owner.Id}",
            await ListAsync(scope, "SELECT \"Number\", \"CustomerId\" FROM \"Passport\" ORDER BY \"Number\"", cancellation)
                .ConfigureAwait(false),
            $"the passports on the server (taker tracked first: {takerFirst})"
        );
    }

    // A12, the save half: a shadow foreign key and a shadow property that is neither key nor foreign key round-trip.
    private static async Task ShadowKeys(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        int first,
            second,
            noteId;
        await using (var context = Shop(scope, chained))
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            var a = new Rel.Customer { Name = "a" };
            var b = new Rel.Customer { Name = "b" };
            var note = new Rel.Note { Customer = a };
            context.AddRange(note, b);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            (first, second, noteId) = (a.Id, b.Id, note.Id);
            Check.Equal<object?>(first, context.Entry(note).Property("CustomerId").CurrentValue, "the shadow key read back");
        }
        Check.Equal(
            1L,
            await CountAsync(scope, $"\"Note\" WHERE \"CustomerId\" = {first}", cancellation).ConfigureAwait(false),
            "the shadow foreign key on the server"
        );

        await using (var context = Shop(scope, chained))
        {
            Rel.Note note = await context
                .Set<Rel.Note>()
                .Where(n => EF.Property<int?>(n, "CustomerId") == first)
                .Include(n => n.Customer)
                .SingleAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(first, note.Customer?.Id ?? 0, "the included principal");
            context.Entry(note).Property("CustomerId").CurrentValue = second;
            Check.Equal(EntityState.Modified, context.Entry(note).State, "a set shadow key marks the note Modified");
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            1L,
            await CountAsync(scope, $"\"Note\" WHERE \"Id\" = {noteId} AND \"CustomerId\" = {second}", cancellation)
                .ConfigureAwait(false),
            "the shadow foreign key set through its entry"
        );

        int folderId;
        await using (var context = new MemoTree(Options<MemoTree>(scope, chained)))
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            var folder = new Rel.Folder();
            context.Add(folder);
            context.Entry(folder).Property("Memo").CurrentValue = "first";
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            folderId = folder.Id;
        }
        await using (var context = new MemoTree(Options<MemoTree>(scope, chained)))
        {
            Rel.Folder queried = await context
                .Set<Rel.Folder>()
                .SingleAsync(f => EF.Property<string>(f, "Memo") == "first", cancellation)
                .ConfigureAwait(false);
            Check.Equal(folderId, queried.Id, "the folder found by its shadow property");
        }
        await using (var context = new MemoTree(Options<MemoTree>(scope, chained)))
        {
            Rel.Folder? found = await context.Set<Rel.Folder>().FindAsync([folderId], cancellation).ConfigureAwait(false);
            Check.True(found is not null, "FindAsync finds the folder");
            Check.Equal<object?>(
                "first",
                context.Entry(found!).Property("Memo").CurrentValue,
                "the shadow value FindAsync reads"
            );
            context.Entry(found!).Property("Memo").CurrentValue = "second";
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            "second",
            await ListAsync(scope, $"SELECT \"Memo\" FROM \"Folder\" WHERE \"Id\" = {folderId}", cancellation)
                .ConfigureAwait(false),
            "the updated shadow value on the server"
        );
    }

    // A13: implicit, renamed and explicit join entities, identifying and key-as-foreign-key dependents.
    private static async Task ManyToMany(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using (ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false))
        {
            await ImplicitJoinAsync(scope, chained, cancellation).ConfigureAwait(false);
            await DisconnectedLinkAsync(scope, chained, cancellation).ConfigureAwait(false);
        }

        await using (ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false))
        {
            await using var context = new RenamedBlog(Options<RenamedBlog>(scope, chained));
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            var post = new Rel.Post { Title = "p", Tags = { new Rel.Tag { Label = "t" } } };
            context.Add(post);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                1L,
                await CountAsync(scope, $"\"PostTags\" WHERE \"PostsId\" = {post.Id}", cancellation).ConfigureAwait(false),
                "the join row in the renamed table"
            );
        }

        await using (ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false))
        {
            int articleId;
            await using (var context = new Rel.TaggedContext(Options<Rel.TaggedContext>(scope, chained)))
            {
                await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
                var article = new Rel.Article();
                var label = new Rel.Label();
                context.AddRange(article, label);
                await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
                context.Add(
                    new Rel.ArticleLabel
                    {
                        ArticleId = article.Id,
                        LabelId = label.Id,
                        AddedOn = Day,
                    }
                );
                await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
                articleId = article.Id;
            }
            await using (var context = new Rel.TaggedContext(Options<Rel.TaggedContext>(scope, chained)))
            {
                Rel.Article article = await context
                    .Set<Rel.Article>()
                    .Include(a => a.Labels)
                    .SingleAsync(cancellation)
                    .ConfigureAwait(false);
                Check.Equal(1, article.Labels.Count, "the label loaded through the explicit join entity");
                Rel.ArticleLabel join = await context.Set<Rel.ArticleLabel>().SingleAsync(cancellation).ConfigureAwait(false);
                Check.Equal(articleId, join.ArticleId, "the join row's key");
                Check.Equal(Day, join.AddedOn, "the join row's payload");
            }
        }

        await using (ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false))
            await KeyFlowAsync(scope, chained, cancellation).ConfigureAwait(false);
    }

    // Update of a disconnected graph writes the link it holds, and reports one that exists as a duplicate key.
    private static async Task DisconnectedLinkAsync(ServerScope scope, bool chained, CancellationToken cancellation)
    {
        var post = new Rel.Post { Title = "apart" };
        var tag = new Rel.Tag { Label = "apart" };
        await using (var seed = new Rel.BlogContext(Options<Rel.BlogContext>(scope, chained)))
        {
            seed.Add(post);
            seed.Add(tag);
            await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        foreach (bool exists in (bool[])[false, true])
        {
            await using var context = new Rel.BlogContext(Options<Rel.BlogContext>(scope, chained));
            context.Update(
                new Rel.Post
                {
                    Id = post.Id,
                    Title = "apart",
                    Tags =
                    {
                        new Rel.Tag { Id = tag.Id, Label = "apart" },
                    },
                }
            );
            if (exists)
            {
                DbUpdateException duplicate = await Check
                    .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "Update of an existing link")
                    .ConfigureAwait(false);
                Check.True(
                    duplicate.InnerException is DatabaseServerException { IsTransient: false },
                    $"a duplicate key is the server's refusal: {duplicate.InnerException}"
                );
            }
            else
            {
                await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            }
            Check.Equal(
                1L,
                await CountAsync(scope, $"\"PostTag\" WHERE \"PostsId\" = {post.Id} AND \"TagsId\" = {tag.Id}", cancellation)
                    .ConfigureAwait(false),
                "link rows after Update"
            );
        }
    }

    private static async Task ImplicitJoinAsync(ServerScope scope, bool chained, CancellationToken cancellation)
    {
        int postId,
            keptId;
        await using (var context = new Rel.BlogContext(Options<Rel.BlogContext>(scope, chained)))
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            var kept = new Rel.Tag { Label = "kept" };
            var post = new Rel.Post
            {
                Title = "p",
                Tags =
                {
                    new Rel.Tag { Label = "dropped" },
                    kept,
                },
            };
            context.Add(post);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            (postId, keptId) = (post.Id, kept.Id);
            Check.True(post.Tags.All(t => t.Id > 0), "the new tags' generated keys");
        }
        Check.Equal(
            2L,
            await CountAsync(scope, $"\"PostTag\" WHERE \"PostsId\" = {postId}", cancellation).ConfigureAwait(false),
            "join rows holding the generated keys"
        );

        await using (var context = new Rel.BlogContext(Options<Rel.BlogContext>(scope, chained)))
        {
            Rel.Post post = await context.Set<Rel.Post>().Include(p => p.Tags).SingleAsync(cancellation).ConfigureAwait(false);
            InternalEntry[] joins = [.. context.StateManager.Entries.Where(e => e.EntityType.Name == "PostTag")];
            Check.Equal(2, joins.Length, "join rows the tracking query tracks");
            Check.True(joins.All(e => e.State == EntityState.Unchanged), "the tracked join rows are Unchanged");

            post.Tags.Remove(post.Tags.Single(t => t.Label == "dropped"));
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                $"{keptId}",
                await ListAsync(
                        scope,
                        $"SELECT \"TagsId\" FROM \"PostTag\" WHERE \"PostsId\" = {postId} ORDER BY \"TagsId\"",
                        cancellation
                    )
                    .ConfigureAwait(false),
                "removing a tag deletes exactly its join row"
            );

            var gone = new Rel.Tag { Label = "gone" };
            context.Add(gone);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            await scope
                .ExecuteAsync(Sql(scope, $"DELETE FROM \"Tag\" WHERE \"Id\" = {gone.Id}"), cancellation)
                .ConfigureAwait(false);
            post.Tags.Add(gone);
            DbUpdateException failure = await Check
                .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a join row naming a deleted tag")
                .ConfigureAwait(false);
            Check.True(
                failure.Message.Contains("PostTag", StringComparison.Ordinal)
                    && !failure.Message.Contains("JoinRow", StringComparison.Ordinal),
                $"the failure names the join entity: {failure.Message}"
            );
        }

        await using (var context = new Rel.BlogContext(Options<Rel.BlogContext>(scope, chained)))
        {
            Rel.Post post = await context.Set<Rel.Post>().SingleAsync(cancellation).ConfigureAwait(false);
            context.Remove(post);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            0L,
            await CountAsync(scope, "\"PostTag\"", cancellation).ConfigureAwait(false),
            "deleting a post deletes its join rows on the server"
        );
    }

    private static async Task KeyFlowAsync(ServerScope scope, bool chained, CancellationToken cancellation)
    {
        await using (var context = Shop(scope, chained))
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            Rel.Customer[] customers = [Customer("a", orders: 1, lines: 1), Customer("b", orders: 1, lines: 1)];
            Rel.Shipment[] shipments = [Shipment(), Shipment()];
            foreach (Rel.Customer customer in customers)
            {
                customer.Profile = new Rel.Profile { Bio = customer.Name };
                context.Add(customer);
            }
            foreach (Rel.Shipment shipment in shipments)
                context.Add(shipment);

            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            foreach (Rel.Customer customer in customers)
            {
                Check.Equal(customer.Id, customer.Profile!.CustomerId, "a profile's key is its customer's");
                Rel.Order order = customer.Orders.Single();
                Check.Equal(order.Id, order.Lines.Single().OrderId, "a line's key holds its order's");
            }
            foreach (Rel.Shipment shipment in shipments)
            {
                Check.True(shipment.Id != Guid.Empty, "a shipment's Guid key");
                Check.Equal(shipment.Id, shipment.Manifest!.ShipmentId, "a manifest's key is its shipment's");
                Check.Equal(shipment.Id, shipment.Parcels.Single().ShipmentId, "a parcel's key holds its shipment's");
            }
        }
        Check.Equal(2L, await CountAsync(scope, "\"Profile\"", cancellation).ConfigureAwait(false), "profiles");
        Check.Equal(2L, await CountAsync(scope, "\"Parcel\"", cancellation).ConfigureAwait(false), "parcels");
        Check.Equal(2L, await CountAsync(scope, "\"Manifest\"", cancellation).ConfigureAwait(false), "manifests");

        await using (var context = Shop(scope, chained))
        {
            List<Rel.Order> orders = await context.Set<Rel.Order>().ToListAsync(cancellation).ConfigureAwait(false);
            foreach (Rel.Order order in orders)
                order.Lines.Add(new Rel.Line { LineNo = 2, Item = "more" });
            Check.Equal(2, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "lines added to existing orders");
        }
        Check.Equal(
            2L,
            await CountAsync(
                    scope,
                    "\"Line\" l JOIN \"Order\" o ON o.\"Id\" = l.\"OrderId\" WHERE l.\"LineNo\" = 2",
                    cancellation
                )
                .ConfigureAwait(false),
            "the new lines under their orders"
        );
    }

    // A22: an update matching no row, a foreign-key violation and a trigger-skipped insert each leave the context and the
    // server as before the save, and the same save succeeds once the cause is removed.
    private static async Task ChainFailures(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        (int kept, int gone) = await SeedTwoAsync(scope, chained, cancellation).ConfigureAwait(false);

        await using (var context = Shop(scope, chained))
        {
            Rel.Order updated = await context
                .Set<Rel.Order>()
                .Where(o => o.CustomerId == kept)
                .OrderBy(o => o.Id)
                .FirstAsync(cancellation)
                .ConfigureAwait(false);
            updated.Total = 99m;
            Rel.Customer fresh = Customer("fresh", orders: 1);
            context.Add(fresh);
            await scope
                .ExecuteAsync(Sql(scope, $"DELETE FROM \"Order\" WHERE \"Id\" = {updated.Id}"), cancellation)
                .ConfigureAwait(false);
            context.StateManager.DetectChanges();
            Snapshot before = Snapshot.Of(context, fresh);

            DbUpdateConcurrencyException failure = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => context.SaveChangesAsync(cancellation),
                    "an update matching no row"
                )
                .ConfigureAwait(false);
            Check.True(failure.Entries.Any(e => ReferenceEquals(e.Entity, updated)), "the failure names the update's entry");
            before.CheckUnchanged(context, fresh, "after the update matching no row");
            Check.Equal(
                0L,
                await CountAsync(scope, "\"Customer\" WHERE \"Name\" = 'fresh'", cancellation).ConfigureAwait(false),
                "no row of the failed save"
            );

            await scope
                .ExecuteAsync(
                    scope.WithKeys(
                        "Order",
                        Sql(
                            scope,
                            $"INSERT INTO \"Order\" (\"Id\", \"CustomerId\", \"Total\", \"PlacedOn\") VALUES ({updated.Id}, {kept}, 1, {scope.Ddl("now()", "now()", "SYSUTCDATETIME()")})"
                        )
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the same save, cause removed");
        }

        await using (var context = Shop(scope, chained))
        {
            Rel.Customer orphaned = await context
                .Set<Rel.Customer>()
                .SingleAsync(c => c.Id == gone, cancellation)
                .ConfigureAwait(false);
            await scope
                .ExecuteAsync(Sql(scope, $"DELETE FROM \"Customer\" WHERE \"Id\" = {gone}"), cancellation)
                .ConfigureAwait(false);
            var violating = new Rel.Order { Total = 5m, PlacedOn = Day };
            orphaned.Orders.Add(violating);
            Rel.Customer fresh = Customer("fresh2", orders: 1);
            context.Add(fresh);
            context.StateManager.DetectChanges();
            Snapshot before = Snapshot.Of(context, fresh);

            DbUpdateException failure = await Check
                .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a foreign-key violation")
                .ConfigureAwait(false);
            Check.True(failure is not DbUpdateConcurrencyException, "a violation is not a concurrency failure");
            CheckForeignKeyViolation(scope, failure);
            Check.True(failure.Entries.Any(e => ReferenceEquals(e.Entity, violating)), "the failure names the violating insert");
            before.CheckUnchanged(context, fresh, "after the foreign-key violation");
            Check.Equal(
                0L,
                await CountAsync(scope, "\"Customer\" WHERE \"Name\" = 'fresh2'", cancellation).ConfigureAwait(false),
                "no row of the failed save"
            );

            await scope
                .ExecuteAsync(
                    scope.WithKeys(
                        "Customer",
                        Sql(scope, $"INSERT INTO \"Customer\" (\"Id\", \"Name\") VALUES ({gone}, 'back')")
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the same save, cause removed");
        }
    }

    // §3.11: a foreign-key violation is a DbUpdateException carrying SQLSTATE 23503.
    private static async Task ForeignKeyViolation(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = Shop(scope, chained);
        await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        var order = new Rel.Order
        {
            CustomerId = 987654,
            Total = 1m,
            PlacedOn = Day,
        };
        context.Add(order);

        DbUpdateException failure = await Check
            .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "an order naming no customer")
            .ConfigureAwait(false);
        Check.True(failure is not DbUpdateConcurrencyException, "a violation is not a concurrency failure");
        CheckForeignKeyViolation(scope, failure);
        Check.True(
            failure.Entries.Count == 1 && ReferenceEquals(order, failure.Entries[0].Entity),
            "the failure names the order"
        );
        Check.Equal(EntityState.Added, context.Entry(order).State, "the order stays Added");
        Check.Equal(0L, await CountAsync(scope, "\"Order\"", cancellation).ConfigureAwait(false), "orders on the server");
    }

    internal static Rel.Customer Customer(string name, int orders, int lines = 0)
    {
        var customer = new Rel.Customer { Name = name };
        for (int o = 0; o < orders; o++)
        {
            var order = new Rel.Order { Total = 10m + o, PlacedOn = Day };
            for (int l = 1; l <= lines; l++)
                order.Lines.Add(new Rel.Line { LineNo = l, Item = "i" + l });
            customer.Orders.Add(order);
        }
        return customer;
    }

    private static Rel.Shipment Shipment()
    {
        var shipment = new Rel.Shipment { Manifest = new Rel.Manifest { Text = "m" } };
        shipment.Parcels.Add(new Rel.Parcel { ParcelNo = 1 });
        return shipment;
    }

    private static void CheckConnected(List<Rel.Customer> customers, List<Rel.Order> orders, string what)
    {
        foreach (Rel.Customer customer in customers)
        {
            Rel.Order[] own = [.. orders.Where(o => o.CustomerId == customer.Id)];
            Check.True(
                customer.Orders.Count == own.Length && own.All(customer.Orders.Contains),
                $"{what}: a customer's collection holds exactly its tracked orders"
            );
        }
        Check.True(
            orders.All(o => ReferenceEquals(o.Customer, customers.Single(c => c.Id == o.CustomerId))),
            $"{what}: each order's navigation is its tracked customer"
        );
    }

    // Two customers with two orders each, the first order of each with a line; returns their keys.
    private static async Task<(int First, int Second)> SeedTwoAsync(
        ServerScope scope,
        bool chained,
        CancellationToken cancellation
    )
    {
        await using var seed = Shop(scope, chained);
        await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        Rel.Customer first = Customer("first", orders: 2);
        Rel.Customer second = Customer("second", orders: 2);
        first.Orders.First().Lines.Add(new Rel.Line { LineNo = 1, Item = "x" });
        second.Orders.First().Lines.Add(new Rel.Line { LineNo = 1, Item = "y" });
        seed.AddRange(first, second);
        await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        return (first.Id, second.Id);
    }

    private static async Task<int> SeedOneAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(ServerScope scope, Func<DbContextOptions<TContext>, TContext> create, bool chained, CancellationToken cancellation)
        where TContext : DbContext
    {
        await using TContext seed = create(Options<TContext>(scope, chained));
        await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        Rel.Customer customer = Customer("one", orders: 2);
        seed.Add(customer);
        await seed.SaveChangesAsync(cancellation).ConfigureAwait(false);
        return customer.Id;
    }

    internal static Rel.ShopContext Shop(ServerScope scope, bool chained, ISimpleLogger? log = null) =>
        new(Options<Rel.ShopContext>(scope, chained, log));

    private static DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(ServerScope scope, bool chained, ISimpleLogger? log = null)
        where TContext : DbContext
    {
        return scope.Options<TContext>(
            builder =>
            {
                if (log is not null)
                    builder.UseLogger(log);
            },
            chained
        );
    }

    // PostgreSQL's SQLSTATE 23503; the 23000 of the others covers every integrity violation, so their error numbers are
    // checked (MySQL 1452: no parent row; SQL Server 547: any foreign key or check).
    private static void CheckForeignKeyViolation(ServerScope scope, DbUpdateException failure)
    {
        var inner = failure.InnerException as DatabaseServerException;
        Check.True(inner is not null, "the inner exception is the server's");
        SavingFailures.CheckError(scope, inner!, "23503", 1452, 547, "the inner error");
    }

    private static string Sql(ServerScope scope, string sql) => scope.Quoted(sql);

    internal static async Task<long> CountAsync(ServerScope scope, string from, CancellationToken cancellation) =>
        (long)(await scope.ReadAsync(Sql(scope, "SELECT count(*) FROM " + from), cancellation).ConfigureAwait(false))[0][0]!;

    // The rows of a query, columns joined by ':' and rows by ',', NULL as an empty string.
    private static async Task<string> ListAsync(ServerScope scope, string sql, CancellationToken cancellation) =>
        string.Join(
            ",",
            (await scope.ReadAsync(Sql(scope, sql), cancellation).ConfigureAwait(false)).Select(row =>
                string.Join(":", row.Select(value => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""))
            )
        );

    // The states of every entry and the keys of a new graph before a save, to compare after its failure.
    internal sealed record Snapshot(string States, string Keys)
    {
        public static Snapshot Of(DbContext context, Rel.Customer root) => new(StatesOf(context), KeysOf(root));

        public void CheckUnchanged(DbContext context, Rel.Customer root, string what)
        {
            Check.Equal(States, StatesOf(context), $"{what}: the entries' states");
            Check.Equal(Keys, KeysOf(root), $"{what}: the new graph's keys and foreign keys");
        }

        private static string StatesOf(DbContext context) =>
            string.Join(
                ",",
                context.StateManager.Entries.Select(e => $"{e.EntityType.Name}:{e.State}").Order(StringComparer.Ordinal)
            );

        private static string KeysOf(Rel.Customer root) =>
            $"{root.Id};"
            + string.Join(
                ";",
                root.Orders.Select(o =>
                    $"{o.Id}/{o.CustomerId}/{ReferenceEquals(o.Customer, root)}:"
                    + string.Join(",", o.Lines.Select(l => $"{l.OrderId}.{l.LineNo}"))
                )
            );
    }

    // Counts round trips: one Executed line each, but BEGIN, which the driver sends with the next statement.
    private sealed class RoundTrips : ISimpleLogger
    {
        private int count;

        public int Count => Volatile.Read(ref count);

        public string CategoryName => "relationships";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (
                level == LogLevel.Information
                && message.StartsWith("Executed (", StringComparison.Ordinal)
                && !message.EndsWith("): BEGIN", StringComparison.Ordinal)
            )
                Interlocked.Increment(ref count);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
    }

    internal sealed class Hen
    {
        public int Id { get; set; }

        public int? EggId { get; set; }

        public Egg? Egg { get; set; }
    }

    internal sealed class Egg
    {
        public int Id { get; set; }

        public int HenId { get; set; }

        public Hen Hen { get; set; } = null!;
    }

    // Hen.Egg optional: the cycle saves with a later update.
    internal sealed class OptionalCycle(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Hen>().HasOne(h => h.Egg).WithMany();
            modelBuilder.Entity<Egg>().HasOne(e => e.Hen).WithMany();
        }
    }

    // Hen.Egg required too: no order saves the two.
    internal sealed class RequiredCycle(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Hen>().HasOne(h => h.Egg).WithMany().IsRequired();
            modelBuilder.Entity<Egg>().HasOne(e => e.Hen).WithMany();
        }
    }

    // The shop with Note.Customer under Restrict.
    internal sealed class RestrictShop(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Rel.ShopContext.Configure(modelBuilder, Options);
            modelBuilder.Entity<Rel.Note>().HasOne(n => n.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        }
    }

    // The shop with the required Customer.Orders under ClientSetNull.
    internal sealed class ClientSetNullShop(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Rel.ShopContext.Configure(modelBuilder, Options);
            modelBuilder
                .Entity<Rel.Customer>()
                .HasMany(c => c.Orders)
                .WithOne(o => o.Customer)
                .OnDelete(DeleteBehavior.ClientSetNull);
        }
    }

    // Folders whose optional Parent is under Cascade.
    internal sealed class CascadeTree(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Rel.Folder>().HasMany(f => f.Children).WithOne(f => f.Parent).OnDelete(DeleteBehavior.Cascade);
    }

    // Folders with a shadow property that is neither key nor foreign key.
    internal sealed class MemoTree(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Rel.Folder>().Property<string>("Memo");
    }

    // Posts and tags joined through a table named PostTags.
    internal sealed class RenamedBlog(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Rel.Post>().HasMany(p => p.Tags).WithMany(t => t.Posts).UsingEntity("PostTags");
            modelBuilder.Entity<Rel.Tag>();
        }
    }
}
#endif
