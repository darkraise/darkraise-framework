using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Pooling;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Drivers.Pooling;

public sealed class ConnectionPoolTests
{
    private const string PoolName = "host:5432/db";

    [Fact]
    public async Task Sizes_fifo_and_idle_lifetime()
    {
        var time = new ManualClock();
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(
            new ConnectionPoolOptions(PoolName, MinimumSize: 1, MaximumSize: 2, Time: time),
            driver
        );

        FakeConnection a = await pool.RentAsync(CancellationToken.None);
        FakeConnection b = await pool.RentAsync(CancellationToken.None);
        Task<FakeConnection> third = pool.RentAsync(CancellationToken.None).AsTask();
        Task<FakeConnection> fourth = pool.RentAsync(CancellationToken.None).AsTask();
        Assert.False(third.IsCompleted);
        Assert.Equal(2, pool.Waiting);

        pool.Return(b);
        Assert.Same(b, await third);
        Assert.False(fourth.IsCompleted);
        pool.Return(a);
        Assert.Same(a, await fourth);
        pool.Return(a);
        pool.Return(b);

        Assert.Equal(2, driver.Open);
        Assert.Equal(2, pool.Idle);
        time.Advance(TimeSpan.FromSeconds(290));
        Assert.Equal(2, driver.Open);
        time.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(1, driver.Open);
        Assert.Equal(1, pool.Idle);

        FakeConnection kept = await pool.RentAsync(CancellationToken.None);
        Assert.False(kept.Closed);
        Assert.Equal(2, driver.Opened);
        pool.Return(kept);
    }

    [Fact]
    public async Task Wait_timeout_message()
    {
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(
            new ConnectionPoolOptions(PoolName, MaximumSize: 1, WaitTimeout: TimeSpan.FromMilliseconds(100)),
            driver
        );

        FakeConnection held = await pool.RentAsync(CancellationToken.None);
        DatabaseTimeoutException failure = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            pool.RentAsync(CancellationToken.None).AsTask()
        );

