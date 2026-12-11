using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Saving;

public sealed class ReloadTests
{
    [Fact]
    public async Task Database_values_are_detached()
    {
        var source = new ScriptedSource(Empty(), Row(AccountRow(branch: 2)), Empty());
        await using Bank.BankContext context = Context(source);
        Assert.Null(await context.Accounts.FindAsync(99));
        Bank.Account account = Account();
        context.Attach(account);
        EntityEntry<Bank.Account> entry = context.Entry(account);
        account.Balance = 9m;
        entry.Property("Region").CurrentValue = "East";

        PropertyValues? database = await entry.GetDatabaseValuesAsync();

        Assert.NotNull(database);
        Assert.Equal(source.Sent[0], source.Sent[1]);
        Assert.StartsWith("SELECT \"Id\", \"Balance\"", Assert.Single(source.Sent[1]), StringComparison.Ordinal);
        Assert.Equal([(ScalarKind.Int32, (object?)7)], source.Parameters[1]);
        Assert.Equal(
            [7, 50m, 2, "n", "Db", "West", Bank.AccountStatus.Frozen, 6],
            database.Properties.Select(property => database[property])
        );
        Assert.Equal((9m, "Ada", 3), (account.Balance, account.Owner, account.Version));
        Assert.Equal("East", entry.CurrentValues["Region"]);
        Assert.Equal(10m, entry.OriginalValues["Balance"]);
        Assert.Equal(EntityState.Modified, entry.State);
        database["Balance"] = 1m;
        Assert.Equal(9m, account.Balance);

        Assert.Null(await entry.GetDatabaseValuesAsync());
        Assert.Equal(EntityState.Modified, entry.State);
        Assert.Equal(3, source.RoundTrips);
    }

    [Fact]
    public async Task Reload_takes_the_row()
    {
        var source = new ScriptedSource(
            Row(AccountRow(branch: 2)),
            Row(AccountRow(branch: 2)),
            Empty(),
            Empty(),
            Empty(),
            Empty(),
            Row(AccountRow(id: 20)),
            Row(DocumentRow(710L))
        );
        await using Bank.BankContext context = Context(source);
        var north = new Bank.Branch { Id = 1, Name = "North" };
        var south = new Bank.Branch { Id = 2, Name = "South" };
        Bank.Account account = Account();
        account.BranchId = 1;
        account.Branch = north;
        context.Attach(north);
        context.Attach(south);
        context.Attach(account);
        EntityEntry<Bank.Account> entry = context.Entry(account);
        account.Balance = 9m;
        Assert.Equal(EntityState.Modified, entry.State);

        await entry.ReloadAsync();

        Assert.Equal(
            (50m, "Db", (int?)2, "n", 6),
            (account.Balance, account.Owner, account.BranchId, account.Note, account.Version)
        );
        Assert.Equal(("West", Bank.AccountStatus.Frozen), (entry.Property("Region").CurrentValue, account.Status));
        Assert.Equal(EntityState.Unchanged, entry.State);
        Assert.Equal(50m, entry.OriginalValues["Balance"]);
        Assert.Equal("West", entry.OriginalValues["Region"]);
        Assert.False(entry.Property("Balance").IsModified);
        Assert.Same(south, account.Branch);
        Assert.Contains(account, south.Accounts);
        Assert.DoesNotContain(account, north.Accounts);

        context.Remove(account);
        Assert.Equal(EntityState.Deleted, entry.State);
        await entry.ReloadAsync();
        Assert.Equal(EntityState.Unchanged, entry.State);

        Bank.Account modified = Account(8);
        Bank.Account deleted = Account(9);
        context.Attach(modified);
        context.Attach(deleted);
        modified.Balance = 1m;
        context.Remove(deleted);
        Bank.Account added = Account(20);
        context.Add(added);
        await context.Entry(modified).ReloadAsync();
        await entry.ReloadAsync();
        await context.Entry(deleted).ReloadAsync();
        await context.Entry(added).ReloadAsync();
        Assert.Equal(
            [EntityState.Detached, EntityState.Detached, EntityState.Detached, EntityState.Added],
            new[] { modified, account, deleted, added }.Select(e => context.Entry(e).State)
        );
        Assert.Equal((1m, 50m), (modified.Balance, account.Balance));

        await context.Entry(added).ReloadAsync();
        Assert.Equal(EntityState.Unchanged, context.Entry(added).State);
        Assert.Equal((50m, 50m), (added.Balance, (decimal)context.Entry(added).OriginalValues["Balance"]!));

        Bank.Document document = new()
        {
            Id = 1,
            Title = "a",
            Tag = "a",
            Version = 700,
        };
        context.Attach(document);
        await context.Entry(document).ReloadAsync();
        Assert.Equal((710u, "t", "g"), (document.Version, document.Title, document.Tag));
        Assert.Equal(710u, context.Entry(document).OriginalValues["Version"]);
        Assert.Equal(EntityState.Unchanged, context.Entry(document).State);
        Assert.Equal(8, source.RoundTrips);
    }

