using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

// A dependent severed from a required cascading relationship keeps its state, its key and its row until the save, which
// deletes it unless the application put it back in the meantime.
public sealed partial class DeleteBehaviorTests
{
    private static readonly DateTimeOffset On = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task An_orphan_put_back_keeps_its_row(bool client, bool byReference)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);

        Sever(shop, byReference);
        Assert.Equal(EntityState.Unchanged, Detected(context, shop.Order));
        Assert.Equal(1, shop.Order.CustomerId);
        Assert.Null(shop.Order.Customer);
        Assert.DoesNotContain(shop.Order, shop.First.Orders);
        AssertLines(context, shop.Order, EntityState.Unchanged);

        if (byReference)
            shop.Order.Customer = shop.First;
        else
            shop.First.Orders.Add(shop.Order);

        AssertOrder(context, shop.Order, EntityState.Unchanged, shop.First, shop.Second);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
        AssertLines(context, shop.Order, EntityState.Unchanged);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_line_put_back_keeps_its_row(bool client)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);
        Rel.Line line = shop.Order.Lines[0];

        shop.Order.Lines.Remove(line);
        Assert.Equal(EntityState.Unchanged, Detected(context, line));
        Assert.Equal((10, (Rel.Order?)null), (line.OrderId, (Rel.Order?)line.Order));

        shop.Order.Lines.Add(line);
        Assert.Equal(EntityState.Unchanged, Detected(context, line));
        Assert.Same(shop.Order, line.Order);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Theory]
    [InlineData(DeleteBehavior.Cascade)]
    [InlineData(DeleteBehavior.ClientCascade)]
    public async Task A_child_folder_put_back_keeps_its_row(DeleteBehavior behavior)
    {
        var source = new ScriptedSource();
        await using DbContext context =
            behavior == DeleteBehavior.Cascade
                ? new TreeContext<CascadeCase>(Scripted.Options<TreeContext<CascadeCase>>(source))
                : new TreeContext<ClientCascadeCase>(Scripted.Options<TreeContext<ClientCascadeCase>>(source));
        var grandchild = new Rel.Folder { Id = 3, ParentId = 2 };
        var child = new Rel.Folder
        {
            Id = 2,
            ParentId = 1,
            Children = { grandchild },
        };
        var root = new Rel.Folder { Id = 1, Children = { child } };
        context.Attach(root);

        root.Children.Remove(child);
        Assert.Equal(EntityState.Unchanged, Detected(context, child));
        Assert.Equal(EntityState.Unchanged, context.Entry(grandchild).State);
        root.Children.Add(child);

        Assert.Equal(EntityState.Unchanged, Detected(context, child));
        Assert.Equal((1, root), (child.ParentId, child.Parent));
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task An_orphan_given_to_another_customer_moves(bool client, bool byReference)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);

        Sever(shop, byReference);
        Assert.Equal(EntityState.Unchanged, Detected(context, shop.Order));
        if (byReference)
            shop.Order.Customer = shop.Second;
        else
            shop.Second.Orders.Add(shop.Order);

        AssertOrder(context, shop.Order, EntityState.Modified, shop.Second, shop.First);
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.StartsWith("UPDATE \"Order\"", Assert.Single(Writes(source)), StringComparison.Ordinal);
        Assert.Contains((ScalarKind.Int32, (object?)2), source.Parameters[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_passport_set_and_taken_back_is_not_inserted(bool client)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);
        var fresh = new Rel.Passport { Number = "n" };

        shop.First.Passport = fresh;
        Assert.Equal(EntityState.Unchanged, Detected(context, shop.P11));
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);
        shop.First.Passport = shop.P11;

        Assert.Equal(EntityState.Unchanged, Detected(context, shop.P11));
        Assert.Equal((1, shop.First, shop.P11), (shop.P11.CustomerId, shop.P11.Customer, shop.First.Passport));
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
        Assert.Equal(EntityState.Detached, context.Entry(fresh).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_passport_taken_from_another_customer_and_given_back_is_deleted(bool client)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);

        shop.First.Passport = shop.P12;
        Assert.Equal(EntityState.Unchanged, Detected(context, shop.P11));
        Assert.Equal((EntityState.Modified, 1), (context.Entry(shop.P12).State, shop.P12.CustomerId));
        shop.First.Passport = shop.P11;

        Assert.Equal(EntityState.Unchanged, Detected(context, shop.P11));
        Assert.Equal((shop.First, shop.P11), (shop.P11.Customer, shop.First.Passport));
        Assert.Equal(EntityState.Modified, context.Entry(shop.P12).State);
        Assert.Null(shop.P12.Customer);
        Assert.Null(shop.Second.Passport);
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.StartsWith("DELETE FROM \"Passport\"", Assert.Single(Writes(source)), StringComparison.Ordinal);
        Assert.Equal(EntityState.Detached, context.Entry(shop.P12).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(shop.P11).State);
    }

    [Theory]
    [InlineData(DeleteBehavior.Cascade)]
    [InlineData(DeleteBehavior.ClientCascade)]
    public async Task A_required_nullable_key_set_back_keeps_its_row(DeleteBehavior behavior)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using DbContext context = Create(behavior, required: true, source);
        var order = new Order { Id = 10 };
        var customer = new Customer { Id = 1, Orders = [order] };
        context.Attach(customer);

        order.CustomerId = null;
        Assert.Equal(EntityState.Modified, context.Entry(order).State);
        Assert.Null(order.Customer);
        Assert.Empty(customer.Orders);
        order.CustomerId = 1;

        Assert.Equal(EntityState.Modified, context.Entry(order).State);
        Assert.Same(customer, order.Customer);
        Assert.Same(order, Assert.Single(customer.Orders));
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.StartsWith("UPDATE", Assert.Single(Writes(source)), StringComparison.Ordinal);
        Assert.Contains((ScalarKind.Int32, (object?)1), source.Parameters[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_orphan_and_its_lines_are_deleted_at_the_save(bool client)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);
        Rel.Line[] lines = [.. shop.Order.Lines];

        shop.First.Orders.Remove(shop.Order);
        Assert.Equal(EntityState.Unchanged, Detected(context, shop.Order));
        AssertLines(context, shop.Order, EntityState.Unchanged);

        source.Enqueue(Deletes(3));
        Assert.Equal(3, await context.SaveChangesAsync());
        Assert.Equal(["DELETE FROM \"Line\"", "DELETE FROM \"Line\"", "DELETE FROM \"Order\""], WriteHeads(source));
        Assert.Equal(EntityState.Detached, context.Entry(shop.Order).State);
        Assert.All(lines, line => Assert.Equal(EntityState.Detached, context.Entry(line).State));
    }

    // The application's own delete is its last word: a navigation does not bring the entry back.
    [Fact]
    public async Task An_orphan_removed_then_put_back_stays_deleted()
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client: false, source);
        ShopRows shop = SeedShop(context);

        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);
        context.Remove(shop.Order);
        shop.First.Orders.Add(shop.Order);

        Assert.Equal(EntityState.Deleted, Detected(context, shop.Order));
        source.Enqueue(Deletes(3));
        Assert.Equal(3, await context.SaveChangesAsync());
        Assert.Equal(EntityState.Detached, context.Entry(shop.Order).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_order_taken_out_and_put_back_is_inserted(bool client)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);
        var fresh = new Rel.Order { PlacedOn = On };

        shop.First.Orders.Add(fresh);
        Assert.Equal(EntityState.Added, Detected(context, fresh));
        shop.First.Orders.Remove(fresh);
        Assert.Equal(EntityState.Added, Detected(context, fresh));
        shop.First.Orders.Add(fresh);

        AssertOrder(context, fresh, EntityState.Added, shop.First, shop.Second);
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [30],
                    ]
                )
            )
        );
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.StartsWith("INSERT INTO \"Order\"", Assert.Single(Writes(source)), StringComparison.Ordinal);
        Assert.Equal((EntityState.Unchanged, 30), (context.Entry(fresh).State, fresh.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_order_taken_out_waits_for_the_save_and_is_not_inserted(bool client)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);
        var fresh = new Rel.Order { PlacedOn = On };

        shop.First.Orders.Add(fresh);
        _ = Detected(context, fresh);
        shop.First.Orders.Remove(fresh);

        Assert.Equal(EntityState.Added, Detected(context, fresh));
        Assert.Null(fresh.Customer);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
        Assert.Equal(EntityState.Detached, context.Entry(fresh).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_orphan_set_unchanged_keeps_its_row_and_its_lines(bool client)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);

        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);
        context.Entry(shop.Order).State = EntityState.Unchanged;

        AssertOrder(context, shop.Order, EntityState.Unchanged, shop.First, shop.Second);
        AssertLines(context, shop.Order, EntityState.Unchanged);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    // A save that fails after deleting the orphan leaves it Deleted, and putting it back does not revive it.
    [Fact]
    public async Task An_orphan_put_back_after_a_failed_save_stays_deleted()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Server("40P01", null)), ScriptStep.Ok());
        await using DbContext context = Shop(client: false, source);
        ShopRows shop = SeedShop(context);

        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(EntityState.Deleted, context.Entry(shop.Order).State);
        shop.First.Orders.Add(shop.Order);

        Assert.Equal(EntityState.Deleted, Detected(context, shop.Order));
        source.Enqueue(Deletes(3));
        Assert.Equal(3, await context.SaveChangesAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_orphan_reads_as_before_the_severing(bool client)
    {
        await using DbContext context = Shop(client, new ScriptedSource());
        ShopRows shop = SeedShop(context);

        shop.First.Orders.Remove(shop.Order);

        Assert.Equal(EntityState.Unchanged, Detected(context, shop.Order));
        Assert.Equal(1, shop.Order.CustomerId);
        Assert.False(context.Entry(shop.Order).Property(nameof(Rel.Order.CustomerId)).IsModified);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task An_orphan_of_a_removed_customer_waits_for_the_save(bool client, bool given)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);

        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);
        context.Remove(shop.First);

        Assert.Equal(EntityState.Unchanged, context.Entry(shop.Order).State);
        AssertLines(context, shop.Order, EntityState.Unchanged);
        Assert.Equal(EntityState.Deleted, context.Entry(shop.P11).State);
        if (given)
        {
            shop.Second.Orders.Add(shop.Order);
            AssertOrder(context, shop.Order, EntityState.Modified, shop.Second, shop.First);
            source.Enqueue(
                ScriptStep.Rows(new StatementResult(1), new StatementResult(1), new StatementResult(1)),
                ScriptStep.Ok()
            );
            Assert.Equal(3, await context.SaveChangesAsync());
            Assert.Equal(
                ["DELETE FROM \"Customer\"", "DELETE FROM \"Passport\"", "UPDATE \"Order\""],
                WriteHeads(source).Order(StringComparer.Ordinal)
            );
            Assert.Equal(EntityState.Unchanged, context.Entry(shop.Order).State);
            AssertLines(context, shop.Order, EntityState.Unchanged);
            return;
        }
        source.Enqueue(Deletes(5));
        Assert.Equal(5, await context.SaveChangesAsync());
        Assert.Equal(
            [
                "DELETE FROM \"Customer\"",
                "DELETE FROM \"Line\"",
                "DELETE FROM \"Line\"",
                "DELETE FROM \"Order\"",
                "DELETE FROM \"Passport\"",
            ],
            WriteHeads(source).Order(StringComparer.Ordinal)
        );
        Assert.Equal(EntityState.Detached, context.Entry(shop.Order).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_orphan_read_again_by_a_query_stays_an_orphan(bool client)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client, source);
        ShopRows shop = SeedShop(context);

        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);
        source.Enqueue(Rows([10, 1, On, 0m]));
        List<Rel.Order> read = await context.Set<Rel.Order>().Where(order => order.Id == 10).ToListAsync();

        Assert.Same(shop.Order, Assert.Single(read));
        Assert.Equal(EntityState.Unchanged, Detected(context, shop.Order));
        Assert.Null(shop.Order.Customer);
        Assert.DoesNotContain(shop.Order, shop.First.Orders);
        source.Enqueue(Deletes(3));
        Assert.Equal(3, await context.SaveChangesAsync());
        Assert.Equal(EntityState.Detached, context.Entry(shop.Order).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_order_keeps_its_key_while_it_waits_for_the_save(bool throughCollection)
    {
        await using DbContext context = Shop(client: false, new ScriptedSource());
        ShopRows shop = SeedShop(context);
        var fresh = new Rel.Order
        {
            Id = 30,
            CustomerId = 1,
            PlacedOn = On,
        };
        context.Add(fresh);
        Assert.Contains(fresh, shop.First.Orders);
        shop.First.Orders.Remove(fresh);
        Assert.Equal(EntityState.Added, Detected(context, fresh));
        var again = new Rel.Order { Id = 30, PlacedOn = On };

        if (throughCollection)
        {
            shop.First.Orders.Add(again);
            Assert.Throws<InvalidOperationException>(() => context.StateManager.DetectChanges());
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => context.Add(again));
        }
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_save_refused_by_a_restricted_dependent_deletes_no_orphan(bool throughSelfReference)
    {
        var source = new ScriptedSource();
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);
        string through;
        if (throughSelfReference)
        {
            var lead = new Unit { Id = 1, ClientId = 1 };
            var follower = new Unit
            {
                Id = 2,
                ClientId = 1,
                ParentId = 1,
            };
            context.Attach(lead);
            context.Attach(follower);
            Assert.Equal([lead, follower], works.Client.Units);
            works.Client.Units.Remove(lead);
            through =
                "The association between Unit and Unit through Children has been severed, and the relationship is required.";
            await AssertRefusedAsync(context, source, through, lead);
            Assert.Equal(EntityState.Unchanged, context.Entry(follower).State);
            works.Client.Units.Add(lead);
            Assert.Equal(0, await context.SaveChangesAsync());
            return;
        }
        var memo = new Memo { Id = 5, JobId = 1 };
        context.Attach(memo);
        works.Client.Jobs.Remove(works.Job);
        through = "The association between Job and Memo through Memos has been severed, and the relationship is required.";

        await AssertRefusedAsync(context, source, through, works.Job);
        AssertSteps(context, works.Job, EntityState.Unchanged);
        works.Client.Jobs.Add(works.Job);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_save_refused_by_another_severed_dependent_deletes_no_orphan()
    {
        var source = new ScriptedSource();
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);
        var memo = new Memo { Id = 5, JobId = 2 };
        context.Attach(memo);

        works.Other.Memos.Remove(memo);
        works.Client.Jobs.Remove(works.Job);

        await AssertRefusedAsync(
            context,
            source,
            "The association between Job and Memo through Memos has been severed, and the relationship is required.",
            works.Job
        );
        works.Other.Memos.Add(memo);
        works.Client.Jobs.Add(works.Job);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_save_refused_by_a_deleted_principal_deletes_no_orphan()
    {
        var source = new ScriptedSource();
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);
        var memo = new Memo { Id = 5, JobId = 2 };
        context.Attach(memo);

        context.Remove(works.Other);
        works.Client.Jobs.Remove(works.Job);

        await AssertRefusedAsync(
            context,
            source,
            "The association between Job and Memo through Memos has been severed, and the relationship is required.",
            works.Job
        );
        context.Entry(works.Other).State = EntityState.Unchanged;
        works.Client.Jobs.Add(works.Job);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_save_refused_by_a_duplicate_new_key_deletes_no_orphan()
    {
        var source = new ScriptedSource();
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);
        var seven = new Tool { Id = 7 };
        var eight = new Tool { Id = 8 };
        context.Add(seven);
        context.Add(eight);
        eight.Id = 7;

        works.Client.Jobs.Remove(works.Job);

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Empty(source.Sent);
        Assert.Equal(EntityState.Unchanged, context.Entry(works.Job).State);
        AssertSteps(context, works.Job, EntityState.Unchanged);
        context.Entry(seven).State = EntityState.Detached;
        context.Entry(eight).State = EntityState.Detached;
        works.Client.Jobs.Add(works.Job);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_save_cancelled_on_entry_deletes_no_orphan()
    {
        var source = new ScriptedSource();
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);
        var cancelled = new CancellationToken(canceled: true);

        Assert.Equal(0, await context.SaveChangesAsync(cancelled));
        works.Client.Jobs.Remove(works.Job);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.SaveChangesAsync(cancelled));
        Assert.Empty(source.Sent);
        Assert.Equal(EntityState.Unchanged, context.Entry(works.Job).State);
        AssertSteps(context, works.Job, EntityState.Unchanged);
        works.Client.Jobs.Add(works.Job);
        Assert.Equal(0, await context.SaveChangesAsync(cancelled));
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_step_of_an_orphan_and_of_a_removed_tool_is_deleted_with_both()
    {
        var source = new ScriptedSource(Deletes(3));
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);

        works.Client.Jobs.Remove(works.Job);
        context.Remove(works.Tool);

        Assert.Equal(3, await context.SaveChangesAsync());
        Assert.Equal(
            ["DELETE FROM \"Chore\"", "DELETE FROM \"Job\"", "DELETE FROM \"Tool\""],
            WriteHeads(source).Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task A_new_orphan_whose_key_another_new_job_took_is_not_inserted()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);
        var fresh = new Job { Id = 30, ClientId = 1 };
        context.Add(fresh);
        works.Client.Jobs.Remove(fresh);
        context.StateManager.DetectChanges();
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);
        var taker = new Job { Id = 31, ClientId = 1 };
        context.Add(taker);

        taker.Id = 30;

        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.StartsWith("INSERT INTO \"Job\"", Assert.Single(Writes(source)), StringComparison.Ordinal);
        Assert.Contains((ScalarKind.Int32, (object?)30), source.Parameters[0]);
        Assert.Equal(EntityState.Detached, context.Entry(fresh).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(taker).State);
    }

    public static TheoryData<string> LateFailures() => ["cycle", "value", "setter", "cancel", "open", "server"];

    [Theory]
    [MemberData(nameof(LateFailures))]
    public async Task A_save_that_fails_after_deleting_its_orphans_leaves_them_deleted(string failure)
    {
        var source = new ScriptedSource();
        using var cancel = new CancellationTokenSource();
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        Works works = SeedWorks(context);
        Chore step = works.Job.Steps[0];
        var hen = new Hen();
        var egg = new Egg { Hen = hen };
        hen.Egg = egg;
        var stamp = new Stamp { Id = 1, At = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Local) };
        var pin = new Pin { Id = 1, JobId = 1 };
        switch (failure)
        {
            case "cycle":
                context.Add(hen);
                break;
            case "value":
                context.Add(stamp);
                break;
            case "setter":
                context.Attach(pin);
                Assert.Same(works.Job, pin.Job);
                pin.Stick();
                break;
            case "cancel":
                source.CancelOnOpen = cancel;
                break;
            case "open":
                source.RentFailure = Errors.Broken();
                break;
            default:
                source.Enqueue(ScriptStep.Fail(Errors.Server("40P01", null)), ScriptStep.Ok());
                break;
        }

        works.Client.Jobs.Remove(works.Job);
        await Assert.ThrowsAnyAsync<Exception>(() => context.SaveChangesAsync(cancel.Token));

        Assert.Equal(EntityState.Deleted, context.Entry(works.Job).State);
        if (failure != "setter")
            Assert.Equal(EntityState.Deleted, context.Entry(step).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(works.Client).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(works.Other).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(works.Tool).State);
        if (failure == "cycle")
            Assert.Equal((EntityState.Added, EntityState.Added), (context.Entry(hen).State, context.Entry(egg).State));
        if (failure == "value")
            Assert.Equal(EntityState.Added, context.Entry(stamp).State);
        if (failure == "setter")
            Assert.Equal((EntityState.Unchanged, (int?)1), (context.Entry(pin).State, pin.JobId));

        // Reloading the orphan and what its deletion reached keeps them.
        context.Entry(hen).State = EntityState.Detached;
        context.Entry(egg).State = EntityState.Detached;
        context.Entry(stamp).State = EntityState.Detached;
        pin.Unstick();
        source.CancelOnOpen = null;
        source.RentFailure = null;
        source.Enqueue(Rows([1, 1]));
        await context.Entry(works.Job).ReloadAsync();
        if (context.Entry(step).State == EntityState.Deleted)
        {
            source.Enqueue(Rows([11, 1, 1]));
            await context.Entry(step).ReloadAsync();
        }
        Assert.Equal(EntityState.Unchanged, context.Entry(works.Job).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(step).State);
        Assert.Same(works.Client, works.Job.Client);
        Assert.Contains(works.Job, works.Client.Jobs);
        int sent = source.Sent.Count;
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(sent, source.Sent.Count);
    }

    public static TheoryData<string> Restatements() => ["Modified", "Attach", "Update", "Reload"];

    [Theory]
    [MemberData(nameof(Restatements))]
    public async Task An_orphan_given_an_explicit_state_keeps_its_row(string how)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client: false, source);
        ShopRows shop = SeedShop(context);
        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);

        switch (how)
        {
            case "Modified":
                context.Entry(shop.Order).State = EntityState.Modified;
                break;
            case "Attach":
                context.Attach(shop.Order);
                break;
            case "Update":
                context.Update(shop.Order);
                break;
            default:
                source.Enqueue(Rows([10, 1, On, 0m]));
                await context.Entry(shop.Order).ReloadAsync();
                break;
        }

        bool written = how is "Modified" or "Update";
        AssertOrder(context, shop.Order, written ? EntityState.Modified : EntityState.Unchanged, shop.First, shop.Second);
        int sent = source.Sent.Count;
        if (written)
            source.Enqueue(ScriptStep.Rows(new StatementResult(1)));
        Assert.Equal(written ? 1 : 0, await context.SaveChangesAsync());
        Assert.Equal(written ? ["UPDATE \"Order\""] : [], WriteHeads(source));
        Assert.Equal(sent + (written ? 1 : 0), source.Sent.Count);
        AssertLines(context, shop.Order, EntityState.Unchanged);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_orphan_added_again_is_inserted(bool byState)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client: false, source);
        ShopRows shop = SeedShop(context);
        var fresh = new Rel.Order
        {
            Id = 30,
            CustomerId = 1,
            PlacedOn = On,
        };
        context.Add(fresh);
        shop.First.Orders.Remove(fresh);
        Assert.Equal(EntityState.Added, Detected(context, fresh));

        if (byState)
            context.Entry(fresh).State = EntityState.Added;
        else
            context.Add(fresh);

        AssertOrder(context, fresh, EntityState.Added, shop.First, shop.Second);
        source.Enqueue(ScriptStep.Rows(new StatementResult(1)));
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(["INSERT INTO \"Order\""], WriteHeads(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_orphan_given_to_another_customer_then_updated_saves_under_it(bool byReference)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using DbContext context = Shop(client: false, source);
        ShopRows shop = SeedShop(context);
        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);

        if (byReference)
            shop.Order.Customer = shop.Second;
        else
            shop.Second.Orders.Add(shop.Order);
        context.Update(shop.Order);

        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(["UPDATE \"Order\""], WriteHeads(source));
        Assert.Contains((ScalarKind.Int32, (object?)2), source.Parameters[0]);
        AssertOrder(context, shop.Order, EntityState.Unchanged, shop.Second, shop.First);
    }

    [Fact]
    public async Task A_pet_without_a_reference_given_to_another_owner_then_updated_saves_under_it()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new WorksContext(Scripted.Options<WorksContext>(source));
        var pet = new Pet { Id = 5, OwnerId = 1 };
        var first = new Owner { Id = 1, Pets = { pet } };
        var second = new Owner { Id = 2 };
        context.Attach(first);
        context.Attach(second);
        first.Pets.Remove(pet);
        context.StateManager.DetectChanges();
        InternalEntry entry = context.StateManager.Find(pet)!;
        Assert.True(context.StateManager.Deletes.IsSevered(entry, entry.EntityType.ForeignKeys.Single()));

        second.Pets.Add(pet);
        context.Update(pet);

        Assert.False(context.StateManager.Deletes.IsSevered(entry, entry.EntityType.ForeignKeys.Single()));
        Assert.Same(pet, Assert.Single(first.Pets));
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(["UPDATE \"Pet\""], WriteHeads(source));
        Assert.Contains((ScalarKind.Int32, (object?)2), source.Parameters[0]);
        Assert.Equal(2, pet.OwnerId);
        Assert.Same(pet, Assert.Single(second.Pets));
        Assert.Empty(first.Pets);
    }

    [Fact]
    public async Task A_severed_dependent_with_a_null_required_key_stays_severed_when_updated()
    {
        var source = new ScriptedSource();
        await using DbContext context = Create(DeleteBehavior.Restrict, required: true, source);
        var order = new Order { Id = 10 };
        var customer = new Customer { Id = 1, Orders = [order] };
        context.Attach(customer);
        order.CustomerId = null;
        _ = context.Entry(order).State;

        context.Update(order);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Equal(Severed, error.Message);
        Assert.Empty(source.Sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_orphan_left_deleted_by_a_failed_save_is_kept_when_restored(bool reload)
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Server("40P01", null)));
        await using DbContext context = Shop(client: false, source);
        ShopRows shop = SeedShop(context);
        shop.Second.Orders.Remove(shop.Other);
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(EntityState.Deleted, context.Entry(shop.Other).State);

        if (reload)
        {
            source.Enqueue(Rows([20, 2, On, 0m]));
            await context.Entry(shop.Other).ReloadAsync();
        }
        else
        {
            context.Entry(shop.Other).State = EntityState.Unchanged;
        }

        AssertOrder(context, shop.Other, EntityState.Unchanged, shop.Second, shop.First);
        int sent = source.Sent.Count;
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(sent, source.Sent.Count);
    }

    public static TheoryData<string> Loads() => ["read again", "include", "split", "load"];

    [Theory]
    [MemberData(nameof(Loads))]
    public async Task A_customer_loaded_again_leaves_out_its_orphan(string how)
    {
        var source = new ScriptedSource();
        await using DbContext context = Shop(client: false, source);
        ShopRows shop = SeedShop(context);
        shop.First.Orders.Remove(shop.Order);
        _ = Detected(context, shop.Order);

        Rel.Customer customer = shop.First;
        switch (how)
        {
            case "read again":
                context.Entry(shop.First).State = EntityState.Detached;
                source.Enqueue(Rows([1, ""]));
                customer = Assert.Single(await context.Set<Rel.Customer>().Where(c => c.Id == 1).ToListAsync());
                Assert.NotSame(shop.First, customer);
                break;
            case "include":
                source.Enqueue(Rows([1, "", 10, 1, On, 0m]));
                Assert.Same(
                    customer,
                    Assert.Single(await context.Set<Rel.Customer>().Include(c => c.Orders).Where(c => c.Id == 1).ToListAsync())
                );
                break;
            case "split":
                source.Enqueue(Rows([1, ""]), Rows([10, 1, On, 0m, 1]));
                Assert.Same(
                    customer,
                    Assert.Single(
                        await context
                            .Set<Rel.Customer>()
                            .Include(c => c.Orders)
                            .AsSplitQuery()
                            .Where(c => c.Id == 1)
                            .ToListAsync()
                    )
                );
                break;
            default:
                source.Enqueue(Rows([10, 1, On, 0m]));
                await context.Entry(shop.First).Collection(c => c.Orders).LoadAsync();
                break;
        }

        Assert.DoesNotContain(shop.Order, customer.Orders);
        Assert.Null(shop.Order.Customer);
        Assert.Equal(EntityState.Unchanged, Detected(context, shop.Order));
        source.Enqueue(Deletes(3));
        Assert.Equal(3, await context.SaveChangesAsync());
        Assert.Equal(EntityState.Detached, context.Entry(shop.Order).State);
    }

    [Fact]
    public async Task A_part_severed_from_its_job_goes_with_its_removed_kit()
    {
        await using var context = new WorksContext(Scripted.Options<WorksContext>(new ScriptedSource()));
        Works works = SeedWorks(context);
        var kit = new Kit { Id = 1 };
        var part = new Part
        {
            Id = 21,
            JobId = 1,
            KitId = 1,
        };
        context.Attach(kit);
        context.Attach(part);
        Assert.Same(part, Assert.Single(works.Job.Parts));

        works.Job.Parts.Remove(part);
        Assert.Equal(EntityState.Unchanged, Detected(context, part));
        InternalEntry entry = context.StateManager.Find(part)!;
        Assert.True(
            context.StateManager.Deletes.IsSevered(
                entry,
                entry.EntityType.ForeignKeys.Single(key => key.Principal.ClrType == typeof(Job))
            )
        );
        Assert.False(
            context.StateManager.Deletes.IsSevered(
                entry,
                entry.EntityType.ForeignKeys.Single(key => key.Principal.ClrType == typeof(Kit))
            )
        );
        context.Remove(kit);

        Assert.Equal(EntityState.Deleted, context.Entry(part).State);
    }

    private static async Task AssertRefusedAsync<TEntity>(
        DbContext context,
        ScriptedSource source,
        string message,
        TEntity orphan
    )
        where TEntity : class
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Equal(message, error.Message);
        Assert.Empty(source.Sent);
        Assert.Equal(EntityState.Unchanged, context.Entry(orphan).State);
        Assert.True(context.StateManager.Deletes.IsSevered(context.StateManager.Find(orphan)!, Severing(context, orphan)));
    }

    private static RuntimeForeignKey Severing(DbContext context, object orphan) =>
        context.StateManager.Find(orphan)!.EntityType.ForeignKeys.Single(key => key.Principal.ClrType == typeof(Client));

    private sealed record ShopRows(
        Rel.Customer First,
        Rel.Customer Second,
        Rel.Order Order,
        Rel.Order Other,
        Rel.Passport P11,
        Rel.Passport P12
    );

    private static DbContext Shop(bool client, ScriptedSource source) =>
        client
            ? new ClientCascadeShop(Scripted.Options<ClientCascadeShop>(source))
            : new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));

    // Customer 1 holds order 10 (lines 100 and 101) and passport 11; customer 2 holds order 20 and passport 12.
    private static ShopRows SeedShop(DbContext context)
    {
        var order = new Rel.Order
        {
            Id = 10,
            CustomerId = 1,
            PlacedOn = On,
            Lines = [new Rel.Line { OrderId = 10, LineNo = 100 }, new Rel.Line { OrderId = 10, LineNo = 101 }],
        };
        var other = new Rel.Order
        {
            Id = 20,
            CustomerId = 2,
            PlacedOn = On,
        };
        var first = new Rel.Customer
        {
            Id = 1,
            Orders = { order },
            Passport = new Rel.Passport { Id = 11, CustomerId = 1 },
        };
        var second = new Rel.Customer
        {
            Id = 2,
            Orders = { other },
            Passport = new Rel.Passport { Id = 12, CustomerId = 2 },
        };
        context.Attach(first);
        context.Attach(second);
        return new ShopRows(first, second, order, other, first.Passport!, second.Passport!);
    }

    private static void Sever(ShopRows shop, bool byReference)
    {
        if (byReference)
            shop.Order.Customer = null!;
        else
            shop.First.Orders.Remove(shop.Order);
    }

    private static EntityState Detected<TEntity>(DbContext context, TEntity entity)
        where TEntity : class
    {
        context.StateManager.DetectChanges();
        return context.Entry(entity).State;
    }

    private static void AssertOrder(DbContext context, Rel.Order order, EntityState state, Rel.Customer owner, Rel.Customer other)
    {
        Assert.Equal((state, owner.Id), (Detected(context, order), order.CustomerId));
        Assert.Same(owner, order.Customer);
        Assert.Single(owner.Orders, member => ReferenceEquals(member, order));
        Assert.DoesNotContain(order, other.Orders);
    }

    private static void AssertLines(DbContext context, Rel.Order order, EntityState state) =>
        Assert.All(order.Lines, line => Assert.Equal(state, context.Entry(line).State));

    private static void AssertSteps(DbContext context, Job job, EntityState state) =>
        Assert.All(job.Steps, step => Assert.Equal(state, context.Entry(step).State));

    private static string[] Writes(ScriptedSource source) =>
        [
            .. source
                .Sent.SelectMany(trip => trip)
                .Where(sql =>
                    sql.StartsWith("INSERT", StringComparison.Ordinal)
                    || sql.StartsWith("UPDATE", StringComparison.Ordinal)
                    || sql.StartsWith("DELETE", StringComparison.Ordinal)
                ),
        ];

    // Each write's verb and table.
    private static string[] WriteHeads(ScriptedSource source) =>
        [
            .. Writes(source)
                .Select(sql => string.Join(' ', sql.Split(' ').Take(sql.StartsWith("UPDATE", StringComparison.Ordinal) ? 2 : 3))),
        ];

    private static ScriptStep[] Deletes(int count) =>
        [ScriptStep.Rows([.. Enumerable.Range(0, count).Select(_ => new StatementResult(1))]), ScriptStep.Ok()];

    private static ScriptStep Rows(params object?[][] rows) => ScriptStep.Rows(new StatementResult(-1, rows));

    private sealed record Works(Client Client, Job Job, Job Other, Tool Tool);

    // Client 1 holds job 1, with step 11 of tool 1, and job 2.
    private static Works SeedWorks(DbContext context)
    {
        var tool = new Tool { Id = 1 };
        var job = new Job
        {
            Id = 1,
            ClientId = 1,
            Steps =
            {
                new Chore
                {
                    Id = 11,
                    JobId = 1,
                    ToolId = 1,
                },
            },
        };
        var other = new Job { Id = 2, ClientId = 1 };
        var client = new Client { Id = 1, Jobs = { job, other } };
        context.Attach(tool);
        context.Attach(client);
        return new Works(client, job, other, tool);
    }

    public sealed class ClientCascadeShop(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Rel.ShopContext.Configure(modelBuilder, Options);
            modelBuilder
                .Entity<Rel.Customer>()
                .HasMany(customer => customer.Orders)
                .WithOne(order => order.Customer)
                .OnDelete(DeleteBehavior.ClientCascade);
            modelBuilder
                .Entity<Rel.Order>()
                .HasMany(order => order.Lines)
                .WithOne(line => line.Order)
                .OnDelete(DeleteBehavior.ClientCascade);
            modelBuilder
                .Entity<Rel.Customer>()
                .HasOne(customer => customer.Passport)
                .WithOne(passport => passport.Customer)
                .HasForeignKey<Rel.Passport>(passport => passport.CustomerId)
                .OnDelete(DeleteBehavior.ClientCascade);
        }
    }

    public sealed class TreeContext<TBehavior>(DbContextOptions options) : DbContext(options)
        where TBehavior : IBehavior
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder
                .Entity<Rel.Folder>()
                .HasOne(folder => folder.Parent)
                .WithMany(folder => folder.Children)
                .HasForeignKey(folder => folder.ParentId)
                .IsRequired()
                .OnDelete(TBehavior.Value);
    }

    public sealed class Client
    {
        public int Id { get; set; }

        public List<Job> Jobs { get; set; } = [];

        public List<Unit> Units { get; set; } = [];
    }

    public sealed class Job
    {
        public int Id { get; set; }

        public int ClientId { get; set; }

        public Client Client { get; set; } = null!;

        public List<Chore> Steps { get; set; } = [];

        public List<Memo> Memos { get; set; } = [];

        public List<Part> Parts { get; set; } = [];
    }

    public sealed class Tool
    {
        public int Id { get; set; }

        public List<Chore> Steps { get; set; } = [];
    }

    public sealed class Chore
    {
        public int Id { get; set; }

        public int JobId { get; set; }

        public Job Job { get; set; } = null!;

        public int ToolId { get; set; }

        public Tool Tool { get; set; } = null!;
    }

    public sealed class Memo
    {
        public int Id { get; set; }

        public int JobId { get; set; }

        public Job Job { get; set; } = null!;
    }

    public sealed class Kit
    {
        public int Id { get; set; }

        public List<Part> Parts { get; set; } = [];
    }

    public sealed class Part
    {
        public int Id { get; set; }

        public int JobId { get; set; }

        public Job Job { get; set; } = null!;

        public int KitId { get; set; }

        public Kit Kit { get; set; } = null!;
    }

    /// <summary>An optional dependent of a job whose reference refuses any change once it is stuck.</summary>
    public sealed class Pin
    {
        private Job? job;
        private bool stuck;

        public int Id { get; set; }

        public int? JobId { get; set; }

        public Job? Job
        {
            get => job;
            set =>
                job =
                    stuck && !ReferenceEquals(value, job)
                        ? throw new InvalidOperationException("A stuck pin keeps its job.")
                        : value;
        }

        public void Stick() => stuck = true;

        public void Unstick() => stuck = false;
    }

    /// <summary>A client's unit, the required dependent of another unit unless its parent key is null.</summary>
    public sealed class Unit
    {
        public int Id { get; set; }

        public int ClientId { get; set; }

        public Client Client { get; set; } = null!;

        public int? ParentId { get; set; }

        public Unit? Parent { get; set; }

        public List<Unit> Children { get; set; } = [];
    }

    public sealed class Hen
    {
        public int Id { get; set; }

        public int EggId { get; set; }

        public Egg Egg { get; set; } = null!;
    }

    public sealed class Egg
    {
        public int Id { get; set; }

        public int HenId { get; set; }

        public Hen Hen { get; set; } = null!;
    }

    public sealed class Stamp
    {
        public int Id { get; set; }

        public DateTime At { get; set; }
    }

    public sealed class Owner
    {
        public int Id { get; set; }

        public List<Pet> Pets { get; set; } = [];
    }

    public sealed class Pet
    {
        public int Id { get; set; }

        public int OwnerId { get; set; }
    }

    public sealed class WorksContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Client>().HasMany(c => c.Jobs).WithOne(j => j.Client).HasForeignKey(j => j.ClientId);
            modelBuilder.Entity<Client>().HasMany(c => c.Units).WithOne(u => u.Client).HasForeignKey(u => u.ClientId);
            modelBuilder
                .Entity<Unit>()
                .HasOne(u => u.Parent)
                .WithMany(u => u.Children)
                .HasForeignKey(u => u.ParentId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Job>().HasMany(j => j.Steps).WithOne(s => s.Job).HasForeignKey(s => s.JobId);
            modelBuilder
                .Entity<Tool>()
                .HasMany(t => t.Steps)
                .WithOne(s => s.Tool)
                .HasForeignKey(s => s.ToolId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder
                .Entity<Job>()
                .HasMany(j => j.Memos)
                .WithOne(m => m.Job)
                .HasForeignKey(m => m.JobId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Job>().HasMany(j => j.Parts).WithOne(p => p.Job).HasForeignKey(p => p.JobId);
            modelBuilder.Entity<Kit>().HasMany(k => k.Parts).WithOne(p => p.Kit).HasForeignKey(p => p.KitId);
            modelBuilder
                .Entity<Pin>()
                .HasOne(p => p.Job)
                .WithMany()
                .HasForeignKey(p => p.JobId)
                .OnDelete(DeleteBehavior.ClientSetNull);
            // Restrict: detaching an Added hen in a cascading cycle recurses without end (a separate defect).
            modelBuilder
                .Entity<Hen>()
                .HasOne(h => h.Egg)
                .WithMany()
                .HasForeignKey(h => h.EggId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder
                .Entity<Egg>()
                .HasOne(e => e.Hen)
                .WithMany()
                .HasForeignKey(e => e.HenId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Stamp>();
            modelBuilder.Entity<Owner>().HasMany(o => o.Pets).WithOne().HasForeignKey(p => p.OwnerId);
        }
    }
}
