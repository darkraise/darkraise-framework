using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class ChainedSaveTests
{
    [Fact]
    public async Task Chain_is_one_batch_and_the_commit()
    {
        // A5: a new customer with two new orders of two lines each is one chain, sent in one batch with BEGIN.
        var source = new ScriptedSource(ScriptStep.Rows(Row(1L, 5, 1L, 10, 1L, 11, 1L, 1L, 1L, 1L)), ScriptStep.Ok());
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var first = new Rel.Order { Lines = [new Rel.Line { LineNo = 1, Item = "a" }, new Rel.Line { LineNo = 2, Item = "b" }] };
        var second = new Rel.Order { Lines = [new Rel.Line { LineNo = 1, Item = "c" }, new Rel.Line { LineNo = 2, Item = "d" }] };
        var customer = new Rel.Customer { Name = "Ada", Orders = [first, second] };
        context.Add(customer);

        Assert.Equal(7, await context.SaveChangesAsync());

        Assert.Equal(2, source.RoundTrips);
        Assert.Equal("BEGIN", source.Sent[0][0]);
        Assert.StartsWith(
            "WITH \"c0\" AS (INSERT INTO \"Customer\"",
            Assert.Single(source.Sent[0].Skip(1)),
            StringComparison.Ordinal
        );
        Assert.Equal(["COMMIT"], source.Sent[1]);
        // Referenced keys are read by the statement itself: the customer's name, each order's two values, each line's two.
        Assert.Equal(13, Assert.Single(source.Parameters).Count);
        Assert.Equal((5, 10, 11), (customer.Id, first.Id, second.Id));
        Assert.Equal((5, 5), (first.CustomerId, second.CustomerId));
        Assert.All(first.Lines, line => Assert.Equal(10, line.OrderId));
        Assert.All(second.Lines, line => Assert.Equal(11, line.OrderId));
        Assert.All(context.StateManager.Entries, entry => Assert.Equal(EntityState.Unchanged, entry.State));

        // A chain that is the save's only statement still runs inside BEGIN and COMMIT (R1), never alone.
        var lone = new ScriptedSource(ScriptStep.Rows(Row(1L, 6, 1L, 12)), ScriptStep.Ok());
        await using var other = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(lone));
        var order = new Rel.Order();
        other.Add(new Rel.Customer { Name = "Bo", Orders = [order] });

        Assert.Equal(2, await other.SaveChangesAsync());

        Assert.Equal(2, lone.RoundTrips);
        Assert.Equal(2, lone.Sent[0].Count);
        Assert.Equal("BEGIN", lone.Sent[0][0]);
        Assert.Equal(["COMMIT"], lone.Sent[1]);
        Assert.Equal((12, 6), (order.Id, order.CustomerId));
    }

    public static TheoryData<string> Failing => ["update", "insert"];

    [Theory]
    [MemberData(nameof(Failing))]
    public async Task Count_other_than_one_rolls_back(string member)
    {
        // The customer's insert counts 1 and reads back 5; the order's member counts 0 (an update matching no row, or an
        // insert a trigger suppressed, whose read-back is then NULL).
        StatementResult row = member == "update" ? Row(1L, 5, 0L) : Row(1L, 5, 0L, null);
        var source = new ScriptedSource(ScriptStep.Rows(row), ScriptStep.Ok());
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var customer = new Rel.Customer { Name = "Ada" };
        Rel.Order order;
        if (member == "update")
        {
            order = new Rel.Order { Id = 10, CustomerId = 1 };
            context.Attach(order);
            order.Customer = customer;
        }
        else
        {
            order = new Rel.Order { Customer = customer };
            context.Add(order);
        }
        context.StateManager.DetectChanges();
        EntityState[] states = [.. context.StateManager.Entries.Select(entry => entry.State)];
        (int, int, int) keys = (customer.Id, order.Id, order.CustomerId);

        DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );

        Assert.Same(order, Assert.Single(error.Entries).Entity);
        Assert.Equal(["ROLLBACK"], source.Sent[1]);
        Assert.Equal(keys, (customer.Id, order.Id, order.CustomerId));
        Assert.Equal(states, context.StateManager.Entries.Select(entry => entry.State));
        Assert.Same(customer, order.Customer);
        Assert.Equal([order], customer.Orders);
    }

    public static TheoryData<string> Cuts => ["inserted row", "unique index", "members", "columns", "parameters", "bytes"];

    [Theory]
    [MemberData(nameof(Cuts))]
    public void Cut_rules(string cut)
    {
        // Each case makes a chain of two and keeps one command out of it, which refers to the chain across a round trip.
        (DbContext context, Func<List<SaveCommand>, ChainLimits> limits, Func<SaveCommand, bool> left) = Case(cut);
        using (context)
        {
            List<SaveCommand> commands = Commands(context);
            List<SaveChain> chains = SaveChain.Build(commands, PostgresSqlDialect.Instance, limits(commands));

            SaveChain chain = Assert.Single(chains);
            Assert.Equal(2, chain.Count);
            int outside = Assert.Single(Enumerable.Range(0, commands.Count), i => i < chain.Start || i >= chain.End);
            Assert.True(left(commands[outside]));
            Assert.True(outside >= chain.End);
            List<int> ends = SaveLevels.Split(commands, 1000, 8L * 1024 * 1024, chains);
            Assert.Equal([chain.End, commands.Count], ends);
        }
    }

    [Fact]
    public void Default_limits()
    {
        Assert.Equal(new ChainLimits(1000, 1600, 65_535, 8L * 1024 * 1024), ChainLimits.Default);
    }

    [Fact]
    public async Task Cut_falls_back_to_a_later_batch()
    {
        // A new hen and egg: the egg (its key to the hen NULL) and the hen are one chain; the egg's update setting that key
        // updates a row the chain inserts, so it goes to the next batch with both generated keys.
        var source = new ScriptedSource(
            ScriptStep.Rows(Row(1L, 20, 1L, 30)),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var context = new SaveOrderTests.OptionalCycleContext(
            Scripted.Options<SaveOrderTests.OptionalCycleContext>(source)
        );
        var hen = new SaveOrderTests.Hen();
        var egg = new SaveOrderTests.Egg { Hen = hen };
        hen.Egg = egg;
        context.Add(hen);

        Assert.Equal(3, await context.SaveChangesAsync());

        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(
            """
            WITH "c0" AS (INSERT INTO "Egg" ("HenId") VALUES ($1) RETURNING "Id"),
                 "c1" AS (INSERT INTO "Hen" ("EggId") SELECT "Id" FROM "c0" RETURNING "Id")
            SELECT (SELECT count(*) FROM "c0"), (SELECT "Id" FROM "c0"),
                   (SELECT count(*) FROM "c1"), (SELECT "Id" FROM "c1")
            """,
            source.Sent[0][1]
        );
        Assert.StartsWith("UPDATE \"Egg\"", Assert.Single(source.Sent[1]), StringComparison.Ordinal);
        Assert.Equal(["COMMIT"], source.Sent[2]);
        Assert.Equal([(ScalarKind.Int32, (object?)null)], source.Parameters[0]);
        Assert.Equal([(ScalarKind.Int32, (object?)30), (ScalarKind.Int32, 20)], source.Parameters[1]);
        Assert.Equal((30, 20, 20, 30), (hen.Id, hen.EggId, egg.Id, egg.HenId));
    }

    [Fact]
    public async Task Return_value_sums_counts()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1), Row(1L, 5, 1L, 10)), ScriptStep.Ok());
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var note = new Rel.Note { Id = 7 };
        context.Attach(note);
        context.Remove(note);
        context.Add(new Rel.Customer { Name = "Ada", Orders = [new Rel.Order()] });

        Assert.Equal(3, await context.SaveChangesAsync());

        Assert.Equal(3, source.Sent[0].Count);
        Assert.StartsWith("DELETE FROM \"Note\"", source.Sent[0][1], StringComparison.Ordinal);
        Assert.StartsWith("WITH ", source.Sent[0][2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chain_runs_in_the_user_transaction_savepoint()
    {
        // Inside a user transaction the chain follows the save's SAVEPOINT; a member counting 0 rolls back to it, and the
        // transaction goes on.
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(0), Row(1L, 5, 0L, null)),
            ScriptStep.Ok(),
            ScriptStep.Ok(),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        var order = new Rel.Order();
        context.Add(new Rel.Customer { Name = "Ada", Orders = [order] });

        DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );

        Assert.Same(order, Assert.Single(error.Entries).Entity);
        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1"], source.Sent[0].Take(2));
        Assert.StartsWith("WITH ", Assert.Single(source.Sent[0].Skip(2)), StringComparison.Ordinal);
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_1"], source.Sent[1]);
        Assert.DoesNotContain(source.Sent.SelectMany(batch => batch), statement => statement == "COMMIT");
        Assert.Equal((0, 0), (order.Id, order.CustomerId));
    }

    [Fact]
    public async Task Server_error_names_the_chain_entries()
    {
        // The delete is statement 0 and the chain statement 1: a foreign-key error in the chain names all its entries.
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Server("23503", statementIndex: 1), completedStatements: 1),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var note = new Rel.Note { Id = 7 };
        context.Attach(note);
        context.Remove(note);
        var order = new Rel.Order();
        var customer = new Rel.Customer { Name = "Ada", Orders = [order] };
        context.Add(customer);

        DbUpdateException error = await Assert.ThrowsAnyAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal([customer, order], error.Entries.Select(entry => entry.Entity));
        Assert.Equal(["ROLLBACK"], source.Sent[1]);
        Assert.Equal((0, 0), (customer.Id, order.Id));
    }

    [Fact]
    public async Task Not_cached()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Row(1L, 5, 1L, 10)), ScriptStep.Ok());
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        context.Add(new Rel.Customer { Name = "Ada", Orders = [new Rel.Order()] });

        await context.SaveChangesAsync();

        Assert.StartsWith("WITH ", source.Sent[0][1], StringComparison.Ordinal);
        Assert.Contains(
            context.GetStatements().Texts,
            text => text.StartsWith("INSERT INTO \"Order\"", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(context.GetStatements().Texts, text => text.StartsWith("WITH", StringComparison.Ordinal));
    }

    private static (DbContext Context, Func<List<SaveCommand>, ChainLimits> Limits, Func<SaveCommand, bool> Left) Case(string cut)
    {
        ChainLimits Default(List<SaveCommand> _) => ChainLimits.Default;
        switch (cut)
        {
            case "inserted row":
            {
                var context = new SaveOrderTests.OptionalCycleContext(
                    Scripted.Options<SaveOrderTests.OptionalCycleContext>(new ScriptedSource())
                );
                var hen = new SaveOrderTests.Hen();
                var egg = new SaveOrderTests.Egg { Hen = hen };
                hen.Egg = egg;
                context.Add(hen);
                return (context, Default, command => command.Kind == SaveKind.Update && command.Entry.Entity == egg);
            }
            case "unique index":
            {
                // The existing node releases code "a" and the new one takes it: a unique-index edge between two commands
                // that both read the new parent's key.
                var context = new SaveOrderTests.NodeContext(Scripted.Options<SaveOrderTests.NodeContext>(new ScriptedSource()));
                var existing = new SaveOrderTests.Node { Id = 1, Code = "a" };
                context.Attach(existing);
                var parent = new SaveOrderTests.Node { Code = "p" };
                existing.Code = "b";
                existing.Parent = parent;
                var taker = new SaveOrderTests.Node { Code = "a", Parent = parent };
                context.Add(taker);
                return (context, Default, command => command.Entry.Entity == taker);
            }
            default:
            {
                var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
                var last = new Rel.Order();
                context.Add(new Rel.Customer { Name = "Ada", Orders = [new Rel.Order(), last] });
                // The customer and the first order fit; the second order passes the limit.
                Func<List<SaveCommand>, ChainLimits> limits = cut switch
                {
                    "members" => _ => ChainLimits.Default with { Members = 2 },
                    "columns" => _ => ChainLimits.Default with { Columns = 5 },
                    "parameters" => _ => ChainLimits.Default with { Parameters = 3 },
                    _ => commands => ChainLimits.Default with { Bytes = commands[0].EstimatedBytes + commands[1].EstimatedBytes },
                };
                return (context, limits, command => command.Entry.Entity == last);
            }
        }
    }

    private static List<SaveCommand> Commands(DbContext context)
    {
        StateManager manager = context.StateManager;
        manager.DetectChanges();
        IReadOnlyList<InternalEntry> pending = manager.Pending();
        manager.PrepareAddedKeys();
        return SaveCommandBuilder.Build(context, pending);
    }

    private static StatementResult Row(params object?[] values) => new(1, [values]);
}
