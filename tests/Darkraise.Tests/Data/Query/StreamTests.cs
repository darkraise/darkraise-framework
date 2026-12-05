using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data.Query;

public sealed class StreamTests
{
    private const string SecondOperation = "A second operation was started on this context while";

    private readonly List<TimeSpan> delays = [];
    private readonly CapturingLogger log = new();

    private DbContextOptions<QueryShop> Options(ScriptedSource source, bool retrying = false)
    {
        DbContextOptionsBuilder<QueryShop> builder = new DbContextOptionsBuilder<QueryShop>()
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
        return builder.Options;
    }

    private static ScriptStep Ages(params object[] ages) =>
        ScriptStep.Rows(new StatementResult(-1, [.. ages.Select(age => new object?[] { age })]));

    private static ScriptStep Visits(params int[] ids) =>
        ScriptStep.Rows(new StatementResult(-1, [.. ids.Select(id => new object?[] { id, 10 })]));

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task<List<T>> Read<T>(IAsyncEnumerable<T> rows)
    {
        List<T> read = [];
        await foreach (T row in rows)
            read.Add(row);
        return read;
    }

    [Fact]
    public async Task Streams_row_by_row()
    {
        var source = new ScriptedSource(Ages(1, 2, 3));
        await using var shop = new QueryShop(Options(source));

        IAsyncEnumerator<int> rows = shop
            .Patrons.Select(p => p.Age)
            .AsAsyncEnumerable()
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.Equal(0, source.RoundTrips);

        Assert.True(await rows.MoveNextAsync());
        Assert.Equal(1, rows.Current);
        Assert.Equal(1, source.Reads);
        Assert.Equal(1, source.InUse);

        Assert.True(await rows.MoveNextAsync());
        Assert.Equal(2, rows.Current);
        Assert.Equal(2, source.Reads);

        Assert.True(await rows.MoveNextAsync());
        Assert.Equal(3, rows.Current);
        Assert.False(await rows.MoveNextAsync());
        Assert.Equal(4, source.Reads);
        Assert.Equal(0, source.InUse);
        Assert.False(await rows.MoveNextAsync());
        await rows.DisposeAsync();
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(4, source.Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hold_between_rows(bool disposedEarly)
    {
        var source = new ScriptedSource(Visits(1, 2));
        await using var shop = new QueryShop(Options(source));
        IAsyncEnumerator<Visit> rows = shop.Visits.AsAsyncEnumerable().GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await rows.MoveNextAsync());
        Visit first = rows.Current;

        // What needs no I/O works under the hold.
        Assert.Equal(0, await shop.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Same(first, await shop.Visits.FindAsync([1], TestContext.Current.CancellationToken));
        var dropped = new Visit { Id = 9 };
        shop.Visits.Add(dropped);
        Assert.Equal(EntityState.Added, shop.Entry(dropped).State);
        shop.Visits.Remove(dropped);
        Assert.Equal(EntityState.Detached, shop.Entry(dropped).State);
        shop.Visits.Remove(first);
        Assert.Equal(EntityState.Deleted, shop.Entry(first).State);

        (string Operation, Exception Error)[] refused =
        [
            (
                "SaveChangesAsync",
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    shop.SaveChangesAsync(TestContext.Current.CancellationToken)
                )
            ),
            (
                "FindAsync",
                await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await shop.Visits.FindAsync([99], TestContext.Current.CancellationToken)
                )
            ),
            (
                "ToListAsync",
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken)
                )
            ),
            // A second stream is refused at its rent: ending it must not return the first stream's connection.
            ("AsAsyncEnumerable", await SecondStreamRefused()),
        ];
        Assert.All(
            refused,
            refusal =>
                Assert.Equal(
                    $"'{refusal.Operation}' needs the context's connection, which an open stream started by "
                        + "'AsAsyncEnumerable' holds until it is disposed or reaches its end.",
                    refusal.Error.Message
                )
        );
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, source.InUse);
        Assert.True(shop.Hold.IsHeld);

        if (disposedEarly)
            await rows.DisposeAsync();
        else
        {
            Assert.True(await rows.MoveNextAsync());
            Assert.Equal(2, rows.Current.Id);
            Assert.False(await rows.MoveNextAsync());
        }
        Assert.Equal(0, source.InUse);

        // Released: the refused operations run.
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, [])), Ages(4), ScriptStep.Rows(new StatementResult(1)));
        Assert.Null(await shop.Visits.FindAsync([99], TestContext.Current.CancellationToken));
        Assert.Equal([4], await shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await shop.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(EntityState.Detached, shop.Entry(first).State);
        Assert.Equal(0, source.InUse);
        Assert.Equal(0, source.Remaining);
        await rows.DisposeAsync();

        async Task<Exception> SecondStreamRefused()
        {
            IAsyncEnumerator<int> second = shop
                .Patrons.Select(p => p.Age)
                .AsAsyncEnumerable()
                .GetAsyncEnumerator(TestContext.Current.CancellationToken);
            Exception error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await second.MoveNextAsync());
            await second.DisposeAsync();
            return error;
        }
    }

    [Fact]
    public async Task Detector_per_step()
    {
        // A stream's step is refused while another operation is in progress, and the stream goes on afterwards.
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        var source = new ScriptedSource(ScriptStep.Block(release.Task, Ages(1), reached), Ages(7));
        await using (var shop = new QueryShop(Options(source)))
        {
            IAsyncEnumerator<int> rows = shop
                .Patrons.Select(p => p.Age)
                .AsAsyncEnumerable()
                .GetAsyncEnumerator(TestContext.Current.CancellationToken);
            Task<List<int>> buffered = shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken);
            await reached.Task;
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await rows.MoveNextAsync()
            );
            Assert.StartsWith($"{SecondOperation} 'ToListAsync'", error.Message, StringComparison.Ordinal);
            release.SetResult();
            Assert.Equal([1], await buffered);

            Assert.True(await rows.MoveNextAsync());
            Assert.Equal(7, rows.Current);
            Assert.False(await rows.MoveNextAsync());
            Assert.Equal(0, source.InUse);
        }

        // A later step holds the detector while it reads, and leaves it between rows.
        TaskCompletionSource gate = Signal();
        TaskCompletionSource waiting = Signal();
        var stepped = new ScriptedSource(Ages(1, 2));
        stepped.BeforeRead = read =>
        {
            if (read != 2)
                return Task.CompletedTask;
            waiting.SetResult();
            return gate.Task;
        };
        await using var other = new QueryShop(Options(stepped));
        IAsyncEnumerator<int> ages = other
            .Patrons.Select(p => p.Age)
            .AsAsyncEnumerable()
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await ages.MoveNextAsync());
        other.Visits.Add(new Visit { Id = 1 });

        ValueTask<bool> second = ages.MoveNextAsync();
        await waiting.Task;
        Exception[] refused =
        [
            Assert.Throws<InvalidOperationException>(() => other.Visits.Add(new Visit { Id = 2 })),
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                other.Patrons.CountAsync(TestContext.Current.CancellationToken)
            ),
        ];
        Assert.All(
            refused,
            error => Assert.StartsWith($"{SecondOperation} 'AsAsyncEnumerable'", error.Message, StringComparison.Ordinal)
        );
        gate.SetResult();
        Assert.True(await second);
        Assert.Equal(2, ages.Current);
        other.Visits.Add(new Visit { Id = 3 });
        await ages.DisposeAsync();
        Assert.Equal(0, stepped.InUse);
    }

    [Fact]
    public async Task Retry_only_while_opening()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), Ages(1, 2));
        await using var shop = new QueryShop(Options(source, retrying: true));
        IAsyncEnumerable<int> ages = shop.Patrons.Select(p => p.Age).AsAsyncEnumerable();

        // A failure before the first row, of the command or of the first row's read, is retried.
        Assert.Equal([1, 2], await Read(ages));
        Assert.Equal(2, source.RoundTrips);
        Assert.Single(delays);
        source.Enqueue(Ages(Errors.Transient("The first row was lost.")), Ages(4));
        Assert.Equal([4], await Read(ages));
        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(2, delays.Count);
        Assert.Equal(0, source.InUse);

        // After the first row, a transient failure propagates as it is.
        DatabaseConnectionException lost = Errors.Transient("The connection was lost.");
        source.Enqueue(Ages(1, lost), Ages(9));
        List<int> seen = [];
        Assert.Same(
            lost,
            await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            {
                await foreach (int age in ages)
                    seen.Add(age);
            })
        );
        Assert.Equal([1], seen);
        Assert.Equal(5, source.RoundTrips);
        Assert.Equal(2, delays.Count);
        Assert.Equal(1, source.Remaining);
        Assert.Equal(0, source.InUse);
        Assert.Equal([9], await Read(ages));

        // A broken connection is reclassified and wrapped as FindAsync wraps it, and logged once.
        DatabaseConnectionException broken = Errors.Broken();
        source.Enqueue(Ages(1, broken));
        seen.Clear();
        DatabaseConnectionException wrapped = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
        {
            await foreach (int age in ages)
                seen.Add(age);
        });
        Assert.Equal([1], seen);
        Assert.NotSame(broken, wrapped);
        Assert.Same(broken, wrapped.InnerException);
        Assert.True(wrapped.IsTransient);
        Assert.False(wrapped.OutcomeUnknown);
        Assert.Equal($"AsAsyncEnumerable failed: {broken.Message}", wrapped.Message);
        (LogLevel level, _, _) = Assert.Single(log.Entries, entry => ReferenceEquals(entry.Exception, broken));
        Assert.Equal(LogLevel.Error, level);
        Assert.Equal(7, source.RoundTrips);
        Assert.Equal(2, delays.Count);
        Assert.Equal(0, source.Remaining);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task A_failed_clean_up_keeps_the_first_failure()
    {
        DatabaseServerException midRead = Errors.Server("22P02", null);
        DatabaseServerException drain = Errors.Server("XX000", null);
        var source = new ScriptedSource(Ages(1, midRead));
        await using var shop = new QueryShop(Options(source));
        IAsyncEnumerator<int> rows = shop
            .Patrons.Select(p => p.Age)
            .AsAsyncEnumerable()
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await rows.MoveNextAsync());

        source.DisposeFailure = drain;
        Assert.Same(midRead, await Assert.ThrowsAsync<DatabaseServerException>(async () => await rows.MoveNextAsync()));

        (LogLevel level, string message, _) = Assert.Single(log.Entries, entry => ReferenceEquals(entry.Exception, drain));
        Assert.Equal(LogLevel.Warning, level);
        Assert.DoesNotContain("scripted failure", message, StringComparison.Ordinal);
        Assert.Equal(0, source.InUse);
        Assert.False(shop.Hold.IsHeld);
        await rows.DisposeAsync();
    }

    [Fact]
    public async Task A_failed_clean_up_while_opening_keeps_the_retried_failure()
    {
        var source = new ScriptedSource(Ages(Errors.Transient("The first row was lost.")), Ages(4));
        source.DisposeFailure = Errors.Server("XX000", null);
        await using var shop = new QueryShop(Options(source, retrying: true));

        Assert.Equal([4], await Read(shop.Patrons.Select(p => p.Age).AsAsyncEnumerable()));
        Assert.Single(delays);
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Cancellation()
    {
        var source = new ScriptedSource(Ages(1, 2, 3), Ages(5));
        await using var shop = new QueryShop(Options(source));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        List<int> seen = [];

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (int age in shop.Patrons.Select(p => p.Age).AsAsyncEnumerable().WithCancellation(cancel.Token))
            {
                seen.Add(age);
                await cancel.CancelAsync();
            }
        });

        Assert.Equal([1], seen);
        Assert.Equal(0, source.InUse);
        Assert.Equal([5], await shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Each_enumeration_executes()
    {
        var source = new ScriptedSource(Ages(1), Ages(2, 3));
        await using var shop = new QueryShop(Options(source));
        IAsyncEnumerable<int> ages = shop.Patrons.Select(p => p.Age).AsAsyncEnumerable();
        Assert.Equal(0, source.RoundTrips);

        Assert.Equal([1], await Read(ages));
        Assert.Equal([2, 3], await Read(ages));
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(2, source.Sent.Count(trip => trip.Single().StartsWith("SELECT", StringComparison.Ordinal)));
        Assert.Equal(0, source.InUse);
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
