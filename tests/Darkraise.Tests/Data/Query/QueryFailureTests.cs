using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data.Query;

public sealed class QueryFailureTests
{
    private const string Secret = "secret-name-4c1d";

    private readonly List<TimeSpan> delays = [];
    private readonly CapturingLogger log = new();

    private DbContextOptions<QueryShop> Options(ScriptedSource source, bool retrying, bool sensitive = false)
    {
        DbContextOptionsBuilder<QueryShop> builder = new DbContextOptionsBuilder<QueryShop>()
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
        return builder.Options;
    }

    private static ScriptStep Ages(params int[] ages) =>
        ScriptStep.Rows(new StatementResult(-1, [.. ages.Select(age => new object?[] { age })]));

    private IEnumerable<string> Lines(LogLevel level) =>
        log.Entries.Where(entry => entry.Level == level).Select(entry => entry.Message);

    [Fact]
    public async Task Retries()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            Ages(1, 2),
            ScriptStep.Fail(Errors.Broken()),
            Ages(3)
        );
        await using var shop = new QueryShop(Options(source, retrying: true));
        IQueryable<int> ages = shop.Patrons.Select(p => p.Age);

        Assert.Equal([1, 2], await ages.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, source.RoundTrips);
        Assert.Single(delays);

        Assert.Equal([3], await ages.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(2, delays.Count);
        Assert.Equal(0, source.InUse);

        // The failed attempt tracked visits 1 and 2; the retry's rows for them resolve to those instances.
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1, 10],
                        [2, 10],
                        [3, Errors.Transient("lost mid-read")],
                        [4, 10],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1, 20],
                        [2, 20],
                        [3, 20],
                        [4, 20],
                    ]
                )
            )
        );
        List<Visit> visits = await shop.Visits.ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal([1, 2, 3, 4], visits.Select(visit => visit.Id));
        Assert.Equal([10, 10, 20, 20], visits.Select(visit => visit.PatronId));
        Assert.Equal(4, visits.Distinct().Count());
        Assert.Equal(6, source.RoundTrips);
        Assert.Equal(3, delays.Count);
        Assert.Same(visits[0], await shop.Visits.FindAsync([1], TestContext.Current.CancellationToken));
        Assert.Equal(6, source.RoundTrips);

        // A protocol violation leaves the outcome unknown to the driver; the classification does not make it transient.
        DatabaseProtocolException protocol = Errors.Protocol();
        source.Enqueue(ScriptStep.Fail(protocol), Ages(5));
        DatabaseConnectionException notRetried = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            ages.ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.Same(protocol, notRetried.InnerException);
        Assert.False(notRetried.IsTransient);
        Assert.Equal(7, source.RoundTrips);
        Assert.Equal(3, delays.Count);
        Assert.Equal(1, source.Remaining);
        Assert.Equal([5], await ages.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Retries_not_inside_a_user_transaction()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Server("40001", 0)), ScriptStep.Ok(), Ages(1), ScriptStep.Ok());
        DbContextOptions<QueryShop> options = Options(source, retrying: true);
        await using var shop = new QueryShop(options);
        int runs = 0;

        List<int> ages = await shop
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                runs++;
                await using var inner = new QueryShop(options);
                await using IDbContextTransaction transaction = await inner.Database.BeginTransactionAsync(
                    TestContext.Current.CancellationToken
                );
                List<int> read = await inner.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken);
                await transaction.CommitAsync(TestContext.Current.CancellationToken);
                return read;
            });

        // The query met its failure once and left the retry to the strategy, which ran the delegate again.
        Assert.Equal([1], ages);
        Assert.Equal(2, runs);
        Assert.Single(delays);
        Assert.Equal(2, source.Sent.Count(trip => trip.Any(statement => statement.Contains("SELECT", StringComparison.Ordinal))));
        Assert.Equal(0, source.Remaining);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Wrapping()
    {
        DatabaseConnectionException broken = Errors.Broken("The connection was closed by the server.");
        DatabaseTimeoutException timeout = new("The server did not answer.", isTransient: false, outcomeUnknown: true);
        DatabaseServerException server = Errors.Server("XX000", null);
        DatabaseConnectionException refused = Errors.Transient();
        var source = new ScriptedSource(
            ScriptStep.Fail(broken),
            ScriptStep.Fail(timeout),
            ScriptStep.Fail(server),
            ScriptStep.Fail(refused)
        );
        await using var shop = new QueryShop(Options(source, retrying: false));
        IQueryable<int> ages = shop.Patrons.Select(p => p.Age);

        DatabaseConnectionException connection = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            ages.ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.NotSame(broken, connection);
        Assert.Same(broken, connection.InnerException);
        Assert.True(connection.IsTransient);
        Assert.False(connection.OutcomeUnknown);
        Assert.Contains("ToListAsync", connection.Message, StringComparison.Ordinal);
        Assert.Contains(broken.Message, connection.Message, StringComparison.Ordinal);

        DatabaseTimeoutException timedOut = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            ages.FirstAsync(TestContext.Current.CancellationToken)
        );
        Assert.Same(timeout, timedOut.InnerException);
        Assert.False(timedOut.IsTransient);
        Assert.False(timedOut.OutcomeUnknown);
        Assert.Contains("FirstAsync", timedOut.Message, StringComparison.Ordinal);

        Assert.Same(
            server,
            await Assert.ThrowsAsync<DatabaseServerException>(() => ages.CountAsync(TestContext.Current.CancellationToken))
        );
        Assert.Same(
            refused,
            await Assert.ThrowsAsync<DatabaseConnectionException>(() => ages.AnyAsync(TestContext.Current.CancellationToken))
        );
        Assert.Equal(0, source.InUse);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Logging(bool sensitive)
    {
        DatabaseServerException midRead = Errors.Server("22P02", null);
        var source = new ScriptedSource(
            Ages(7),
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1],
                        [midRead],
                    ]
                )
            )
        );
        await using var shop = new QueryShop(Options(source, retrying: false, sensitive));
        string name = Secret;

        Assert.Equal(
            [7],
            await shop.Patrons.Where(p => p.Name == name).Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken)
        );
        string executed = Assert.Single(Lines(LogLevel.Information));
        Assert.Contains("SELECT", executed, StringComparison.Ordinal);
        Assert.Equal(sensitive, executed.Contains(Secret, StringComparison.Ordinal));
        if (!sensitive)
            Assert.Contains("[Parameters: ?]", executed, StringComparison.Ordinal);

        Assert.Same(
            midRead,
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken)
            )
        );
        (LogLevel _, string failed, Exception? logged) = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Same(midRead, logged);
        Assert.Contains("22P02", failed, StringComparison.Ordinal);
        Assert.Empty(Lines(LogLevel.Warning));
    }

    [Fact]
    public async Task Sensitive_data_follows_the_running_context()
    {
        const string Unnamed = "Patron.Tier: the value has no member name in Status, so it cannot be written as text.";
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [2L],
                    ]
                )
            )
        );
        await using var sensitive = new QueryShop(Options(source, retrying: false, sensitive: true));
        await using var plain = new QueryShop(Options(source, retrying: false));

        // The two contexts share the model's cache: the text the sensitive one cached serves the plain one too.
        Assert.Equal(2L, await Counted(sensitive, Status.Gold));
        InvalidOperationException hidden = await Assert.ThrowsAsync<InvalidOperationException>(() => Counted(plain, (Status)99));
        InvalidOperationException quoted = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Counted(sensitive, (Status)99)
        );

        Assert.Equal(Unnamed, hidden.Message);
        Assert.Equal(Unnamed + " (99)", quoted.Message);
        Assert.Equal(1, source.RoundTrips);

        static Task<long> Counted(QueryShop shop, Status tier) =>
            shop.Patrons.Where(p => p.Tier == tier).LongCountAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Logging_paging_warning_once_per_text()
    {
        var source = new ScriptedSource();
        DbContextOptions<QueryShop> options = Options(source, retrying: false);
        const string Warning = "Take without OrderBy in a query of Visit: which rows it returns is not determined.";
        for (int run = 0; run < 2; run++)
        {
            await using var shop = new QueryShop(options);
            source.Enqueue(ScriptStep.Rows(new StatementResult(-1, [])), ScriptStep.Rows(new StatementResult(-1, [])));
            await shop.Visits.Where(v => v.PatronId != v.Id * 7).Take(5).ToListAsync(TestContext.Current.CancellationToken);
            await shop.Visits.Where(v => v.PatronId != v.Id * 7).Take(6).ToListAsync(TestContext.Current.CancellationToken);
        }
        Assert.Equal([Warning], Lines(LogLevel.Warning));

        await using var other = new QueryShop(options);
        const int Key = 3;
        source.Enqueue(
            ScriptStep.Rows(new StatementResult(-1, [])),
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1, 2],
                    ]
                )
            )
        );
        Assert.Null(await other.Visits.FirstOrDefaultAsync(v => v.Id == Key, TestContext.Current.CancellationToken));
        Assert.Equal(1, (await other.Visits.SingleAsync(TestContext.Current.CancellationToken)).Id);
        Assert.Equal([Warning], Lines(LogLevel.Warning));
        Assert.Equal(6, Lines(LogLevel.Information).Count());
    }

    [Fact]
    public async Task Paging_warning_waits_for_a_context_with_a_logger()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(-1, [])),
            ScriptStep.Rows(new StatementResult(-1, []))
        );
        await using (var silent = new QueryShop(Scripted.Options<QueryShop>(source)))
            await Paged(silent);
        await using var logged = new QueryShop(Options(source, retrying: false));

        await Paged(logged);

        Assert.Equal(
            ["Take without OrderBy in a query of Visit: which rows it returns is not determined."],
            Lines(LogLevel.Warning)
        );

        static Task<List<Visit>> Paged(QueryShop shop) =>
            shop.Visits.Where(v => v.Id != v.PatronId * 11).Take(3).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Paging_warning_waits_for_a_logger_that_takes_it()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(-1, [])),
            ScriptStep.Rows(new StatementResult(-1, []))
        );
        log.Least = LogLevel.Error;
        await using (var quiet = new QueryShop(Options(source, retrying: false)))
            await Paged(quiet);
        log.Least = LogLevel.Trace;
        await using var listening = new QueryShop(Options(source, retrying: false));

        await Paged(listening);

        Assert.Equal(
            ["Take without OrderBy in a query of Visit: which rows it returns is not determined."],
            Lines(LogLevel.Warning)
        );

        static Task<List<Visit>> Paged(QueryShop shop) =>
            shop.Visits.Where(v => v.Id + v.PatronId != 13).Take(3).ToListAsync(TestContext.Current.CancellationToken);
    }

    private sealed class CapturingLogger : ISimpleLogger
    {
        public LogLevel Least { get; set; } = LogLevel.Trace;

        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => level >= Least;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (!IsEnabled(level))
                return;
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
