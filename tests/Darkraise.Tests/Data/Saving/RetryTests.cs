using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class RetryTests
{
    private const string BeginRefusal = "CreateExecutionStrategy().ExecuteAsync";
    private const string ReplayRefusal = "create and dispose the context inside the delegate";

    private readonly List<TimeSpan> delays = [];

    private static StatementResult Stamped() =>
        new(
            1,
            [
                [1L],
            ]
        );

    private static StatementResult Done() => new(0);

    private Task Record(TimeSpan delay, CancellationToken cancellationToken)
    {
        delays.Add(delay);
        return Task.CompletedTask;
    }

    private DbContextOptions<SavingContext> Retrying(ScriptedSource source, int count = 3, TimeSpan? maxDelay = null) =>
        new DbContextOptionsBuilder<SavingContext>()
            .UseProvider(new ScriptedProvider(source))
            .EnableRetryOnFailure(count, maxDelay)
            .UseRetryClock(() => 0.5, Record)
            .Options;

    private static bool Inserts(IReadOnlyList<string> trip) =>
        trip.Any(statement => statement.StartsWith("INSERT", StringComparison.Ordinal));

    [Fact]
    public async Task Save_retries_transient_failures()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(Stamped())
        );
        await using var context = new SavingContext(Retrying(source));
        context.Stamp.Add(new Stamp { Id = 1 });

        Assert.Equal(1, await context.SaveChangesAsync());

        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(3, source.Rented);
        Assert.Equal(0, source.InUse);
        Assert.Equal(2, delays.Count);
        Assert.Equal(1.05, delays[0].TotalSeconds, 9);
        Assert.Equal(2.1, delays[1].TotalSeconds, 9);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(3, source.RoundTrips);
    }

    [Fact]
    public async Task Last_failure_is_thrown_unchanged()
    {
        DatabaseConnectionException[] failures = [.. Enumerable.Range(1, 4).Select(n => Errors.Transient($"refused {n}"))];
        var source = new ScriptedSource([.. failures.Select(failure => ScriptStep.Fail(failure))]);
        source.Enqueue(ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Retrying(source));
        context.Stamp.Add(new Stamp { Id = 1 });

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(failures[3], error.InnerException);
        Assert.True(error.IsTransient);
        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Equal(3, delays.Count);
        Assert.Equal(0, source.InUse);
    }

    public static TheoryData<string> NeverRetriedFailures => ["unknown", "permanent", "cancelled"];

    [Theory]
    [MemberData(nameof(NeverRetriedFailures))]
    public async Task Never_retried(string failure)
    {
        ScriptStep step = failure switch
        {
            "unknown" => ScriptStep.Fail(Errors.Broken()),
            "permanent" => ScriptStep.Fail(Errors.Server("23505", 0)),
            _ => ScriptStep.Throw(new OperationCanceledException()),
        };
        var source = new ScriptedSource(step, ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Retrying(source));
        context.Stamp.Add(new Stamp { Id = 1 });

        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => context.SaveChangesAsync());

        if (failure == "cancelled")
            Assert.IsType<OperationCanceledException>(error);
        else
            Assert.IsType<DbUpdateException>(error);
        Assert.Equal(1, source.RoundTrips);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Never_retried_without_the_option()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        context.Stamp.Add(new Stamp { Id = 1 });

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.True(error.IsTransient);
        Assert.Equal(1, source.RoundTrips);

        DatabaseConnectionException thrown = Errors.Transient();
        int runs = 0;
        DatabaseConnectionException caught = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            context
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(() =>
                {
                    runs++;
                    return Task.FromException(thrown);
                })
        );
        Assert.Same(thrown, caught);
        Assert.Equal(1, runs);
        Assert.Equal(
            7,
            await context.Database.CreateExecutionStrategy().ExecuteAsync(_ => Task.FromResult(7), CancellationToken.None)
        );
    }

    [Fact]
    public async Task Cancelled_during_delay()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Stamped()));
        DbContextOptions<SavingContext> options = new DbContextOptionsBuilder<SavingContext>()
            .UseProvider(new ScriptedProvider(source))
            .EnableRetryOnFailure(3)
            .UseRetryClock(
                () => 0.5,
                (delay, token) =>
                {
                    cancellation.Cancel();
                    return Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
            )
            .Options;
        await using var context = new SavingContext(options);
        context.Stamp.Add(new Stamp { Id = 1 });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.SaveChangesAsync(cancellation.Token));

        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Find_retries()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [3, "a", 7L],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Retrying(source));

        Stamp? found = await context.Stamp.FindAsync(3);

        Assert.NotNull(found);
        Assert.Equal((3, "a", 7L), (found.Id, found.Label, found.Version));
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(2, source.Rented);
        Assert.Equal(0, source.InUse);
        Assert.Single(delays);
    }

    [Fact]
    public async Task Delay_is_capped()
    {
        var source = new ScriptedSource([.. Enumerable.Range(0, 5).Select(_ => ScriptStep.Fail(Errors.Transient()))]);
        source.Enqueue(ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Retrying(source, 10, TimeSpan.FromSeconds(3)));
        context.Stamp.Add(new Stamp { Id = 1 });

        Assert.Equal(1, await context.SaveChangesAsync());

        Assert.Equal([1.05, 2.1, 3, 3, 3], delays.Select(delay => Math.Round(delay.TotalSeconds, 9)));
    }

    [Fact]
    public async Task Delay_is_capped_past_the_range_of_a_time_span()
    {
        var source = new ScriptedSource([.. Enumerable.Range(0, 45).Select(_ => ScriptStep.Fail(Errors.Transient()))]);
        source.Enqueue(ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Retrying(source, 45, TimeSpan.FromSeconds(30)));
        context.Stamp.Add(new Stamp { Id = 1 });

        Assert.Equal(1, await context.SaveChangesAsync());

        Assert.Equal(45, delays.Count);
        Assert.All(delays.Skip(5), delay => Assert.Equal(TimeSpan.FromSeconds(30), delay));
    }

    [Fact]
    public async Task No_retry_with_a_count_of_zero()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Retrying(source, 0));
        context.Stamp.Add(new Stamp { Id = 1 });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(1, source.RoundTrips);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Nested_delegate_runs_once_and_the_outer_one_replays()
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Retrying(source));
        IExecutionStrategy strategy = context.Database.CreateExecutionStrategy();
        int outer = 0;
        int inner = 0;

        await strategy.ExecuteAsync(async () =>
        {
            outer++;
            await strategy.ExecuteAsync(() =>
            {
                inner++;
                return inner == 1 ? Task.FromException(Errors.Transient()) : Task.CompletedTask;
            });
        });

        Assert.Equal(2, outer);
        Assert.Equal(2, inner);
        Assert.Single(delays);
    }

    [Fact]
    public async Task Transaction_outside_strategy_throws()
    {
        var source = new ScriptedSource();
        DbContextOptions<SavingContext> options = Retrying(source);
        await using var context = new SavingContext(options);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Database.BeginTransactionAsync()
        );
        Assert.Contains(BeginRefusal, error.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.Rented);

        await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using var inner = new SavingContext(options);
                await using IDbContextTransaction transaction = await inner.Database.BeginTransactionAsync();
                Assert.Same(transaction, inner.Database.CurrentTransaction);
            });
        Assert.Equal(1, source.Rented);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Delegate_replayed_as_a_whole()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(), Stamped()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Broken(), completedStatements: 1),
            ScriptStep.Rows(Done(), Stamped()),
            ScriptStep.Ok()
        );
        DbContextOptions<SavingContext> options = Retrying(source);
        await using var context = new SavingContext(options);
        int runs = 0;

        await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                runs++;
                await using var inner = new SavingContext(options);
                await using IDbContextTransaction transaction = await inner.Database.BeginTransactionAsync();
                inner.Stamp.Add(new Stamp { Id = 1 });
                await inner.SaveChangesAsync();
                await transaction.CommitAsync();
            });

        Assert.Equal(3, runs);
        Assert.Equal(5, source.RoundTrips);
        Assert.Equal(0, source.Remaining);
        Assert.Equal(3, source.Sent.Count(Inserts));
        Assert.All([source.Sent[0], source.Sent[2], source.Sent[3]], trip => Assert.StartsWith("BEGIN", trip[0]));
        Assert.Equal(["COMMIT"], source.Sent[1]);
        Assert.Equal(["COMMIT"], source.Sent[4]);
        Assert.Equal(2, delays.Count);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Operation_inside_the_delegate_is_not_retried_on_its_own()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Stamped()));
        DbContextOptions<SavingContext> options = Retrying(source);
        await using var context = new SavingContext(options);
        int runs = 0;

        int saved = await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                runs++;
                await using var inner = new SavingContext(options);
                inner.Stamp.Add(new Stamp { Id = 1 });
                return await inner.SaveChangesAsync();
            });

        Assert.Equal(1, saved);
        Assert.Equal(2, runs);
        Assert.Equal(2, source.RoundTrips);
        Assert.Single(delays);
    }

    public static TheoryData<string> OutlivingContexts => ["own", "own left open", "created before", "kept from inside"];

    [Theory]
    [MemberData(nameof(OutlivingContexts))]
    public async Task Replay_refused_for_a_context_that_outlives_the_attempt(string which)
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Ok());
        DbContextOptions<SavingContext> options = Retrying(source);
        await using var context = new SavingContext(options);
        await using var before = new SavingContext(options);
        SavingContext? kept = null;
        DatabaseConnectionException cause = Errors.Transient();
        int runs = 0;

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    runs++;
                    SavingContext saving = which switch
                    {
                        "created before" => before,
                        "kept from inside" => kept = new SavingContext(options),
                        _ => context,
                    };
                    IDbContextTransaction transaction = await saving.Database.BeginTransactionAsync();
                    saving.Stamp.Add(new Stamp { Id = 1 });
                    await saving.SaveChangesAsync();
                    if (which != "own left open")
                        await transaction.DisposeAsync();
                    throw cause;
                })
        );

        Assert.Contains(ReplayRefusal, error.Message, StringComparison.Ordinal);
        Assert.Same(cause, error.InnerException);
        Assert.Equal(1, runs);
        Assert.Empty(delays);
        if (kept is not null)
            await kept.DisposeAsync();
    }

    [Fact]
    public async Task Context_disposed_inside_the_attempt_does_not_block_the_replay()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Ok());
        DbContextOptions<SavingContext> options = Retrying(source);
        await using var context = new SavingContext(options);
        int runs = 0;

        await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                if (++runs > 1)
                    return;
                await using (var inner = new SavingContext(options))
                {
                    await inner.Database.BeginTransactionAsync();
                    inner.Stamp.Add(new Stamp { Id = 1 });
                    await inner.SaveChangesAsync();
                }
                throw Errors.Transient();
            });

        Assert.Equal(2, runs);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Own_transaction_is_rolled_back_before_a_replay()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Server("40001", 1)), ScriptStep.Ok(), ScriptStep.Ok());
        await using var context = new SavingContext(Retrying(source));
        int runs = 0;

        await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                runs++;
                if (runs > 1)
                {
                    Assert.Null(context.Database.CurrentTransaction);
                    return;
                }
                await context.Database.BeginTransactionAsync();
                context.Stamp.Add(new Stamp { Id = 1 });
                await context.SaveChangesAsync();
            });

        Assert.Equal(2, runs);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Flow_outliving_the_delegate_is_not_inside()
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Retrying(source));
        var gate = new TaskCompletionSource();
        Task? later = null;

        await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(() =>
            {
                later = Task.Run(async () =>
                {
                    await gate.Task;
                    await context.Database.BeginTransactionAsync();
                });
                return Task.CompletedTask;
            });
        gate.SetResult();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => later!);
        Assert.Contains(BeginRefusal, error.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.Rented);
    }
}