    [Fact]
    public async Task Both_run_as_FindAsync_does()
    {
        var source = new ScriptedSource(Row(AccountRow()), Row(AccountRow()), ScriptStep.Ok());
        await using Bank.BankContext context = Context(source);
        Bank.Account account = Account();
        context.Attach(account);
        EntityEntry<Bank.Account> entry = context.Entry(account);

        using (context.StateManager.Enter("Probe"))
        {
            Exception[] busy =
            [
                await Assert.ThrowsAsync<InvalidOperationException>(() => entry.GetDatabaseValuesAsync()),
                await Assert.ThrowsAsync<InvalidOperationException>(() => entry.ReloadAsync()),
            ];
            Assert.All(busy, error => Assert.Contains("'Probe'", error.Message, StringComparison.Ordinal));
        }
        context.Hold.Take("AsAsyncEnumerable");
        Exception[] held =
        [
            await Assert.ThrowsAsync<InvalidOperationException>(() => entry.GetDatabaseValuesAsync()),
            await Assert.ThrowsAsync<InvalidOperationException>(() => entry.ReloadAsync()),
        ];
        Assert.All(held, error => Assert.Contains("'AsAsyncEnumerable'", error.Message, StringComparison.Ordinal));
        context.Hold.Release();
        Assert.Equal(0, source.Rented);

        await using (await context.Database.BeginTransactionAsync())
        {
            Assert.NotNull(await entry.GetDatabaseValuesAsync());
            await entry.ReloadAsync();
        }
        Assert.Equal("BEGIN", source.Sent[0][0]);
        Assert.StartsWith("SELECT", source.Sent[0][1], StringComparison.Ordinal);
        Assert.StartsWith("SELECT", Assert.Single(source.Sent[1]), StringComparison.Ordinal);
        Assert.Equal(1, source.Rented);
        Assert.Equal(EntityState.Unchanged, entry.State);

        string untracked = Assert
            .Throws<InvalidOperationException>(() => context.Entry(Account(30)).Property("Balance").CurrentValue)
            .Message;
        Assert.Equal(
            untracked.Replace("Balance", "Id", StringComparison.Ordinal),
            (
                await Assert.ThrowsAsync<InvalidOperationException>(() => context.Entry(Account(30)).GetDatabaseValuesAsync())
            ).Message
        );
        Assert.Equal(
            "Account.Id has no tracked value: the context does not track the entity.",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => context.Entry(Account(30)).ReloadAsync())).Message
        );
    }

    [Fact]
    public async Task Failures_retries_and_cancellation_are_FindAsync_s()
    {
        var retried = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            Row(AccountRow()),
            ScriptStep.Fail(Errors.Transient()),
            Row(AccountRow())
        );
        await using (
            Bank.BankContext context = new(
                new DbContextOptionsBuilder<Bank.BankContext>()
                    .UseProvider(new ScriptedProvider(retried))
                    .EnableRetryOnFailure(1)
                    .UseRetryClock(() => 0.5, (_, _) => Task.CompletedTask)
                    .Options
            )
        )
        {
            Bank.Account account = Account();
            context.Attach(account);
            Assert.NotNull(await context.Entry(account).GetDatabaseValuesAsync());
            await context.Entry(account).ReloadAsync();
            Assert.Equal((4, 50m, 0), (retried.RoundTrips, account.Balance, retried.InUse));
        }

        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Broken()),
            ScriptStep.Fail(Errors.Broken()),
            ScriptStep.Fail(Errors.Server("XX000", null))
        );
        await using Bank.BankContext plain = Context(source);
        Bank.Account tracked = Account();
        plain.Attach(tracked);
        EntityEntry<Bank.Account> entry = plain.Entry(tracked);
        DatabaseConnectionException read = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            entry.GetDatabaseValuesAsync()
        );
        DatabaseConnectionException reload = await Assert.ThrowsAsync<DatabaseConnectionException>(() => entry.ReloadAsync());
        Assert.StartsWith("GetDatabaseValuesAsync of Account failed: ", read.Message, StringComparison.Ordinal);
        Assert.StartsWith("ReloadAsync of Account failed: ", reload.Message, StringComparison.Ordinal);
        Assert.All(new[] { read, reload }, error => Assert.Equal((true, false), (error.IsTransient, error.OutcomeUnknown)));
        await Assert.ThrowsAsync<DatabaseServerException>(() => entry.ReloadAsync());
        Assert.Equal(0, source.InUse);

        using var cancellation = new CancellationTokenSource();
        source.Enqueue(ScriptStep.CancelThen(cancellation, ScriptStep.BlockUntilCancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => entry.ReloadAsync(cancellation.Token));
        Assert.Equal((EntityState.Unchanged, 10m), (entry.State, tracked.Balance));
        Assert.Equal(0, source.InUse);
    }

    private static Bank.Account Account(int id = 7) =>
        new()
        {
            Id = id,
            Owner = "Ada",
            Balance = 10m,
            Version = 3,
        };

    // Id, Balance, BranchId, Note, Owner, Region, Status, Version: the type's properties in model order.
    private static object?[] AccountRow(int? branch = null, int id = 7) => [id, 50m, branch, "n", "Db", "West", 1, 6];

    // Id, ReplacesId, SeeAlsoId, Tag, Title, Version.
    private static object?[] DocumentRow(long version) => [1, null, null, "g", "t", version];

    private static Bank.BankContext Context(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<Bank.BankContext>().UseProvider(new ScriptedProvider(source)).Options);

    private static ScriptStep Row(object?[] values) => ScriptStep.Rows(new StatementResult(1, [values]));

    private static ScriptStep Empty() => ScriptStep.Rows(new StatementResult(0, []));
}
