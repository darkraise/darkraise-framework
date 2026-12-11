using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Saving;

public sealed class BulkExecuteTests
{
    private const string Update = "UPDATE \"Accounts\" AS \"t0\" SET \"Note\" = $1 WHERE \"t0\".\"Status\" = $2";
    private const string Delete = "DELETE FROM \"Accounts\" AS \"t0\" WHERE \"t0\".\"Status\" = $1";
    private const string Secret = "secret-note-51c2";

    private readonly List<TimeSpan> delays = [];
    private readonly CapturingLogger log = new();

    [Fact]
    public async Task Returns_the_row_count()
    {
        var source = new ScriptedSource(Affected(3), Affected(2), Affected(0), Affected(0), Affected(3_000_000_000));
        await using Bank.BankContext context = Context(source);

        Assert.Equal(3, await UpdateAsync(context));
        Assert.Equal(2, await DeleteAsync(context));
        Assert.Equal(0, await UpdateAsync(context));
        Assert.Equal(0, await DeleteAsync(context));

        Assert.Equal(
            [
                [Update],
                [Delete],
                [Update],
                [Delete],
            ],
            source.Sent
        );
        Assert.Equal([(ScalarKind.String, (object?)"x"), (ScalarKind.Int32, 1)], source.Parameters[0]);
        Assert.Equal([(ScalarKind.Int32, (object?)1)], source.Parameters[1]);
        Assert.DoesNotContain(log.Entries, entry => entry.Level >= LogLevel.Warning);

        Assert.Equal(int.MaxValue, await UpdateAsync(context));

        (LogLevel level, string message, _) = Assert.Single(log.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Equal("ExecuteUpdateAsync affected 3000000000 rows, more than int.MaxValue; the result is int.MaxValue.", message);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Arguments()
    {
        var source = new ScriptedSource();
        await using Bank.BankContext context = Context(source);
        await using Bank.BankContext other = Context(new ScriptedSource());
        IQueryable<Bank.Account> foreign = new List<Bank.Account>().AsQueryable();
        IQueryable<Bank.Account> none = null!;

        Assert.Equal("source", (await Assert.ThrowsAsync<ArgumentNullException>(() => none.ExecuteDeleteAsync())).ParamName);
        Assert.Equal(
            "source",
            (
                await Assert.ThrowsAsync<ArgumentNullException>(() =>
                    none.ExecuteUpdateAsync(setters => setters.SetProperty(a => a.Note, "x"))
                )
            ).ParamName
        );
        Assert.Equal(
            "setPropertyCalls",
            (await Assert.ThrowsAsync<ArgumentNullException>(() => context.Accounts.ExecuteUpdateAsync(null!))).ParamName
        );
        Assert.Equal(
            "The source is not a query of a Darkraise.Data context: ExecuteDeleteAsync applies only to a DbSet<T> or a query "
                + "composed from one.",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => foreign.ExecuteDeleteAsync())).Message
        );
        Assert.Equal(
            "The source is not a query of a Darkraise.Data context: ExecuteUpdateAsync applies only to a DbSet<T> or a query "
                + "composed from one.",
            (
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    foreign.ExecuteUpdateAsync(setters => setters.SetProperty(a => a.Note, "x"))
                )
            ).Message
        );

        var thrown = new FormatException("the delegate's own");
        int runs = 0;
        Assert.Same(
            thrown,
            await Assert.ThrowsAsync<FormatException>(() =>
                context.Accounts.ExecuteUpdateAsync(setters =>
                {
                    runs++;
                    setters.SetProperty(a => a.Note, "x");
                    throw thrown;
                })
            )
        );
        Assert.Equal(1, runs);

