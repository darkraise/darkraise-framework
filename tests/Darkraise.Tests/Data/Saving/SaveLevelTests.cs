using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class SaveLevelTests
{
    private const string InsertCustomer = "INSERT INTO \"Customer\"";
    private const string InsertOrder = "INSERT INTO \"Order\"";
    private const string InsertLine = "INSERT INTO \"Line\"";

    [Fact]
    public async Task Three_levels_three_batches()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Key(5)),
            ScriptStep.Rows(Key(10), Key(11)),
            ScriptStep.Rows(Written(4)),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        (Rel.Customer customer, Rel.Order first, Rel.Order second) = Graph(context);

        Assert.Equal(7, await context.SaveChangesAsync());

        Assert.Equal(4, source.RoundTrips);
        Assert.Equal("BEGIN", source.Sent[0][0]);
        Assert.StartsWith(InsertCustomer, Assert.Single(source.Sent[0].Skip(1)), StringComparison.Ordinal);
        Assert.All(source.Sent[1], sql => Assert.StartsWith(InsertOrder, sql, StringComparison.Ordinal));
        Assert.Equal(2, source.Sent[1].Count);
        Assert.All(source.Sent[2], sql => Assert.StartsWith(InsertLine, sql, StringComparison.Ordinal));
        Assert.Equal(4, source.Sent[2].Count);
        Assert.Equal(["COMMIT"], source.Sent[3]);

        // Each later batch sends the read-back values of the batch before it.
        Assert.Contains((ScalarKind.Int32, (object?)5), source.Parameters[1]);
        Assert.Contains((ScalarKind.Int32, (object?)5), source.Parameters[2]);
        Assert.Equal(
            [(10, "a"), (10, "b"), (11, "c"), (11, "d")],
            source.Parameters.Skip(3).Select(line => ((int)line[0].Value!, (string)line[2].Value!)).OrderBy(line => line.Item2)
        );

        Assert.Equal((5, 10, 11), (customer.Id, first.Id, second.Id));
        Assert.Equal((5, 5), (first.CustomerId, second.CustomerId));
        Assert.All(first.Lines, line => Assert.Equal(10, line.OrderId));
        Assert.All(second.Lines, line => Assert.Equal(11, line.OrderId));
        Assert.All(context.StateManager.Entries, entry => Assert.Equal(EntityState.Unchanged, entry.State));
    }

    [Fact]
    public async Task No_generated_value_is_one_batch()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Written(3)), ScriptStep.Ok());
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        var line = new Rel.Line { LineNo = 1, Item = "pen" };
        var order = new Rel.Order { Id = 10, Lines = [line] };
        context.Add(
            new Rel.Customer
            {
                Id = 1,
                Name = "Ada",
                Orders = [order],
            }
        );

        Assert.Equal(3, await context.SaveChangesAsync());

        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(4, source.Sent[0].Count);
        Assert.Equal(["COMMIT"], source.Sent[1]);
        Assert.Equal((1, 10), (order.CustomerId, line.OrderId));
    }

    [Fact]
    public async Task Failure_in_a_later_level_rolls_back()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Key(5)),
            ScriptStep.Fail(Errors.Server("23503", null), completedStatements: 1),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        (Rel.Customer customer, Rel.Order first, Rel.Order second) = Graph(context);
        Rel.Line[] lines = [.. first.Lines, .. second.Lines];

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(["ROLLBACK"], source.Sent[2]);
        Assert.Equal((0, 0, 0), (customer.Id, first.Id, second.Id));
        Assert.Equal((0, 0), (first.CustomerId, second.CustomerId));
        Assert.All(lines, line => Assert.Equal(0, line.OrderId));
        Assert.Equal([first, second], customer.Orders);
        Assert.All(new[] { first, second }, order => Assert.Same(customer, order.Customer));
        Assert.Equal(2, first.Lines.Count);
        Assert.Equal(2, second.Lines.Count);
        Assert.All(lines, line => Assert.NotNull(line.Order));
        Assert.Equal(7, context.StateManager.Entries.Count);
        Assert.All(context.StateManager.Entries, entry => Assert.Equal(EntityState.Added, entry.State));
    }

    [Fact]
    public async Task Failure_in_a_later_level_rolls_back_to_the_savepoint()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(0), Key(5)),
            ScriptStep.Fail(Errors.Server("23503", 1), completedStatements: 1),
            ScriptStep.Ok(),
            ScriptStep.Rows(new StatementResult(0), new StatementResult(0), Key(6)),
            ScriptStep.Rows(Key(10), Key(11)),
            ScriptStep.Rows(Written(4)),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        (Rel.Customer customer, Rel.Order first, Rel.Order second) = Graph(context);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(second, Assert.Single(error.Entries).Entity);
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_1"], source.Sent[2]);
        Assert.Equal((0, 0, 0), (customer.Id, first.Id, second.Id));
        Assert.Equal(7, context.StateManager.Entries.Count);
        Assert.All(context.StateManager.Entries, entry => Assert.Equal(EntityState.Added, entry.State));

        Assert.Equal(7, await context.SaveChangesAsync());
        await transaction.CommitAsync();
        Assert.Equal((6, 6, 10), (customer.Id, first.CustomerId, first.Lines[0].OrderId));
        Assert.Equal(0, source.Remaining);
    }

    [Fact]
    public async Task Cycle_fix_ups_across_levels()
    {
        // A new hen and egg requiring each other through the egg's optional key: the egg goes first with the key NULL,
        // the hen sends the egg's generated id, and the egg's update sends both generated ids; the save returns the sum
        // of the three row counts (R7).
        var source = new ScriptedSource(
            ScriptStep.Rows(Key(20)),
            ScriptStep.Rows(Key(30)),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using (var context = Cycle(source, out SaveOrderTests.Hen hen, out SaveOrderTests.Egg egg))
        {
            Assert.Equal(3, await context.SaveChangesAsync());

            Assert.Equal(4, source.RoundTrips);
            Assert.Contains((ScalarKind.Int32, (object?)null), source.Parameters[0]);
            Assert.Contains((ScalarKind.Int32, (object?)20), source.Parameters[1]);
            Assert.Equal([(ScalarKind.Int32, (object?)30), (ScalarKind.Int32, 20)], source.Parameters[2]);
            Assert.Equal((30, 20, 20, 30), (hen.Id, hen.EggId, egg.Id, egg.HenId));
            Assert.Equal(EntityState.Unchanged, context.Entry(hen).State);
            Assert.Equal(EntityState.Unchanged, context.Entry(egg).State);
        }

        // The egg's update matching no row fails the save for the egg, rolled back, with nothing applied.
        var missed = new ScriptedSource(
            ScriptStep.Rows(Key(20)),
            ScriptStep.Rows(Key(30)),
            ScriptStep.Rows(new StatementResult(0)),
            ScriptStep.Ok()
        );
        await using (var context = Cycle(missed, out SaveOrderTests.Hen hen, out SaveOrderTests.Egg egg))
        {
            DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                context.SaveChangesAsync()
            );

            Assert.Same(egg, Assert.Single(error.Entries).Entity);
            Assert.Equal(["ROLLBACK"], missed.Sent[3]);
            Assert.Equal((0, 0, (int?)null), (hen.Id, egg.Id, egg.HenId));
            Assert.Equal(EntityState.Added, context.Entry(hen).State);
            Assert.Equal(EntityState.Added, context.Entry(egg).State);
        }

        // The same rows deleting each other: the nulling update and both deletes need no read-back, so one batch.
        var deletes = new ScriptedSource(ScriptStep.Rows(Written(3)), ScriptStep.Ok());
        await using (
            var context = new SaveOrderTests.OptionalCycleContext(
                Scripted.Options<SaveOrderTests.OptionalCycleContext>(deletes, chainedSaves: false)
            )
        )
        {
            var hen = new SaveOrderTests.Hen { Id = 1, EggId = 2 };
            var egg = new SaveOrderTests.Egg
            {
                Id = 2,
                HenId = 1,
                Hen = hen,
            };
            hen.Egg = egg;
            context.Attach(hen);
            context.Remove(egg);
            context.Remove(hen);

            Assert.Equal(3, await context.SaveChangesAsync());

            Assert.Equal(2, deletes.RoundTrips);
            Assert.Equal(4, deletes.Sent[0].Count);
            Assert.Equal(EntityState.Detached, context.Entry(hen).State);
            Assert.Equal(EntityState.Detached, context.Entry(egg).State);
        }
    }

    private static SaveOrderTests.OptionalCycleContext Cycle(
        ScriptedSource source,
        out SaveOrderTests.Hen hen,
        out SaveOrderTests.Egg egg
    )
    {
        var context = new SaveOrderTests.OptionalCycleContext(
            Scripted.Options<SaveOrderTests.OptionalCycleContext>(source, chainedSaves: false)
        );
        hen = new SaveOrderTests.Hen();
        egg = new SaveOrderTests.Egg { Hen = hen };
        hen.Egg = egg;
        context.Add(hen);
        return context;
    }

    // A new customer with two new orders of two lines each: three dependency levels.
    private static (Rel.Customer Customer, Rel.Order First, Rel.Order Second) Graph(DbContext context)
    {
        var first = new Rel.Order { Lines = [new Rel.Line { LineNo = 1, Item = "a" }, new Rel.Line { LineNo = 2, Item = "b" }] };
        var second = new Rel.Order { Lines = [new Rel.Line { LineNo = 1, Item = "c" }, new Rel.Line { LineNo = 2, Item = "d" }] };
        var customer = new Rel.Customer { Name = "Ada", Orders = [first, second] };
        context.Add(customer);
        return (customer, first, second);
    }

    private static StatementResult Key(int key) =>
        new(
            1,
            [
                [key],
            ]
        );

    private static StatementResult[] Written(int count) => [.. Enumerable.Range(0, count).Select(_ => new StatementResult(1))];
}
