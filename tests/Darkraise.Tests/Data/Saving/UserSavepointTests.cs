using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class UserSavepointTests
{
    private const string NotHeld = "The transaction holds no savepoint with that name.";
    private const string Ended = "The transaction has already been committed, rolled back or disposed.";

    private static readonly string[] Create = ["SAVEPOINT \"a\""];
    private static readonly string[] RollbackTo = ["ROLLBACK TO SAVEPOINT \"a\""];
    private static readonly string[] Release = ["RELEASE SAVEPOINT \"a\""];

    [Fact]
    public async Task Bookkeeping_table()
    {
        await using Run run = await Run.StartAsync(Oks(8), Saved(), ScriptStep.Ok());
        ContextTransaction transaction = run.Transaction;
        Assert.True(transaction.SupportsSavepoints);

        await transaction.CreateSavepointAsync("a");
        Assert.Equal(["BEGIN", .. Create], run.Source.Sent[0]);
        await transaction.RollbackToSavepointAsync("a");
        Assert.Equal(RollbackTo, run.Source.Sent[1]);
        Assert.Equal(["a"], transaction.Savepoints);
        await transaction.RollbackToSavepointAsync("a");
        Assert.Equal(RollbackTo, run.Source.Sent[2]);
        await transaction.ReleaseSavepointAsync("a");
        Assert.Equal(Release, run.Source.Sent[3]);
        Assert.Empty(transaction.Savepoints);
        await NotHeldAsync(run, "a");

        foreach (string name in new[] { "a", "b", "c" })
            await transaction.CreateSavepointAsync(name);
        await transaction.RollbackToSavepointAsync("a");
        Assert.Equal(RollbackTo, run.Source.Sent[7]);
        Assert.Equal(["a"], transaction.Savepoints);
        await NotHeldAsync(run, "b");
        await NotHeldAsync(run, "c");
        await NotHeldAsync(run, "never");
        Assert.Equal(8, run.Source.RoundTrips);

        run.Context.Stamp.Add(new Stamp { Id = 1 });
        Assert.Equal(1, await run.Context.SaveChangesAsync());
        Assert.Equal("SAVEPOINT darkraise_save_1", run.Source.Sent[8][0]);
        await transaction.CommitAsync();
        Assert.Equal(["COMMIT"], run.Source.Sent[9]);

        await using Run fresh = await Run.StartAsync(Oks(4));
        foreach (string name in new[] { "a", "b", "c" })
            await fresh.Transaction.CreateSavepointAsync(name);
        await fresh.Transaction.ReleaseSavepointAsync("b");
        Assert.Equal(["RELEASE SAVEPOINT \"b\""], fresh.Source.Sent[3]);
        Assert.Equal(["a"], fresh.Transaction.Savepoints);
        await NotHeldAsync(fresh, "b");
        await NotHeldAsync(fresh, "c");
    }

    [Fact]
    public async Task Names()
    {
        await using Run run = await Run.StartAsync(Oks(2));
        ContextTransaction transaction = run.Transaction;
        foreach (Func<string, Task> call in Calls(transaction))
        {
            await NothingSentAsync<ArgumentNullException>(run, () => call(null!));
            await RefusedNameAsync(run, call, "", "A savepoint name cannot be empty.");
            await RefusedNameAsync(run, call, "a\0b", "A savepoint name cannot hold a NUL character.");
            await RefusedNameAsync(run, call, "darkraise_save_\0", "A savepoint name cannot hold a NUL character.");
            await RefusedNameAsync(run, call, "darkraise_save_x", "Savepoint names beginning 'darkraise_save_' are reserved.");
            await RefusedNameAsync(
                run,
                call,
                "darkraise_save_" + new string('x', 60),
                "Savepoint names beginning 'darkraise_save_' are reserved."
            );
            const string TooLong = "A savepoint name is at most 63 UTF-8 bytes on this provider.";
            await RefusedNameAsync(run, call, new string('x', 64), TooLong);
            await RefusedNameAsync(run, call, new string('€', 22), TooLong);
        }
        Assert.Equal(0, run.Source.RoundTrips);

        string longest = new('x', 63);
        await transaction.CreateSavepointAsync(longest);
        Assert.Equal(["BEGIN", $"SAVEPOINT \"{longest}\""], run.Source.Sent[0]);
        await transaction.CreateSavepointAsync("a b\"c");
        Assert.Equal(["SAVEPOINT \"a b\"\"c\""], run.Source.Sent[1]);
        Assert.Equal([longest, "a b\"c"], transaction.Savepoints);

        await using Run twice = await Run.StartAsync(Oks(5));
        await twice.Transaction.CreateSavepointAsync("a");
        await twice.Transaction.CreateSavepointAsync("a");
        await twice.Transaction.RollbackToSavepointAsync("a");
        Assert.Equal(["a", "a"], twice.Transaction.Savepoints);
        await twice.Transaction.ReleaseSavepointAsync("a");
        Assert.Equal(["a"], twice.Transaction.Savepoints);
        await twice.Transaction.ReleaseSavepointAsync("a");
        Assert.Empty(twice.Transaction.Savepoints);
        Assert.Equal(5, twice.Source.RoundTrips);
        await NotHeldAsync(twice, "a");
    }

    [Fact]
    public async Task Pending_release()
    {
        await using Run run = await Run.StartAsync(
            Saved(),
            ScriptStep.Ok(),
            Saved(),
            ScriptStep.Ok(),
            Saved(),
            ScriptStep.Ok(),
            Saved(),
            ScriptStep.Ok()
        );
        ContextTransaction transaction = run.Transaction;

        await run.SaveAsync(1);
        Assert.Equal("darkraise_save_1", transaction.PendingRelease);
        await transaction.CreateSavepointAsync("a");
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", .. Create], run.Source.Sent[1]);
        Assert.Equal(2, run.Source.RoundTrips);
        Assert.Null(transaction.PendingRelease);

        await run.SaveAsync(2);
        Assert.Equal("darkraise_save_2", transaction.PendingRelease);
        await transaction.RollbackToSavepointAsync("a");
        Assert.Equal(RollbackTo, run.Source.Sent[3]);
        Assert.Null(transaction.PendingRelease);
        await run.SaveAsync(3);
        Assert.Equal(2, run.Source.Sent[4].Count);
        Assert.Equal("SAVEPOINT darkraise_save_3", run.Source.Sent[4][0]);

        await transaction.ReleaseSavepointAsync("a");
        Assert.Equal(Release, run.Source.Sent[5]);
        Assert.Null(transaction.PendingRelease);
        await run.SaveAsync(4);
        Assert.Equal(2, run.Source.Sent[6].Count);
        Assert.Equal("SAVEPOINT darkraise_save_4", run.Source.Sent[6][0]);

        await transaction.CommitAsync();
        Assert.Equal(["COMMIT"], run.Source.Sent[7]);
        Assert.DoesNotContain(
            run.Source.Sent.SelectMany(trip => trip),
            text => text is "RELEASE SAVEPOINT darkraise_save_2" or "RELEASE SAVEPOINT darkraise_save_3"
        );
    }

    [Theory]
    [InlineData("commit")]
    [InlineData("rollback")]
    [InlineData("dispose")]
    public async Task Guards_of_an_ended_transaction(string end)
    {
        await using Run run = await Run.StartAsync(Oks(2));
        await run.Transaction.CreateSavepointAsync("a");
        await (
            end switch
            {
                "commit" => run.Transaction.CommitAsync(),
                "rollback" => run.Transaction.RollbackAsync(),
                _ => run.Transaction.DisposeAsync().AsTask(),
            }
        );
        Assert.Equal(end == "commit" ? ["COMMIT"] : ["ROLLBACK"], run.Source.Sent[1]);

        foreach (Func<string, Task> call in Calls(run.Transaction))
        {
            InvalidOperationException refused = await NothingSentAsync<InvalidOperationException>(run, () => call("a"));
            Assert.Equal(Ended, refused.Message);
        }
        Assert.Equal(["a"], run.Transaction.Savepoints);
    }

    [Fact]
    public async Task Guards()
    {
        await using Run run = await Run.StartAsync(ScriptStep.Ok(), Aborted(), Aborted(), ScriptStep.Ok());
        ContextTransaction transaction = run.Transaction;
        await transaction.CreateSavepointAsync("a");

        run.Context.Hold.Take("AsAsyncEnumerable");
        foreach (Func<string, Task> call in Calls(transaction))
        {
            InvalidOperationException held = await NothingSentAsync<InvalidOperationException>(run, () => call("a"));
            Assert.Contains("'AsAsyncEnumerable'", held.Message, StringComparison.Ordinal);
        }
        run.Context.Hold.Release();

        using (run.Context.StateManager.Enter("Probe"))
        {
            foreach (Func<string, Task> call in Calls(transaction))
            {
                InvalidOperationException busy = await NothingSentAsync<InvalidOperationException>(run, () => call("a"));
                Assert.Contains("'Probe'", busy.Message, StringComparison.Ordinal);
            }
        }

        await run.FailSaveAsync(1);
        Assert.NotNull(transaction.FailedCause);
        InvalidOperationException marked = Assert.Throws<InvalidOperationException>(transaction.ThrowIfFailed);
        foreach (Func<string, Task> call in new Func<string, Task>[] { Calls(transaction)[0], Calls(transaction)[2] })
        {
            foreach (string name in new[] { "a", "b" })
            {
                InvalidOperationException failed = await NothingSentAsync<InvalidOperationException>(run, () => call(name));
                Assert.Equal(marked.Message, failed.Message);
                Assert.Same(transaction.FailedCause, failed.InnerException);
            }
        }
        Assert.Equal(["a"], transaction.Savepoints);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task Recovery()
    {
        await using Run run = await Run.StartAsync(
            ScriptStep.Ok(),
            Aborted(),
            Aborted(),
            ScriptStep.Ok(),
            Saved(),
            ScriptStep.Ok()
        );
        ContextTransaction transaction = run.Transaction;
        await transaction.CreateSavepointAsync("a");
        await run.FailSaveAsync(1);
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_1"], run.Source.Sent[2]);
        Assert.NotNull(transaction.FailedCause);
        Assert.NotNull(transaction.FailedRollback);

        await transaction.RollbackToSavepointAsync("a");
        Assert.Equal(RollbackTo, run.Source.Sent[3]);
        Assert.Null(transaction.FailedCause);
        Assert.Null(transaction.FailedRollback);
        Assert.Equal(["a"], transaction.Savepoints);
        Assert.Equal(1, await run.Context.SaveChangesAsync());
        Assert.Equal("SAVEPOINT darkraise_save_2", run.Source.Sent[4][0]);
        await transaction.CommitAsync();
        Assert.Equal(["COMMIT"], run.Source.Sent[5]);

        DatabaseServerException refusedRollback = Errors.Server("XX000", 0);
        await using Run failing = await Run.StartAsync(
            ScriptStep.Ok(),
            Aborted(),
            Aborted(),
            ScriptStep.Fail(refusedRollback),
            ScriptStep.Ok(),
            ScriptStep.Ok()
        );
        await failing.Transaction.CreateSavepointAsync("a");
        await failing.FailSaveAsync(1);
        Exception? cause = failing.Transaction.FailedCause;
        Assert.Same(
            refusedRollback,
            await Assert.ThrowsAsync<DatabaseServerException>(() => failing.Transaction.RollbackToSavepointAsync("a"))
        );
        Assert.Equal(RollbackTo, failing.Source.Sent[3]);
        Assert.Same(cause, failing.Transaction.FailedCause);
        Assert.NotNull(cause);
        Assert.Equal(["a"], failing.Transaction.Savepoints);
        await failing.Transaction.RollbackToSavepointAsync("a");
        Assert.Equal(RollbackTo, failing.Source.Sent[4]);
        Assert.Null(failing.Transaction.FailedCause);
        await failing.Transaction.RollbackAsync();

        DatabaseServerException aborted = Errors.Server("25P02", 0);
        await using Run releasing = await Run.StartAsync(
            ScriptStep.Ok(),
            ScriptStep.Fail(aborted),
            ScriptStep.Ok(),
            ScriptStep.Ok()
        );
        await releasing.Transaction.CreateSavepointAsync("a");
        Assert.Same(
            aborted,
            await Assert.ThrowsAsync<DatabaseServerException>(() => releasing.Transaction.ReleaseSavepointAsync("a"))
        );
        Assert.Equal(Release, releasing.Source.Sent[1]);
        Assert.Equal(["a"], releasing.Transaction.Savepoints);
        Assert.Null(releasing.Transaction.FailedCause);
        await releasing.Transaction.RollbackToSavepointAsync("a");
        Assert.Equal(RollbackTo, releasing.Source.Sent[2]);
    }

    [Fact]
    public async Task Answers_not_read()
    {
        await using Run lost = await Run.StartAsync(Oks(2), Saved(), ScriptStep.Throw(Errors.Broken()));
        await lost.Transaction.CreateSavepointAsync("a");
        await lost.Transaction.CreateSavepointAsync("b");
        await lost.SaveAsync(1);
        Assert.Equal("darkraise_save_1", lost.Transaction.PendingRelease);
        await Assert.ThrowsAsync<DatabaseConnectionException>(() => lost.Transaction.RollbackToSavepointAsync("a"));
        Assert.Equal(RollbackTo, lost.Source.Sent[3]);
        Assert.Equal(["a"], lost.Transaction.Savepoints);
        Assert.Null(lost.Transaction.PendingRelease);
        await NotHeldAsync(lost, "b");

        await using Run released = await Run.StartAsync(Oks(2), ScriptStep.Throw(Errors.Broken()));
        await released.Transaction.CreateSavepointAsync("a");
        await released.Transaction.CreateSavepointAsync("b");
        await Assert.ThrowsAsync<DatabaseConnectionException>(() => released.Transaction.ReleaseSavepointAsync("a"));
        Assert.Equal(Release, released.Source.Sent[2]);
        Assert.Empty(released.Transaction.Savepoints);
        await NotHeldAsync(released, "a");
        await NotHeldAsync(released, "b");

        using var cancellation = new CancellationTokenSource();
        await using Run cancelled = await Run.StartAsync(
            Oks(2),
            ScriptStep.CancelThen(cancellation, ScriptStep.Throw(new OperationCanceledException(cancellation.Token)))
        );
        await cancelled.Transaction.CreateSavepointAsync("a");
        await cancelled.Transaction.CreateSavepointAsync("b");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelled.Transaction.RollbackToSavepointAsync("a", cancellation.Token)
        );
        Assert.Equal(RollbackTo, cancelled.Source.Sent[2]);
        Assert.Equal(["a"], cancelled.Transaction.Savepoints);
        // The token is cancelled before the write now: nothing is sent and nothing forgotten.
        await NothingSentAsync<OperationCanceledException>(
            cancelled,
            () => cancelled.Transaction.ReleaseSavepointAsync("a", cancellation.Token)
        );

        await using Run answered = await Run.StartAsync(
            Oks(2),
            Saved(),
            ScriptStep.Fail(Errors.Server("XX000", 0)),
            ScriptStep.Fail(Errors.Server("XX000", 0)),
            ScriptStep.Fail(Errors.Server("XX000", 0)),
            ScriptStep.Ok()
        );
        await answered.Transaction.CreateSavepointAsync("a");
        await answered.Transaction.CreateSavepointAsync("b");
        await answered.SaveAsync(1);
        await Assert.ThrowsAsync<DatabaseServerException>(() => answered.Transaction.RollbackToSavepointAsync("a"));
        await Assert.ThrowsAsync<DatabaseServerException>(() => answered.Transaction.ReleaseSavepointAsync("a"));
        Assert.Equal(5, answered.Source.RoundTrips);
        Assert.Equal(["a", "b"], answered.Transaction.Savepoints);
        Assert.Equal("darkraise_save_1", answered.Transaction.PendingRelease);
        // The create's round trip carries the pending release, and the server's error holds no new name.
        await Assert.ThrowsAsync<DatabaseServerException>(() => answered.Transaction.CreateSavepointAsync("c"));
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT \"c\""], answered.Source.Sent[5]);
        Assert.Equal(["a", "b"], answered.Transaction.Savepoints);

        using var early = new CancellationTokenSource();
        using var late = new CancellationTokenSource();
        await using Run creating = await Run.StartAsync(
            ScriptStep.CancelThen(late, ScriptStep.Throw(new OperationCanceledException(late.Token)))
        );
        await early.CancelAsync();
        await NothingSentAsync<OperationCanceledException>(
            creating,
            () => creating.Transaction.CreateSavepointAsync("a", early.Token)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => creating.Transaction.CreateSavepointAsync("a", late.Token));
        Assert.Equal(["BEGIN", .. Create], creating.Source.Sent[0]);
        Assert.Empty(creating.Transaction.Savepoints);
    }

    private static ScriptStep[] Oks(int count) => [.. Enumerable.Range(0, count).Select(_ => ScriptStep.Ok())];

    // A save's own savepoint and its insert, the insert reading the stamp's version back.
    private static ScriptStep Saved() =>
        ScriptStep.Rows(
            new StatementResult(0),
            new StatementResult(
                1,
                [
                    [1L],
                ]
            )
        );

    // What an aborted transaction answers every command with.
    private static ScriptStep Aborted() => ScriptStep.Fail(Errors.Server("25P02", 0));

    // Create, rollback to, release: in that order.
    private static Func<string, Task>[] Calls(ContextTransaction transaction) =>
        [
            name => transaction.CreateSavepointAsync(name),
            name => transaction.RollbackToSavepointAsync(name),
            name => transaction.ReleaseSavepointAsync(name),
        ];

    private static async Task<TException> NothingSentAsync<TException>(Run run, Func<Task> call)
        where TException : Exception
    {
        int trips = run.Source.RoundTrips;
        string[] held = [.. run.Transaction.Savepoints];
        string? pending = run.Transaction.PendingRelease;
        TException error = await Assert.ThrowsAnyAsync<TException>(call);
        Assert.Equal(trips, run.Source.RoundTrips);
        Assert.Equal(held, run.Transaction.Savepoints);
        Assert.Equal(pending, run.Transaction.PendingRelease);
        return error;
    }

    private static async Task RefusedNameAsync(Run run, Func<string, Task> call, string name, string message)
    {
        ArgumentException refused = await NothingSentAsync<ArgumentException>(run, () => call(name));
        Assert.StartsWith(message, refused.Message, StringComparison.Ordinal);
        Assert.Equal("name", refused.ParamName);
        if (name.Length > 0)
            Assert.DoesNotContain(name, refused.Message, StringComparison.Ordinal);
    }

    private static async Task NotHeldAsync(Run run, string name)
    {
        foreach (Func<string, Task> call in Calls(run.Transaction).Skip(1))
        {
            InvalidOperationException refused = await NothingSentAsync<InvalidOperationException>(run, () => call(name));
            Assert.Equal(NotHeld, refused.Message);
        }
    }

    private sealed class Run(ScriptedSource source, SavingContext context, ContextTransaction transaction) : IAsyncDisposable
    {
        public ScriptedSource Source => source;

        public SavingContext Context => context;

        public ContextTransaction Transaction => transaction;

        public static async Task<Run> StartAsync(params object[] steps)
        {
            var source = new ScriptedSource([.. steps.SelectMany(step => step as IEnumerable<ScriptStep> ?? [(ScriptStep)step])]);
            var context = new SavingContext(Scripted.Options<SavingContext>(source));
            return new Run(source, context, (ContextTransaction)await context.Database.BeginTransactionAsync());
        }

        public async Task SaveAsync(int id)
        {
            context.Stamp.Add(new Stamp { Id = id });
            Assert.Equal(1, await context.SaveChangesAsync());
        }

        // A save into an aborted transaction: its savepoint fails, and so does the clean-up rollback to it.
        public async Task FailSaveAsync(int id)
        {
            context.Stamp.Add(new Stamp { Id = id });
            await Assert.ThrowsAnyAsync<Exception>(() => context.SaveChangesAsync());
        }

        public ValueTask DisposeAsync() => context.DisposeAsync();
    }
}