        Assert.Contains("host:5432/db", failure.Message, StringComparison.Ordinal);
        Assert.Contains("maximum size 1", failure.Message, StringComparison.Ordinal);
        Assert.Contains("1 in use", failure.Message, StringComparison.Ordinal);
        Assert.Contains("1 waiting", failure.Message, StringComparison.Ordinal);
        Assert.True(failure.IsTransient);
        Assert.False(failure.OutcomeUnknown);
        Assert.Equal(0, pool.Waiting);
        pool.Return(held);
    }

    [Fact]
    public async Task Hand_off_races()
    {
        var time = new ManualClock();
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(
            new ConnectionPoolOptions(PoolName, MaximumSize: 1, WaitTimeout: TimeSpan.FromSeconds(1), Time: time),
            driver
        );

        for (int i = 0; i < 10_000; i++)
        {
            FakeConnection held = await pool.RentAsync(CancellationToken.None);
            using var token = new CancellationTokenSource();
            Task<FakeConnection> waiter = pool.RentAsync(token.Token).AsTask();
            Task fire = (i % 2 == 0) ? Task.Run(token.Cancel) : Task.Run(() => time.Advance(TimeSpan.FromSeconds(1)));
            Task hand = Task.Run(() => pool.Return(held));
            await Task.WhenAll(fire, hand);
            try
            {
                pool.Return(await waiter);
            }
            catch (OperationCanceledException) when (i % 2 == 0) { }
            catch (DatabaseTimeoutException) when (i % 2 == 1) { }

            Assert.Equal(0, pool.InUse);
            Assert.Equal(0, pool.Waiting);
            Assert.Equal(1, pool.Idle);
        }

        FakeConnection last = await pool.RentAsync(CancellationToken.None);
        Assert.Equal(1, driver.Opened);
        pool.Return(last);

        for (int i = 0; i < 100; i++)
        {
            FakeConnection held = await pool.RentAsync(CancellationToken.None);
            Task<FakeConnection> waiter = pool.RentAsync(CancellationToken.None).AsTask();
            driver.FailOpens(1);
            held.Broken = true;
            pool.Return(held);
            await Assert.ThrowsAsync<DatabaseConnectionException>(() => waiter);
            Assert.Equal(0, pool.Open);
            Assert.Equal(0, pool.InUse);
            pool.Return(await pool.RentAsync(CancellationToken.None));
        }

        Assert.Equal(1, driver.Open);
    }

    [Fact]
    public async Task Broken_connections_are_evicted()
    {
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions(PoolName, MaximumSize: 2), driver);

        FakeConnection broken = await pool.RentAsync(CancellationToken.None);
        broken.Broken = true;
        pool.Return(broken);
        Assert.True(broken.Closed);
        Assert.Equal(0, pool.Open);

        FakeConnection idle = await pool.RentAsync(CancellationToken.None);
        Assert.NotSame(broken, idle);
        pool.Return(idle);
        idle.Broken = true;
        FakeConnection next = await pool.RentAsync(CancellationToken.None);
        Assert.NotSame(idle, next);
        Assert.True(idle.Closed);

        next.Idle = false;
        pool.Return(next);
        Assert.True(next.Idle);
        Assert.Same(next, await pool.RentAsync(CancellationToken.None));

        next.Idle = false;
        driver.ResetSucceeds = false;
        pool.Return(next);
        Assert.True(next.Closed);
        Assert.Equal(0, driver.Open);
        Assert.Equal(0, pool.Open);

        FakeConnection throwing = await pool.RentAsync(CancellationToken.None);
        throwing.Idle = false;
        driver.ResetThrows = true;
        pool.Return(throwing);
        Assert.True(throwing.Closed);
        Assert.Equal(0, pool.Open);
        Assert.Equal(0, pool.InUse);
        driver.ResetThrows = false;
        pool.Return(await pool.RentAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_stress()
    {
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions(PoolName, MaximumSize: 4), driver);
        await StressAsync(pool, operations: 2_000);

        Assert.True(driver.MaxOpen <= 4, $"{driver.MaxOpen} connections were open at once");
        Assert.Equal(0, pool.InUse);
        Assert.Equal(0, pool.Waiting);
        Assert.True(pool.Idle <= 4);
    }

    [Fact]
    public async Task Metrics_report_state()
    {
        var time = new ManualClock();
        var driver = new FakeDriver();
        await using var pool = new ConnectionPool<FakeConnection>(
            new ConnectionPoolOptions(PoolName, MaximumSize: 4, WaitTimeout: TimeSpan.FromSeconds(5), Time: time),
            driver
        );
        var measurements = new ConcurrentQueue<(string Instrument, double Value, Dictionary<string, object?> Tags)>();
        string? waitUnit = null;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, pool.Meter))
            {
                if (instrument.Name == "db.client.connection.wait_time")
                {
                    waitUnit = instrument.Unit;
                }

                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((i, v, tags, _) => measurements.Enqueue((i.Name, v, ToDictionary(tags))));
        listener.SetMeasurementEventCallback<double>((i, v, tags, _) => measurements.Enqueue((i.Name, v, ToDictionary(tags))));
        listener.Start();

        await StressAsync(pool, operations: 2_000);

        FakeConnection[] held = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => pool.RentAsync(CancellationToken.None).AsTask())
        );
        Task<FakeConnection>[] timedOut =
        [
            .. Enumerable.Range(0, 3).Select(_ => pool.RentAsync(CancellationToken.None).AsTask()),
        ];
        time.Advance(TimeSpan.FromSeconds(5));
        foreach (Task<FakeConnection> rent in timedOut)
        {
            await Assert.ThrowsAsync<DatabaseTimeoutException>(() => rent);
        }

        Task<FakeConnection> waited = pool.RentAsync(CancellationToken.None).AsTask();
        time.Advance(TimeSpan.FromSeconds(2));
        pool.Return(held[0]);
        held[0] = await waited;
        foreach (FakeConnection connection in held)
        {
            pool.Return(connection);
        }

        listener.RecordObservableInstruments();
        (string Instrument, double Value, Dictionary<string, object?> Tags)[] all = [.. measurements];

        Assert.Equal("s", waitUnit);
        Assert.All(all, m => Assert.Equal(PoolName, m.Tags["db.client.connection.pool.name"]));
        Assert.Equal(3, all.Where(m => m.Instrument == "db.client.connection.timeouts").Sum(m => m.Value));
        Assert.Contains(all, m => m.Instrument == "db.client.connection.wait_time" && m.Value == 2.0);
        Assert.Equal(0, Single(all, "db.client.connection.count", "used"));
        Assert.InRange(Single(all, "db.client.connection.count", "idle"), 1, 4);
        Assert.Equal(0, Single(all, "db.client.connection.pending_requests", null));

        static double Single(
            (string Instrument, double Value, Dictionary<string, object?> Tags)[] all,
            string instrument,
            string? state
        ) =>
            Assert
                .Single(
                    all,
                    m =>
                        m.Instrument == instrument
                        && (
                            state is null
                            || (m.Tags.TryGetValue("db.client.connection.state", out object? s) && (string?)s == state)
                        )
                )
                .Value;
    }

    [Fact]
    public async Task Disposal()
    {
        var driver = new FakeDriver();
        var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions(PoolName, MaximumSize: 2), driver);
        bool meterDisposed = false;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, pool.Meter))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.MeasurementsCompleted = (instrument, _) =>
        {
            if (ReferenceEquals(instrument.Meter, pool.Meter))
            {
                meterDisposed = true;
            }
        };
        listener.Start();

        FakeConnection first = await pool.RentAsync(CancellationToken.None);
        FakeConnection second = await pool.RentAsync(CancellationToken.None);
        Task<FakeConnection> waiter = pool.RentAsync(CancellationToken.None).AsTask();
        Assert.False(waiter.IsCompleted);

        await pool.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiter);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pool.RentAsync(CancellationToken.None).AsTask());
        Assert.False(first.Closed);
        pool.Return(first);
        pool.Return(second);
        Assert.True(first.Closed);
        Assert.True(second.Closed);
        Assert.Equal(0, driver.Open);
        Assert.True(meterDisposed);

        var withIdle = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions(PoolName, MaximumSize: 2), driver);
        FakeConnection pooled = await withIdle.RentAsync(CancellationToken.None);
        withIdle.Return(pooled);
        await withIdle.DisposeAsync();
        Assert.True(pooled.Closed);
        Assert.Equal(0, driver.Open);
    }

    [Theory]
    [InlineData("eviction")]
    [InlineData("reset then close")]
    [InlineData("pruning")]
    public async Task Disposal_awaits_background_closes(string path)
    {
        var time = new ManualClock();
        var driver = new FakeDriver { CloseGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions(PoolName, MaximumSize: 2, Time: time), driver);
        FakeConnection connection = await pool.RentAsync(CancellationToken.None);
        Task disposal;
        if (path == "pruning")
        {
            pool.Return(connection);
            Assert.Equal(1, pool.Idle);
            // Past the default 300 s idle lifetime: the pruning timer closes it in the background.
            time.Advance(TimeSpan.FromSeconds(320));
            disposal = pool.DisposeAsync().AsTask();
        }
        else if (path == "eviction")
        {
            connection.Broken = true;
            pool.Return(connection);
            disposal = pool.DisposeAsync().AsTask();
        }
        else
        {
            driver.ResetGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.Idle = false;
            pool.Return(connection);
            disposal = pool.DisposeAsync().AsTask();
            driver.ResetGate.SetResult();
            Assert.True(SpinWait.SpinUntil(() => connection.Idle, TimeSpan.FromSeconds(5)));
        }

        Assert.Equal(0, pool.Idle);
        await Task.Delay(200);
        Assert.False(disposal.IsCompleted);
        Assert.Equal(1, driver.Open);

        driver.CloseGate.SetResult();
        await disposal.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(connection.Closed);
        Assert.Equal(0, driver.Open);
        Assert.Equal(0, pool.Open);
    }

    [Fact]
    public async Task Pool_events_are_logged_without_secrets()
    {
        var logger = new CapturingLogger();
        var time = new ManualClock();
        var driver = new FakeDriver();
        await using (
            var pool = new ConnectionPool<FakeConnection>(
                new ConnectionPoolOptions(
                    PoolName,
                    MaximumSize: 1,
                    IdleLifetime: TimeSpan.FromSeconds(30),
                    WaitTimeout: TimeSpan.FromSeconds(1),
                    Logger: logger,
                    Time: time
                ),
                driver
            )
        )
        {
            FakeConnection broken = await pool.RentAsync(CancellationToken.None);
            broken.Broken = true;
            pool.Return(broken);

            FakeConnection held = await pool.RentAsync(CancellationToken.None);
            Task<FakeConnection> waiting = pool.RentAsync(CancellationToken.None).AsTask();
            time.Advance(TimeSpan.FromSeconds(1));
            await Assert.ThrowsAsync<DatabaseTimeoutException>(() => waiting);
            pool.Return(held);
            time.Advance(TimeSpan.FromSeconds(40));
        }

        string[] lines = [.. logger.Lines.Select(l => l.Text)];
        Assert.Contains(lines, l => l.StartsWith("Opened a pooled connection", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("Closed a pooled connection", StringComparison.Ordinal));
        Assert.Contains(
            lines,
            l =>
                l.StartsWith("Evicted a pooled connection", StringComparison.Ordinal)
                && l.Contains("the fake socket broke", StringComparison.Ordinal)
        );
        Assert.Contains(lines, l => l.StartsWith("The pool had no free connection", StringComparison.Ordinal));
        Assert.All(lines, l => Assert.Contains(PoolName, l, StringComparison.Ordinal));
        Assert.All(lines, l => Assert.DoesNotContain(FakeDriver.Secret, l, StringComparison.Ordinal));
    }

    private static async Task StressAsync(ConnectionPool<FakeConnection> pool, int operations)
    {
        await Task.WhenAll(
            Enumerable
                .Range(0, 16)
                .Select(_ =>
                    Task.Run(async () =>
                    {
                        for (int i = 0; i < operations; i++)
                        {
                            FakeConnection connection = await pool.RentAsync(CancellationToken.None);
                            Assert.Equal(0, Interlocked.Exchange(ref connection.Held, 1));
                            Assert.False(connection.Closed);
                            await Task.Yield();
                            Interlocked.Exchange(ref connection.Held, 0);
                            pool.Return(connection);
                        }
                    })
                )
        );
    }

    private static Dictionary<string, object?> ToDictionary(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var result = new Dictionary<string, object?>();
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            result[tag.Key] = tag.Value;
        }

        return result;
    }

    private readonly record struct LogLine(LogLevel Level, string Text);

    private sealed class CapturingLogger : ISimpleLogger
    {
        private readonly List<LogLine> _lines = [];

        public string CategoryName => "test";

        public IReadOnlyList<LogLine> Lines
        {
            get
            {
                lock (_lines)
                {
                    return [.. _lines];
                }
            }
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Add(level, message);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Add(level, message);

        public void Log(LogEvent logEvent) => Add(logEvent.Level, logEvent.RenderedMessage);

        private void Add(LogLevel level, string message)
        {
            lock (_lines)
            {
                _lines.Add(new LogLine(level, message));
            }
        }
    }
}
