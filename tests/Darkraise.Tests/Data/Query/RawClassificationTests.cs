using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Query;

public sealed class RawClassificationTests
{
    private readonly List<TimeSpan> delays = [];

    private Action? onDelay;

    private RawBookContext Retrying(ScriptedSource source) =>
        new(
            new DbContextOptionsBuilder<RawBookContext>()
                .UseProvider(new ScriptedProvider(source))
                .EnableRetryOnFailure(3)
                .UseRetryClock(
                    () => 0.5,
                    (delay, _) =>
                    {
                        delays.Add(delay);
                        onDelay?.Invoke();
                        return Task.CompletedTask;
                    }
                )
                .Options
        );

    private static IQueryable<int> Insert(RawBookContext context) =>
        context.Database.SqlQuery<int>($"INSERT INTO \"Patrons\" (\"Age\") VALUES ({7}) RETURNING \"Age\" AS \"Value\"");

    private static ScriptStep Values(params object[] values) =>
        ScriptStep.Rows(new StatementResult(-1, [.. values.Select(value => new object?[] { value })]));

    private static async Task<List<int>> Stream(IQueryable<int> query)
    {
        List<int> read = [];
        await foreach (int value in query.AsAsyncEnumerable().WithCancellation(TestContext.Current.CancellationToken))
            read.Add(value);
        return read;
    }

    [Fact]
    public async Task Buffered_sent_once()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(ScriptStep.Fail(broken), Values(7));
        await using RawBookContext context = Retrying(source);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            Insert(context).ToListAsync(TestContext.Current.CancellationToken)
        );

        Assert.Same(broken, error);
        Assert.True(error.OutcomeUnknown);
        Assert.False(error.IsTransient);
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Empty(delays);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Stream_opening_sent_once()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(ScriptStep.Fail(broken), Values(7));
        await using RawBookContext context = Retrying(source);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() => Stream(Insert(context)));

        Assert.Same(broken, error);
        Assert.True(error.OutcomeUnknown);
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Empty(delays);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Stream_later_step_keeps_flags()
    {
        DatabaseConnectionException broken = Errors.Broken("lost mid-read");
        var source = new ScriptedSource(Values(7, broken), Values(7, 8));
        await using RawBookContext context = Retrying(source);
        List<int> read = [];
        int runs = 0;

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            context
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    runs++;
                    read.Clear();
                    await foreach (
                        int value in Insert(context).AsAsyncEnumerable().WithCancellation(TestContext.Current.CancellationToken)
                    )
                    {
                        read.Add(value);
                    }
                })
        );

        Assert.Same(broken, error);
        Assert.True(error.OutcomeUnknown);
        Assert.Equal(1, runs);
        Assert.Equal([7], read);
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Empty(delays);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Inside_user_transaction()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(ScriptStep.Fail(broken), Values(7));
        await using RawBookContext context = Retrying(source);
        int runs = 0;

        DatabaseConnectionException error = await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                runs++;
                await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(
                    TestContext.Current.CancellationToken
                );
                return await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                    Insert(context).ToListAsync(TestContext.Current.CancellationToken)
                );
            });

        // The connection's end rolled the transaction back, so nothing committed: the caller may run it all again.
        Assert.Equal(1, runs);
        Assert.Same(broken, error.InnerException);
        Assert.True(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Rent_failure_retried()
    {
        var source = new ScriptedSource(Values(7), ScriptStep.Fail(Errors.Transient()), Values(8));
        await using RawBookContext context = Retrying(source);
        source.RentFailure = Errors.Transient();
        onDelay = () => source.RentFailure = null;

        // A failed rent sent nothing, whatever the driver's flags say.
        Assert.Equal([7], await Insert(context).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Single(delays);
        Assert.Equal(1, source.RoundTrips);

        // A send the driver reports as never written is retried too.
        Assert.Equal([8], await Stream(Insert(context)));
        Assert.Equal(2, delays.Count);
        Assert.Equal(3, source.RoundTrips);

        DatabaseConnectionException lost = Errors.Broken("The connection was lost while connecting.");
        source.RentFailure = lost;
        onDelay = null;
        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            Insert(context).ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.Same(lost, error.InnerException);
        Assert.False(error.OutcomeUnknown);
        Assert.False(error.IsTransient);
        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Composed_keeps_read_classification()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Broken()), Values(7), ScriptStep.Fail(Errors.Broken()), Values(8));
        await using RawBookContext context = Retrying(source);

        Assert.Equal([7], await Insert(context).Where(value => value > 0).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal([8], await Stream(Insert(context).Where(value => value > 0)));
        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(2, delays.Count);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Cancel_after_send()
    {
        using CancellationTokenSource cancelled = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var source = new ScriptedSource(ScriptStep.CancelThen(cancelled, ScriptStep.BareCancelBuffered(Values(7, 8))));
        await using RawBookContext context = Retrying(source);

        Exception error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Insert(context).ToListAsync(cancelled.Token)
        );

        Assert.Equal(typeof(OperationCanceledException), error.GetType());
        Assert.Equal(1, source.RoundTrips);
        Assert.Empty(delays);
        Assert.Equal(0, source.InUse);
    }
}
