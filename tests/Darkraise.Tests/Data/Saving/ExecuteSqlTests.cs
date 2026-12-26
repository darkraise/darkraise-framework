using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class ExecuteSqlTests
{
    private readonly List<TimeSpan> delays = [];
    private readonly CapturingLogger log = new();

    private SavingContext Context(ScriptedSource source, bool retrying = false)
    {
        DbContextOptionsBuilder<SavingContext> builder = new DbContextOptionsBuilder<SavingContext>()
            .UseProvider(new ScriptedProvider(source))
            .UseLogger(log);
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
        return new SavingContext(builder.Options);
    }

    private static ScriptStep Affected(long count) => ScriptStep.Rows(new StatementResult(count));

    [Fact]
    public async Task Returns_rows_affected()
    {
        var source = new ScriptedSource(Affected(3));
        await using SavingContext context = Context(source);
        int id = 5;

        int affected = await context.Database.ExecuteSqlAsync(
            $"UPDATE \"Stamp\" SET \"Label\" = 'x' WHERE \"Id\" = {id}",
            TestContext.Current.CancellationToken
        );

        Assert.Equal(3, affected);
        Assert.Equal(
            [
                ["UPDATE \"Stamp\" SET \"Label\" = 'x' WHERE \"Id\" = $1"],
            ],
            source.Sent
        );
        Assert.Equal([(ScalarKind.Int32, (object?)5)], Assert.Single(source.Parameters));
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Transient_retried_unknown_not()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), Affected(1), ScriptStep.Fail(broken), Affected(1));
        await using SavingContext context = Context(source, retrying: true);

        Assert.Equal(
            1,
            await context.Database.ExecuteSqlRawAsync(
                "DELETE FROM \"Stamp\" WHERE \"Id\" = {0}",
                [1],
                TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(2, source.RoundTrips);
        Assert.Single(delays);

        // A break after the send may have applied the statement: the driver's exception, never sent again.
        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            context.Database.ExecuteSqlRawAsync(
                "DELETE FROM \"Stamp\" WHERE \"Id\" = {0}",
                [2],
                TestContext.Current.CancellationToken
            )
        );
        Assert.Same(broken, error);
        Assert.True(error.OutcomeUnknown);
        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Single(delays);
        Assert.Equal(0, source.InUse);
    }

    // The fake's flags are the driver's; what the driver makes of the mark is its own tests'.
    [Fact]
    public async Task A_raw_call_is_marked_outside_a_transaction()
    {
        // A failure stands for the queries' answers: the mark is made before the text is sent.
        ScriptStep refused = ScriptStep.Fail(Errors.Server("42501", null));
        var source = new ScriptedSource(Affected(0), Affected(0), refused, Affected(0), Affected(0), refused);
        await using SavingContext context = Context(source);
        CancellationToken cancellation = TestContext.Current.CancellationToken;

        await context.Database.ExecuteSqlRawAsync("CALL p({0})", [1], cancellation);
        await context.Database.ExecuteSqlRawAsync("CALL p(2)", cancellation);
        await Assert.ThrowsAsync<DatabaseServerException>(() =>
            context.Database.SqlQuery<int>($"CALL p({3})").ToListAsync(cancellation)
        );
        Assert.Equal(["CALL p($1)", "CALL p(2)", "CALL p($1)"], source.Unseen);

        await context.Database.ExecuteSqlRawAsync("DELETE FROM \"Stamp\" WHERE \"Id\" = {0}", [1], cancellation);
        await context.Database.ExecuteSqlRawAsync("DELETE FROM \"Stamp\"", cancellation);
        await Assert.ThrowsAsync<DatabaseServerException>(() =>
            context.Database.SqlQuery<int>($"SELECT 1 AS \"Value\"").ToListAsync(cancellation)
        );
        Assert.Equal(3, source.Unseen.Count);

        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation);
        source.Enqueue(ScriptStep.Ok(), Affected(0), ScriptStep.Ok());
        await context.Database.ExecuteSqlRawAsync("CALL p({0})", [1], cancellation);
        await context.Database.ExecuteSqlRawAsync("CALL p(2)", cancellation);
        await transaction.CommitAsync(cancellation);
        Assert.Equal(3, source.Unseen.Count);
    }

    [Fact]
    public async Task User_transaction_savepoint()
    {
        DatabaseServerException missing = Errors.Server("42P01", 1);
        var source = new ScriptedSource(
            ScriptStep.Fail(missing, completedStatements: 1),
            ScriptStep.Ok(),
            ScriptStep.Rows(
                new StatementResult(0),
                new StatementResult(0),
                new StatementResult(
                    1,
                    [
                        [1L],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using SavingContext context = Context(source);
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);

        Assert.Same(
            missing,
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                context.Database.ExecuteSqlAsync(
                    $"UPDATE \"Missing\" SET \"Label\" = {"x"}",
                    TestContext.Current.CancellationToken
                )
            )
        );
        context.Stamp.Add(new Stamp { Id = 1 });
        Assert.Equal(1, await context.SaveChangesAsync(TestContext.Current.CancellationToken));
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1", "UPDATE \"Missing\" SET \"Label\" = $1"], source.Sent[0]);
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_1"], source.Sent[1]);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2"], source.Sent[2].Take(2));
        Assert.StartsWith("INSERT", source.Sent[2][2], StringComparison.Ordinal);
        Assert.Equal(["COMMIT"], source.Sent[3]);
    }

    [Fact]
    public async Task Holeless_runs_as_script()
    {
        const string Script = "UPDATE \"Stamp\" SET \"Label\" = 'a'; UPDATE \"Note\" SET \"Text\" = '{{b}}'";
        const string Sent = "UPDATE \"Stamp\" SET \"Label\" = 'a'; UPDATE \"Note\" SET \"Text\" = '{b}'";
        var source = new ScriptedSource(Affected(5), Affected(2), Affected(2), ScriptStep.Ok());
        await using SavingContext context = Context(source);

        Assert.Equal(5, await context.Database.ExecuteSqlRawAsync(Script, TestContext.Current.CancellationToken));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, await context.Database.ExecuteSqlRawAsync(Script, TestContext.Current.CancellationToken));
        Assert.Equal(2, await context.Database.ExecuteSqlRawAsync(Script, TestContext.Current.CancellationToken));
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        // A script is one simple Query: no parameter is bound, and inside a transaction the release the last text left
        // pending and the savepoint lead it.
        Assert.Equal([Sent], source.Sent[0]);
        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1;\n" + Sent], source.Sent[1]);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1;\nSAVEPOINT darkraise_save_2;\n" + Sent], source.Sent[2]);
        Assert.Equal(["COMMIT"], source.Sent[3]);
        Assert.Empty(source.Parameters);
    }

    [Fact]
    public async Task Holeless_failure_rolls_back_to_savepoint()
    {
        DatabaseServerException missing = Errors.Server("42P01", null);
        var source = new ScriptedSource(
            ScriptStep.Fail(missing, completedStatements: 1),
            ScriptStep.Ok(),
            ScriptStep.Rows(
                new StatementResult(0),
                new StatementResult(0),
                new StatementResult(
                    1,
                    [
                        [1L],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using SavingContext context = Context(source);
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);

        Assert.Same(
            missing,
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                context.Database.ExecuteSqlRawAsync(
                    "UPDATE \"Missing\" SET \"Label\" = 'x'",
                    TestContext.Current.CancellationToken
                )
            )
        );
        // The script's own savepoint is rolled back to, so the transaction stays usable for the save.
        context.Stamp.Add(new Stamp { Id = 1 });
        Assert.Equal(1, await context.SaveChangesAsync(TestContext.Current.CancellationToken));
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1;\nUPDATE \"Missing\" SET \"Label\" = 'x'"], source.Sent[0]);
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_1"], source.Sent[1]);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2"], source.Sent[2].Take(2));
        Assert.Equal(["COMMIT"], source.Sent[3]);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Token_overload_binds_token()
    {
        var source = new ScriptedSource();
        await using SavingContext context = Context(source);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Bound to params object?[], the token would be an argument no hole uses (an ArgumentException).
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            context.Database.ExecuteSqlRawAsync("UPDATE \"Stamp\" SET \"Label\" = 'a'", cancelled.Token)
        );

        Assert.Equal(0, source.RoundTrips);
        Assert.Empty(source.Parameters);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Saturates()
    {
        var source = new ScriptedSource(Affected(3_000_000_000));
        await using SavingContext context = Context(source);

        Assert.Equal(
            int.MaxValue,
            await context.Database.ExecuteSqlRawAsync(
                "UPDATE \"Stamp\" SET \"Label\" = 'a'",
                TestContext.Current.CancellationToken
            )
        );

        (LogLevel level, string message, _) = Assert.Single(log.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Equal("ExecuteSqlAsync affected 3000000000 rows, more than int.MaxValue; the result is int.MaxValue.", message);
    }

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
