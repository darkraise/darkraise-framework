#if DATA_DRIVER_MYSQL
using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Pooling
{
    // A16: the idle rule's cases (architecture §3.9) on a pool of one connection, so each next command runs on the
    // connection the case left behind unless the case broke it; each must see only its own marker, never a 1317.
    public static async Task Mysql_pooling_idle_rule_cases(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string rows = $"pool_rows_{suffix}";
        string one = $"pool_one_{suffix}";
        // A cross join streams its rows as it produces them, for longer than any test runs.
        string endless = $"SELECT a.n FROM {rows} a, {rows} b, {rows} c";
        // About 100 KB of rows, flushed to the client, then a sleep of 10 s for each later row: killable (§3.4).
        string stalling = $"SELECT n, REPEAT('x', 1000) FROM {rows} WHERE n < 100 OR SLEEP(10) = 0";
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.MaximumPoolSize = 1;
        options.CancellationTimeout = TimeSpan.FromSeconds(1);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = new StrongBox<bool>();
        // The sixth case holds its timeout's kill until the command's result was read; every other kill passes.
        options.BeforeKillForTest = () => Volatile.Read(ref hold.Value) ? new ValueTask(done.Task) : ValueTask.CompletedTask;
        await using var source = new MySqlSource(options);
        await SetUpAsync(
                server,
                $"CREATE TABLE {one} (a INT); INSERT INTO {one} VALUES (1); CREATE TABLE {rows} (n INT PRIMARY KEY); INSERT INTO {rows} WITH RECURSIVE s(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM s WHERE n < 1000) SELECT n FROM s",
                cancellationToken
            )
            .ConfigureAwait(false);
        try
        {
            int marker = 100;

            // 1. The caller's token cancelled in the middle of a result.
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                RowReader reader = await connection.CreateCommand(endless).ExecuteReaderAsync(token.Token).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    Check.True(await reader.ReadAsync(token.Token).ConfigureAwait(false), "a first row before the cancel");
                    await token.CancelAsync().ConfigureAwait(false);
                    await Check
                        .ThrowsAsync<OperationCanceledException>(
                            () => ReadAllAsync(reader, token.Token),
                            "reading on after the cancel"
                        )
                        .ConfigureAwait(false);
                }
            }

            await MarkerAsync(source, ++marker, cancellationToken).ConfigureAwait(false);

            // 2. The command timeout in the middle of a result: wide rows below 100 arrive (MySQL holds a result in its
            // 16 KB network buffer until it fills), then the server sleeps.
            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseCommand command = connection.CreateCommand(stalling);
                command.Timeout = TimeSpan.FromSeconds(1);
                int read = 0;
                await Check
                    .ThrowsAsync<DatabaseTimeoutException>(
                        async () =>
                        {
                            RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                            await using (reader.ConfigureAwait(false))
                            {
                                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                                {
                                    read++;
                                }
                            }
                        },
                        "a result the server stalls in"
                    )
                    .ConfigureAwait(false);
                Check.True(read > 0, "rows arrived before the stall");
            }

            await MarkerAsync(source, ++marker, cancellationToken).ConfigureAwait(false);

            // 3. The connection disposed with its reader unread: a small rest is drained, and the reader closed with it.
            RowReader abandoned;
            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                abandoned = await connection
                    .CreateCommand($"SELECT n FROM {rows}")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                Check.True(
                    await abandoned.ReadAsync(cancellationToken).ConfigureAwait(false),
                    "a first row of the abandoned reader"
                );
            }

            await Check
                .ThrowsAsync<ObjectDisposedException>(
                    () => abandoned.ReadAsync(cancellationToken).AsTask(),
                    "the abandoned reader after its connection returned"
                )
                .ConfigureAwait(false);
            await MarkerAsync(source, ++marker, cancellationToken).ConfigureAwait(false);

            // 3, a running query of the killable form: the drain at return outlasts the Cancellation Timeout, so the query
            // is killed and its 1317 read at return; the connection stays in the pool.
            MySqlConnection? running = null;
            var clock = Stopwatch.StartNew();
            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                running = MySqlServers.Session(connection);
                await connection.CreateCommand(stalling).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            }

            Check.True(clock.Elapsed < TimeSpan.FromSeconds(6), $"the return kills the running query: {clock.Elapsed}");
            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                Check.True(
                    ReferenceEquals(running, MySqlServers.Session(connection)),
                    "the killed query's connection stays pooled"
                );
                Check.Equal(
                    ++marker,
                    await MarkerOnAsync(connection, marker, cancellationToken).ConfigureAwait(false),
                    "the marker after the kill"
                );
            }

            // 4. The connection disposed inside a transaction: it is rolled back at return and autocommit restored.
            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
                await connection
                    .CreateCommand($"INSERT INTO {rows} VALUES (-1)")
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                Check.Equal(
                    0L,
                    await ScalarAsync(connection.CreateCommand($"SELECT COUNT(*) FROM {rows} WHERE n = -1"), cancellationToken)
                        .ConfigureAwait(false),
                    "the returned transaction's row"
                );
                Check.Equal(
                    1L,
                    await ScalarAsync(connection.CreateCommand("SELECT @@autocommit"), cancellationToken).ConfigureAwait(false),
                    "autocommit after the return"
                );
            }

            await MarkerAsync(source, ++marker, cancellationToken).ConfigureAwait(false);

            // 5. A reader disposed early, then a command in the same transaction: the rest of a small result is drained.
            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseTransaction transaction = await connection
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    await ReadOneAsync(connection, $"SELECT n FROM {rows}", cancellationToken).ConfigureAwait(false);
                    Check.Equal(
                        ++marker,
                        await MarkerOnAsync(connection, marker, cancellationToken).ConfigureAwait(false),
                        "the marker in the transaction"
                    );
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            await MarkerAsync(source, ++marker, cancellationToken).ConfigureAwait(false);

            // 5, over the cap: the reader's rest exceeds MaxDrainBytes, so its dispose breaks the connection; the command
            // after it fails, and the next rent gets a new connection.
            MySqlSourceOptions capped = MySqlServers.Options(server);
            capped.MaximumPoolSize = 1;
            capped.Limits = new DatabaseLimits { MaxDrainBytes = 64 * 1024 };
            await using (var cappedSource = new MySqlSource(capped))
            {
                connection = await cappedSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (connection.ConfigureAwait(false))
                {
                    DatabaseTransaction transaction = await connection
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                        .ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        await ReadOneAsync(connection, endless, cancellationToken).ConfigureAwait(false);
                        await Check
                            .ThrowsAsync<DatabaseConnectionException>(
                                () => MarkerOnAsync(connection, ++marker, cancellationToken),
                                "the command after the over-cap reader"
                            )
                            .ConfigureAwait(false);
                    }
                }

                await MarkerAsync(cappedSource, ++marker, cancellationToken).ConfigureAwait(false);
            }

            // 6. The timeout's kill held until the command's result was read: the command returns its row, its connection
            // is closed, and the late kill can reach no later command.
            MySqlConnection? slow = null;
            Volatile.Write(ref hold.Value, true);
            try
            {
                connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (connection.ConfigureAwait(false))
                {
                    slow = MySqlServers.Session(connection);
                    DatabaseCommand sleep = connection.CreateCommand($"SELECT 7 FROM {one} WHERE SLEEP(1.5) = 0");
                    sleep.Timeout = TimeSpan.FromSeconds(1);
                    Check.Equal(
                        7L,
                        await ScalarAsync(sleep, cancellationToken).ConfigureAwait(false),
                        "the row the slow command returned"
                    );
                }
            }
            finally
            {
                done.TrySetResult();
                Volatile.Write(ref hold.Value, false);
            }

            connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                Check.True(
                    !ReferenceEquals(slow, MySqlServers.Session(connection)),
                    "the connection a late kill could reach left the pool"
                );
            }

            for (int i = 0; i < 3; i++)
            {
                await MarkerAsync(source, ++marker, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            await SetUpAsync(server, $"DROP TABLE IF EXISTS {one}, {rows}", CancellationToken.None).ConfigureAwait(false);
        }
    }

    // A17 and A30: sixteen tasks share a pool of four for 2,000 operations; every result is the task's own, the pool
    // never holds more than four connections, and it ends idle, which its four instruments report.
    public static async Task Mysql_pooling_stress(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.MaximumPoolSize = 4;
        var evictions = new EvictionCounter();
        options.Logger = evictions;
        await using var source = new MySqlSource(options);
        var measurements = new ConcurrentQueue<(string Instrument, double Value, string? State)>();
        var published = new ConcurrentQueue<string>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, source.Pool!.Meter))
            {
                published.Enqueue(instrument.Name);
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((i, v, tags, _) => measurements.Enqueue(Measured(i, v, tags)));
        listener.SetMeasurementEventCallback<double>((i, v, tags, _) => measurements.Enqueue(Measured(i, v, tags)));
        listener.Start();

        int correct = 0;
        int most = 0;
        Task[] workers =
        [
            .. Enumerable
                .Range(0, 16)
                .Select(task =>
                    Task.Run(
                        async () =>
                        {
                            for (int op = 0; op < 125; op++)
                            {
                                long input = task * 1000 + op;
                                DatabaseConnection connection = await source
                                    .OpenConnectionAsync(cancellationToken)
                                    .ConfigureAwait(false);
                                await using (connection.ConfigureAwait(false))
                                {
                                    int open = source.Pool!.Open;
                                    int seen;
                                    while (
                                        open > (seen = Volatile.Read(ref most))
                                        && Interlocked.CompareExchange(ref most, open, seen) != seen
                                    ) { }

                                    DatabaseCommand command = connection.CreateCommand("SELECT ? * 2");
                                    command.Parameters.Add(input);
                                    Check.Equal(
                                        input * 2,
                                        await ScalarAsync(command, cancellationToken).ConfigureAwait(false),
                                        "a task's own result"
                                    );
                                    Interlocked.Increment(ref correct);
                                }
                            }
                        },
                        cancellationToken
                    )
                ),
        ];
        await Task.WhenAll(workers).ConfigureAwait(false);

        Check.Equal(2000, correct, "the operations that saw their own result");
        Check.True(most is >= 1 and <= 4, $"the pool held {most} connections at most");
        Check.True(source.Pool is { InUse: 0, Waiting: 0, Open: <= 4 } pool && pool.Idle == pool.Open, "the pool ends idle");
        Check.Equal(0, evictions.Count, "connections evicted, each one a connection wrongly judged not idle");

        listener.RecordObservableInstruments();
        (string Instrument, double Value, string? State)[] last = [.. measurements];
        double Latest(string instrument, string? state) => last.Last(m => m.Instrument == instrument && m.State == state).Value;
        Check.Equal(0.0, Latest("db.client.connection.count", "used"), "used connections at the end");
        Check.True(Latest("db.client.connection.count", "idle") is >= 0 and <= 4, "idle connections at the end");
        Check.Equal(0.0, Latest("db.client.connection.pending_requests", null), "pending requests at the end");
        foreach (
            string instrument in (string[])
                [
                    "db.client.connection.count",
                    "db.client.connection.pending_requests",
                    "db.client.connection.timeouts",
                    "db.client.connection.wait_time",
                ]
        )
        {
            Check.True(published.Contains(instrument), $"the pool publishes {instrument}");
        }

        Check.True(last.Any(m => m.Instrument == "db.client.connection.wait_time"), "the rents recorded their wait");
    }

    // A18: a rent that outwaits the Connect Timeout names the pool's server, database, maximum size, connections in use
    // and waiters; idle connections past the idle lifetime close down to the minimum size.
    public static async Task Mysql_pooling_rent_timeout_and_pruning(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        MySqlSourceOptions waiting = MySqlServers.Options(server);
        waiting.MaximumPoolSize = 1;
        waiting.ConnectTimeout = TimeSpan.FromSeconds(1);
        await using (var source = new MySqlSource(waiting))
        {
            DatabaseConnection held = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (held.ConfigureAwait(false))
            {
                DatabaseTimeoutException timeout = await Check
                    .ThrowsAsync<DatabaseTimeoutException>(
                        async () => await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false),
                        "a rent while the only connection is held"
                    )
                    .ConfigureAwait(false);
                foreach (
                    string part in (string[])
                        [$"{server.Host}:{server.Port}/{server.Database}", "maximum size 1", "1 in use", "1 waiting"]
                )
                {
                    Check.True(
                        timeout.Message.Contains(part, StringComparison.Ordinal),
                        $"the timeout names {part}: {timeout.Message}"
                    );
                }
            }
        }

        MySqlSourceOptions pruned = MySqlServers.Options(server);
        pruned.MinimumPoolSize = 1;
        pruned.MaximumPoolSize = 3;
        pruned.ConnectionIdleTimeout = TimeSpan.FromSeconds(1);
        pruned.ConnectionPruningInterval = TimeSpan.FromSeconds(1);
        await using (var source = new MySqlSource(pruned))
        {
            DatabaseConnection[] rented = new DatabaseConnection[3];
            for (int i = 0; i < rented.Length; i++)
            {
                rented[i] = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            }

            foreach (DatabaseConnection connection in rented)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            Check.Equal(3, source.Pool!.Idle, "the returned connections are idle");
            var clock = Stopwatch.StartNew();
            while (source.Pool.Open > 1 && clock.Elapsed < TimeSpan.FromSeconds(15))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }

            Check.Equal(1, source.Pool.Open, "the connections left after pruning");
            Check.Equal(1, source.Pool.Idle, "the idle connection kept at the minimum");
        }
    }

    // Counts the pool's eviction lines.
    private sealed class EvictionCounter : ISimpleLogger
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public string CategoryName => "pooling";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Note(message);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Note(message);

        public void Log(LogEvent logEvent) => Note(logEvent.RenderedMessage);

        private void Note(string message)
        {
            if (message.StartsWith("Evicted", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _count);
            }
        }
    }

    private static (string Instrument, double Value, string? State) Measured(
        Instrument instrument,
        double value,
        ReadOnlySpan<KeyValuePair<string, object?>> tags
    )
    {
        string? state = null;
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            if (tag.Key == "db.client.connection.state")
            {
                state = tag.Value as string;
            }
        }

        return (instrument.Name, value, state);
    }

    private static async Task SetUpAsync(DatabaseServer server, string sql, CancellationToken cancellationToken)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection.ExecuteScriptAsync(sql, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ReadAllAsync(RowReader reader, CancellationToken cancellationToken)
    {
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
    }

    // Reads one row and disposes the reader with the rest unread.
    private static async Task ReadOneAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"a first row of {sql}");
        }
    }

    private static async Task MarkerAsync(MySqlSource source, int marker, CancellationToken cancellationToken)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            Check.Equal(
                marker,
                await MarkerOnAsync(connection, marker, cancellationToken).ConfigureAwait(false),
                $"marker {marker}"
            );
        }
    }

    private static async Task<int> MarkerOnAsync(DatabaseConnection connection, int marker, CancellationToken cancellationToken)
    {
        DatabaseCommand command = connection.CreateCommand("SELECT ?");
        command.Parameters.Add((long)marker);
        return (int)await ScalarAsync(command, cancellationToken).ConfigureAwait(false);
    }

    // The single row's first column; a second row fails the check, so a stray earlier result would show.
    private static async Task<long> ScalarAsync(DatabaseCommand command, CancellationToken cancellationToken)
    {
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the query returns a row");
            long value = reader.GetInt64(0);
            Check.True(!await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the query returns one row");
            return value;
        }
    }
}
#endif
