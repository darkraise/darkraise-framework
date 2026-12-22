using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data.Query;

public sealed class StreamDisposalTests
{
    private const string Held =
        " was disposed while a stream started by 'AsAsyncEnumerable' holds its connection; the connection returns when the "
        + "stream is disposed or reaches its end.";

    private readonly CapturingLogger log = new();

    private DbContextOptions<QueryShop> Options(ScriptedSource source) =>
        new DbContextOptionsBuilder<QueryShop>().UseProvider(new ScriptedProvider(source)).UseLogger(log).Options;

    private static ScriptStep Ages(params int[] ages) =>
        ScriptStep.Rows(new StatementResult(-1, [.. ages.Select(age => new object?[] { age })]));

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static IAsyncEnumerator<int> Stream(QueryShop shop) =>
        shop.Patrons.Select(p => p.Age).AsAsyncEnumerable().GetAsyncEnumerator(TestContext.Current.CancellationToken);

    private IEnumerable<string> Warnings() =>
        log.Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message);

    private static bool RolledBack(IReadOnlyList<string> trip) => trip.Contains("ROLLBACK");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Context_disposed_under_a_stream(bool inTransaction)
    {
        var source = new ScriptedSource(Ages(1, 2), ScriptStep.Ok());
        var shop = new QueryShop(Options(source));
        if (inTransaction)
            await shop.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        IAsyncEnumerator<int> rows = Stream(shop);
        Assert.True(await rows.MoveNextAsync());

        await shop.DisposeAsync();
        Assert.Equal(["QueryShop" + Held], Warnings());
        Assert.Equal(1, source.InUse);
        Assert.Equal(1, source.RoundTrips);
        Assert.True(shop.Hold.IsHeld);

        await rows.DisposeAsync();
        Assert.False(shop.Hold.IsHeld);
        Assert.Equal(0, source.InUse);
        Assert.Equal(inTransaction ? 2 : 1, source.RoundTrips);
        Assert.Equal(inTransaction, RolledBack(source.Sent[^1]));
        Assert.Null(shop.Connection.Transaction);
        Assert.Equal(inTransaction ? 0 : 1, source.Remaining);
        Assert.Single(Warnings());
    }

    [Fact]
    public async Task Next_row_after_disposal()
    {
        var source = new ScriptedSource(Ages(1, 2));
        var shop = new QueryShop(Options(source));
        IAsyncEnumerator<int> rows = Stream(shop);
        Assert.True(await rows.MoveNextAsync());

        shop.Dispose();
        Assert.Equal(1, source.InUse);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await rows.MoveNextAsync());
        Assert.Equal(0, source.InUse);
        Assert.False(shop.Hold.IsHeld);
        Assert.False(shop.StateManager.Detector.IsHeld);
        Assert.False(await rows.MoveNextAsync());
        await rows.DisposeAsync();
        Assert.Equal(1, source.RoundTrips);

        // A stream of a context already disposed sends nothing.
        var disposed = new QueryShop(Options(source));
        IAsyncEnumerator<int> never = Stream(disposed);
        await disposed.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await never.MoveNextAsync());
        Assert.False(await never.MoveNextAsync());
        await never.DisposeAsync();
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, source.Rented);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task In_flight_row_completes()
    {
        TaskCompletionSource gate = Signal();
        TaskCompletionSource waiting = Signal();
        var source = new ScriptedSource(Ages(1, 2, 3));
        source.BeforeRead = read =>
        {
            if (read != 2)
                return Task.CompletedTask;
            waiting.SetResult();
            return gate.Task;
        };
        var shop = new QueryShop(Options(source));
        IAsyncEnumerator<int> rows = Stream(shop);
        Assert.True(await rows.MoveNextAsync());

        ValueTask<bool> second = rows.MoveNextAsync();
        await waiting.Task;
        shop.Dispose();
        gate.SetResult();

        Assert.True(await second);
        Assert.Equal(2, rows.Current);
        Assert.Equal(1, source.InUse);
        Assert.Equal(["QueryShop" + Held], Warnings());
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await rows.MoveNextAsync());
        Assert.Equal(0, source.InUse);
        Assert.False(shop.Hold.IsHeld);
    }

    [Fact]
    public async Task Transaction_disposed_under_a_stream()
    {
        var source = new ScriptedSource(Ages(1, 2), ScriptStep.Ok(), Ages(5));
        await using var shop = new QueryShop(Options(source));
        IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        IAsyncEnumerator<int> rows = Stream(shop);
        Assert.True(await rows.MoveNextAsync());

        await transaction.DisposeAsync();
        Assert.Equal(["the transaction" + Held], Warnings());
        Assert.DoesNotContain(source.Sent, RolledBack);
        Assert.Equal(1, source.InUse);
        Assert.NotNull(shop.Connection.Transaction);
        await transaction.DisposeAsync();
        Assert.Single(Warnings());

        // A second stream, refused by the first's hold, leaves the deferred disposal to the holder.
        IAsyncEnumerator<int> refused = Stream(shop);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await refused.MoveNextAsync());
        await refused.DisposeAsync();
        Assert.DoesNotContain(source.Sent, RolledBack);
        Assert.Equal(1, source.InUse);
        Assert.NotNull(shop.Connection.Transaction);
        Assert.True(shop.Hold.IsHeld);

        Assert.True(await rows.MoveNextAsync());
        Assert.Equal(2, rows.Current);
        Assert.DoesNotContain(source.Sent, RolledBack);
        await rows.DisposeAsync();
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
        Assert.Null(shop.Connection.Transaction);

        // The context goes on outside any transaction.
        Assert.Equal([5], await shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken));
        Assert.DoesNotContain(source.Sent[^1], statement => statement.StartsWith("BEGIN", StringComparison.Ordinal));
        Assert.Equal(0, source.Remaining);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Failed_rollback_of_a_disposal_keeps_the_bodys_exception()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(Ages(1, 2), ScriptStep.Fail(broken));
        await using var shop = new QueryShop(Options(source));
        var failure = new InvalidOperationException("the body's");

        Exception? thrown = await Record.ExceptionAsync(async () =>
        {
            await using IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(
                TestContext.Current.CancellationToken
            );
            await using (IAsyncEnumerator<int> rows = Stream(shop))
                Assert.True(await rows.MoveNextAsync());
            throw failure;
        });

        Assert.Same(failure, thrown);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        (_, string message, _) = Assert.Single(
            log.Entries,
            entry => entry.Level == LogLevel.Warning && ReferenceEquals(entry.Exception, broken)
        );
        Assert.StartsWith(
            "Disposing the transaction rolled it back, and the rollback failed (DatabaseConnectionException)",
            message,
            StringComparison.Ordinal
        );
        Assert.Null(shop.Connection.Transaction);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Failed_deferred_rollback_is_logged_not_thrown()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(Ages(1, 2), ScriptStep.Fail(broken));
        await using var shop = new QueryShop(Options(source));
        IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        IAsyncEnumerator<int> rows = Stream(shop);
        Assert.True(await rows.MoveNextAsync());
        await transaction.DisposeAsync();

        await rows.DisposeAsync();

        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        (LogLevel level, string message, _) = Assert.Single(
            log.Entries,
            entry => entry.Level == LogLevel.Warning && ReferenceEquals(entry.Exception, broken)
        );
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("the rollback failed (DatabaseConnectionException)", message, StringComparison.Ordinal);
        Assert.Null(shop.Connection.Transaction);
        Assert.Equal(0, source.InUse);
        Assert.False(shop.Hold.IsHeld);
    }

    [Fact]
    public async Task Transaction_disposed_while_the_stream_opens_and_fails()
    {
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        DatabaseServerException failure = Errors.Server("42P01", null);
        var source = new ScriptedSource(ScriptStep.Block(release.Task, ScriptStep.Fail(failure), reached), ScriptStep.Ok());
        await using var shop = new QueryShop(Options(source));
        IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        IAsyncEnumerator<int> rows = Stream(shop);
        ValueTask<bool> opening = rows.MoveNextAsync();
        await reached.Task;

        await transaction.DisposeAsync();
        Assert.Equal(["the transaction" + Held], Warnings());
        Assert.DoesNotContain(source.Sent, RolledBack);
        release.SetResult();

        Assert.Same(failure, await Assert.ThrowsAsync<DatabaseServerException>(async () => await opening));
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Null(shop.Connection.Transaction);
        Assert.Equal(0, source.InUse);
        Assert.False(shop.Hold.IsHeld);
        await rows.DisposeAsync();
    }

    [Fact]
    public async Task Next_row_after_disposal_keeps_the_disposal_error()
    {
        var source = new ScriptedSource(Ages(1, 2));
        var shop = new QueryShop(Options(source));
        IAsyncEnumerator<int> rows = Stream(shop);
        Assert.True(await rows.MoveNextAsync());
        shop.Dispose();
        source.DisposeFailure = Errors.Broken();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await rows.MoveNextAsync());

        Assert.Equal(0, source.InUse);
        Assert.False(shop.Hold.IsHeld);
        Assert.False(shop.StateManager.Detector.IsHeld);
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
