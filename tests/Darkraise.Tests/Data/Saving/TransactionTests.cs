using System.Data;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class TransactionTests
{
    private static StatementResult Stamped() =>
        new(
            1,
            [
                [1L],
            ]
        );

    // A save inside a user transaction sends its SAVEPOINT, and the last save's pending RELEASE, ahead of its statements.
    private static StatementResult Done() => new(0);

    private static bool Ends(string statement) => statement is "COMMIT" or "ROLLBACK";

    [Fact]
    public async Task Saves_join_the_user_transaction()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(), Stamped(), Stamped()),
            ScriptStep.Rows(Done(), Done(), Stamped(), Stamped()),
            ScriptStep.Ok()
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        context.Stamp.AddRange(new Stamp { Id = 1 }, new Stamp { Id = 2 });
        Assert.Equal(2, await context.SaveChangesAsync());
        context.Stamp.AddRange(new Stamp { Id = 3 }, new Stamp { Id = 4 });
        Assert.Equal(2, await context.SaveChangesAsync());

        Assert.Equal(1, source.Rented);
        Assert.Single(source.Sent.SelectMany(trip => trip), statement => statement.StartsWith("BEGIN", StringComparison.Ordinal));
        Assert.StartsWith("BEGIN", source.Sent[0][0], StringComparison.Ordinal);
        Assert.DoesNotContain(source.Sent.SelectMany(trip => trip), Ends);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        await transaction.CommitAsync();

        Assert.Equal(["COMMIT"], source.Sent[^1]);
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, source.InUse);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rollback_and_dispose(bool dispose)
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        context.Stamp.Add(new Stamp { Id = 1 });
        await context.SaveChangesAsync();

        if (dispose)
            await transaction.DisposeAsync();
        else
            await transaction.RollbackAsync();

        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Second_begin_throws()
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Database.BeginTransactionAsync());
        Assert.Equal(1, source.Rented);
    }

    [Fact]
    public async Task Unsupported_level_returns_the_connection()
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));

        await Assert.ThrowsAsync<NotSupportedException>(() => context.Database.BeginTransactionAsync(IsolationLevel.Chaos));

        Assert.Equal(1, source.Rented);
        Assert.Equal(0, source.InUse);
        Assert.Null(context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task Failed_commit_ends_the_transaction()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Fail(broken));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        context.Stamp.Add(new Stamp { Id = 1 });
        await context.SaveChangesAsync();

        DatabaseConnectionException thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            transaction.CommitAsync()
        );

        Assert.Same(broken, thrown);
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, source.InUse);
        await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.RollbackAsync());
        int sent = source.RoundTrips;
        await transaction.DisposeAsync();
        Assert.Equal(sent, source.RoundTrips);
    }

    [Fact]
    public async Task Broken_connection_in_user_transaction()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Broken()));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        context.Stamp.AddRange(new Stamp { Id = 1 }, new Stamp { Id = 2 });

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
    }
}