        QueryCache cache = context.GetQueries();
        int texts = cache.TextsPerShape().Sum();
        string message =
            "The query reads a DbSet<Entry> of another context instance; a query reads only the sets of the "
            + "context that runs it.";
        IQueryable<Bank.Account> mixed = context.Accounts.Where(a =>
            other.Entries.Any(e => e.AccountId == a.Id && e.Amount < 0m)
        );
        Assert.Equal(message, (await Assert.ThrowsAsync<InvalidOperationException>(() => mixed.ExecuteDeleteAsync())).Message);
        Assert.Equal(
            message,
            (
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    mixed.ExecuteUpdateAsync(setters => setters.SetProperty(a => a.Note, "x"))
                )
            ).Message
        );
        Assert.Equal(texts, cache.TextsPerShape().Sum());

        Assert.Equal(0, source.Rented);
        Assert.Equal(0, source.RoundTrips);
    }

    [Fact]
    public async Task Outside_a_transaction()
    {
        DatabaseConnectionException broken = Errors.Broken();
        DatabaseServerException unique = Errors.Server("23505", 0, constraint: "UX_Accounts_Owner");
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            Affected(4),
            ScriptStep.Fail(Errors.Transient()),
            Affected(1),
            ScriptStep.Fail(broken),
            ScriptStep.Fail(unique),
            Affected(1)
        );
        await using Bank.BankContext context = Context(source, retrying: true);

        Assert.Equal(4, await UpdateAsync(context));
        Assert.Equal(1, await DeleteAsync(context));
        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(2, delays.Count);
        Assert.Equal(
            [
                [Update],
                [Update],
                [Delete],
                [Delete],
            ],
            source.Sent
        );
        Assert.Equal(source.Parameters[0], source.Parameters[1]);

        // A break after the send may have applied the statement: the driver's exception, never sent again.
        DatabaseConnectionException lost = await Assert.ThrowsAsync<DatabaseConnectionException>(() => UpdateAsync(context));
        Assert.Same(broken, lost);
        Assert.True(lost.OutcomeUnknown);
        Assert.Equal(5, source.RoundTrips);

        DatabaseException refused = await Assert.ThrowsAnyAsync<DatabaseException>(() => UpdateAsync(context));
        Assert.Same(unique, refused);
        Assert.IsNotType<DbUpdateException>(refused, exactMatch: false);
        Assert.Equal("23505", unique.SqlState);
        Assert.Equal(6, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Equal(2, delays.Count);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Inside_a_user_transaction()
    {
        DatabaseServerException restricted = Errors.Server("23503", 2);
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(0), new StatementResult(4)),
            ScriptStep.Rows(new StatementResult(0), new StatementResult(0), new StatementResult(2)),
            ScriptStep.Fail(restricted, completedStatements: 2),
            ScriptStep.Ok(),
            ScriptStep.Rows(new StatementResult(0), new StatementResult(0), new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using Bank.BankContext context = Context(source);
        var transaction = (ContextTransaction)await context.Database.BeginTransactionAsync();

        Assert.Equal(4, await UpdateAsync(context));
        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1", Update], source.Sent[0]);
        Assert.Equal("darkraise_save_1", transaction.PendingRelease);

        Assert.Equal(2, await DeleteAsync(context));
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2", Delete], source.Sent[1]);
        Assert.Equal("darkraise_save_2", transaction.PendingRelease);

        Assert.Same(restricted, await Assert.ThrowsAsync<DatabaseServerException>(() => DeleteAsync(context)));
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_2", "SAVEPOINT darkraise_save_3", Delete], source.Sent[2]);
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_3"], source.Sent[3]);
        Assert.Null(transaction.FailedCause);

        // The failed statement's savepoint is rolled back to, so the transaction stays usable for the save.
        context.Pairs.Add(
            new Bank.Pair
            {
                Left = 8,
                Right = 9,
                Label = "after",
            }
        );
        Assert.Equal(1, await context.SaveChangesAsync());
        await transaction.CommitAsync();

        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_3", "SAVEPOINT darkraise_save_4"], source.Sent[4].Take(2));
        Assert.StartsWith("INSERT", source.Sent[4][2], StringComparison.Ordinal);
        Assert.Equal(["COMMIT"], source.Sent[5]);
        Assert.Equal(0, source.InUse);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Accepted_statement_blocks_the_replay(bool update)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(0), new StatementResult(1)), ScriptStep.Ok());
        await using Bank.BankContext context = Context(source, retrying: true);
        DatabaseConnectionException cause = Errors.Transient();
        int runs = 0;

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    runs++;
                    await context.Database.BeginTransactionAsync();
                    Assert.Equal(1, await (update ? UpdateAsync(context) : DeleteAsync(context)));
                    throw cause;
                })
        );

        Assert.Contains("create and dispose the context inside the delegate", error.Message, StringComparison.Ordinal);
        Assert.Same(cause, error.InnerException);
        Assert.Equal(1, runs);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Guards()
    {
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        var source = new ScriptedSource();
        await using Bank.BankContext context = Context(source);

        context.Hold.Take("AsAsyncEnumerable");
        InvalidOperationException held = await Assert.ThrowsAsync<InvalidOperationException>(() => UpdateAsync(context));
        Assert.StartsWith("'ExecuteUpdateAsync' needs the context's connection", held.Message, StringComparison.Ordinal);
        held = await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(context));
        Assert.StartsWith("'ExecuteDeleteAsync' needs the context's connection", held.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.Rented);
        context.Hold.Release();

        source.Enqueue(ScriptStep.Block(release.Task, Affected(1), reached));
        Task<int> updating = UpdateAsync(context);
        await reached.Task;
        Exception[] refused =
        [
            await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(context)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => UpdateAsync(context)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync()),
        ];
        Assert.All(refused, error => Assert.Contains("'ExecuteUpdateAsync'", error.Message, StringComparison.Ordinal));
        release.SetResult();
        Assert.Equal(1, await updating);

        release = Signal();
        reached = Signal();
        source.Enqueue(ScriptStep.Block(release.Task, Affected(2), reached));
        Task<int> deleting = DeleteAsync(context);
        await reached.Task;
        InvalidOperationException second = await Assert.ThrowsAsync<InvalidOperationException>(() => UpdateAsync(context));
        Assert.Contains("'ExecuteDeleteAsync'", second.Message, StringComparison.Ordinal);
        release.SetResult();
        Assert.Equal(2, await deleting);
        Assert.Equal(2, source.RoundTrips);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UpdateAsync(context, cancellationToken: cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DeleteAsync(context, cancelled.Token));
        Assert.Equal(2, source.RoundTrips);

        using var during = new CancellationTokenSource();
        source.Enqueue(ScriptStep.CancelThen(during, ScriptStep.BlockUntilCancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DeleteAsync(context, during.Token));
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Logging()
    {
        foreach (bool sensitive in new[] { false, true })
        {
            log.Entries.Clear();
            var source = new ScriptedSource(Affected(1), Affected(1));
            await using Bank.BankContext context = Context(source, sensitive: sensitive);

            await UpdateAsync(context, Secret);
            await DeleteAsync(context);

            string[] lines = [.. Lines(LogLevel.Information)];
            Assert.Equal(2, lines.Length);
            Assert.All(lines, line => Assert.StartsWith("Executed (", line, StringComparison.Ordinal));
            Assert.Contains(Update, lines[0], StringComparison.Ordinal);
            Assert.Contains(Delete, lines[1], StringComparison.Ordinal);
            if (sensitive)
            {
                Assert.EndsWith($"[Parameters: $1='{Secret}', $2=1]", lines[0], StringComparison.Ordinal);
                Assert.EndsWith("[Parameters: $1=1]", lines[1], StringComparison.Ordinal);
            }
            else
            {
                Assert.EndsWith("[Parameters: ?, ?]", lines[0], StringComparison.Ordinal);
                Assert.EndsWith("[Parameters: ?]", lines[1], StringComparison.Ordinal);
                Assert.DoesNotContain(log.Entries, entry => entry.Message.Contains(Secret, StringComparison.Ordinal));
            }
            Assert.DoesNotContain(log.Entries, entry => entry.Level >= LogLevel.Warning);
        }
    }

    [Fact]
    public async Task Paging_warning_is_logged_once()
    {
        var source = new ScriptedSource(Affected(1), Affected(1), Affected(1));
        await using Bank.BankContext context = Context(source);
        int skip = 1;
        int take = 2;
        IQueryable<Bank.Account> page = context.Accounts.Where(a => a.Owner != "paging").Skip(skip).Take(take);

        await page.ExecuteDeleteAsync();
        string warning = Assert.Single(Lines(LogLevel.Warning));
        Assert.Contains("Skip", warning, StringComparison.Ordinal);
        await page.ExecuteDeleteAsync();
        await using (Bank.BankContext again = Context(source))
            await again.Accounts.Where(a => a.Owner != "paging").Skip(skip).Take(take).ExecuteDeleteAsync();

        Assert.Equal([warning], Lines(LogLevel.Warning));
        Assert.Equal(3, source.RoundTrips);
    }

    [Fact]
    public async Task The_tracker_is_untouched()
    {
        var source = new ScriptedSource(Affected(5), Affected(5));
        await using Bank.BankContext context = Context(source);
        var account = new Bank.Account
        {
            Id = 7,
            Owner = "Ada",
            Balance = 10m,
            Status = Bank.AccountStatus.Frozen,
            Version = 3,
        };
        context.Attach(account);
        EntityEntry<Bank.Account> entry = context.Entry(account);
        decimal rate = 2m;

        Assert.Equal(
            5,
            await context.Accounts.ExecuteUpdateAsync(setters =>
                setters.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Version, a => a.Version + 1)
            )
        );
        Assert.Equal(5, await context.Accounts.ExecuteDeleteAsync());

        Assert.Equal((10m, 3), (account.Balance, account.Version));
        Assert.Equal((10m, 3), (entry.OriginalValues["Balance"], entry.OriginalValues["Version"]));
        Assert.Equal(EntityState.Unchanged, entry.State);
        Assert.Same(account, await context.Accounts.FindAsync(7));
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"t0\" SET \"Balance\" = \"t0\".\"Balance\" * $1, " + "\"Version\" = \"t0\".\"Version\" + $2",
            Assert.Single(source.Sent[0])
        );
        Assert.Equal("DELETE FROM \"Accounts\" AS \"t0\"", Assert.Single(source.Sent[1]));
        Assert.DoesNotContain(source.Sent, trip => trip.Any(text => text.StartsWith("SELECT", StringComparison.Ordinal)));
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(2, source.RoundTrips);
    }

    private Bank.BankContext Context(ScriptedSource source, bool retrying = false, bool sensitive = false)
    {
        DbContextOptionsBuilder<Bank.BankContext> builder = new DbContextOptionsBuilder<Bank.BankContext>()
            .UseProvider(new ScriptedProvider(source))
            .UseLogger(log)
            .EnableSensitiveDataLogging(sensitive);
        if (retrying)
        {
            builder
                .EnableRetryOnFailure(3)
                .UseRetryClock(
                    () => 0.5,
                    (delay, _) =>
                    {
                        delays.Add(delay);
                        return Task.CompletedTask;
                    }
                );
        }
        return new Bank.BankContext(builder.Options);
    }

    private static Task<int> UpdateAsync(
        Bank.BankContext context,
        string note = "x",
        CancellationToken cancellationToken = default
    )
    {
        Bank.AccountStatus status = Bank.AccountStatus.Frozen;
        return context
            .Accounts.Where(a => a.Status == status)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.Note, note), cancellationToken);
    }

    private static Task<int> DeleteAsync(Bank.BankContext context, CancellationToken cancellationToken = default)
    {
        Bank.AccountStatus status = Bank.AccountStatus.Frozen;
        return context.Accounts.Where(a => a.Status == status).ExecuteDeleteAsync(cancellationToken);
    }

    private IEnumerable<string> Lines(LogLevel level) =>
        log.Entries.Where(entry => entry.Level == level).Select(entry => entry.Message);

    private static ScriptStep Affected(long count) => ScriptStep.Rows(new StatementResult(count));

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class CapturingLogger : ISimpleLogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (Entries)
                Entries.Add((level, message, exception));
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
    }
}
