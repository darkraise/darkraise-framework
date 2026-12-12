#if DATA_DRIVER_SQLSERVER
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Pooling
{
    private const string SessionState =
        "SELECT CAST(OBJECT_ID('tempdb..#t') AS int), @@LANGUAGE, DB_NAME(), @@OPTIONS, "
        + "(SELECT CAST(transaction_isolation_level AS int) FROM sys.dm_exec_sessions WHERE session_id = @@SPID)";

    // A21: two parameterless commands of one rent share the session (#t and the language); after a return and a rent of
    // the same connection, the reset has dropped #t, restored the login's language, database and @@OPTIONS, and released
    // the session application lock; it keeps the isolation level a raw SET TRANSACTION ISOLATION LEVEL set.
    public static async Task Sqlserver_pooling_session_restored(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.MaxPoolSize = 1;
        string resource = "drpool_" + Guid.NewGuid().ToString("N")[..12];
        await using var source = new SqlServerSource(options);
        SqlServerConnection physical;
        State login;
        DatabaseConnection first = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (first.ConfigureAwait(false))
        {
            physical = SqlServerServers.Session(first);
            login = await ReadStateAsync(first, cancellationToken).ConfigureAwait(false);
            Check.True(login.TempTable is null, "#t before the first command");
            await first
                .CreateCommand(
                    "CREATE TABLE #t (id int); SET LANGUAGE French; SET ANSI_NULLS OFF; "
                        + "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; "
                        + $"EXEC sp_getapplock @Resource = '{resource}', @LockMode = 'Exclusive', @LockOwner = 'Session'; USE master"
                )
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
            State changed = await ReadStateAsync(first, cancellationToken).ConfigureAwait(false);
            Check.True(changed.TempTable is not null, "#t in the rent's second command");
            Check.Equal("Français", changed.Language, "the language in the rent's second command");
            Check.Equal("master", changed.Database, "the database in the rent's second command");
            Check.True(changed.Options != login.Options, "@@OPTIONS changed by SET ANSI_NULLS OFF");
            Check.Equal(4, changed.Isolation, "the isolation level in the rent's second command (serializable)");
        }

        DatabaseConnection second = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (second.ConfigureAwait(false))
        {
            Check.True(ReferenceEquals(physical, SqlServerServers.Session(second)), "the second rent gets the same connection");
            State restored = await ReadStateAsync(second, cancellationToken).ConfigureAwait(false);
            Check.True(restored.TempTable is null, "#t after the reset");
            Check.Equal(login.Language, restored.Language, "the language after the reset");
            Check.Equal(login.Database, restored.Database, "the database after the reset");
            Check.Equal(login.Options, restored.Options, "@@OPTIONS after the reset");
            // SQL Server's RESETCONNECTION keeps a raw session-scope isolation level (ruling reset-isolation): the row pins
            // it, so a server that starts restoring the level turns the row red.
            Check.Equal(4, restored.Isolation, "the isolation level after the reset (kept: serializable)");
            Check.True(
                await TryLockAsync(server, resource, cancellationToken).ConfigureAwait(false),
                "the session application lock is free after the reset"
            );
        }
    }

    // A48: an idle pooled connection keeps the session application lock its session took until its next use, whose
    // reset releases it (the documented difference of spec §3.5).
    public static async Task Sqlserver_pooling_idle_holds_session_lock(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.MaxPoolSize = 1;
        string resource = "drpool_" + Guid.NewGuid().ToString("N")[..12];
        await using var source = new SqlServerSource(options);
        DatabaseConnection holder = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            await holder
                .CreateCommand($"EXEC sp_getapplock @Resource = '{resource}', @LockMode = 'Exclusive', @LockOwner = 'Session'")
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        Check.True(
            !await TryLockAsync(server, resource, cancellationToken).ConfigureAwait(false),
            "the lock is held while its connection is idle in the pool"
        );
        DatabaseConnection next = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (next.ConfigureAwait(false))
        {
            Check.Equal(
                1L,
                await ScalarAsync(next.CreateCommand("SELECT CAST(1 AS bigint)"), cancellationToken).ConfigureAwait(false),
                "the next use"
            );
        }

        Check.True(
            await TryLockAsync(server, resource, cancellationToken).ConfigureAwait(false),
            "the lock after the connection's next use"
        );
    }

    // A27: sixteen tasks renting and returning from a pool of at most four for 2,000 operations: each sees its own
    // result, never more than four connections open, the pool ends idle with no eviction, and the four counters end at
    // zero used, zero pending and at most four idle.
    public static async Task Sqlserver_pooling_stress(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.MaxPoolSize = 4;
        var evictions = new EvictionCounter();
        options.Logger = evictions;
        await using var source = new SqlServerSource(options);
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

                                    DatabaseCommand command = connection.CreateCommand("SELECT @p0 * 2");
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
    }

    // A28: a rent that outwaits the Connect Timeout names the pool's server, database, maximum size, connections in use
    // and waiters; idle connections past the idle lifetime close down to the minimum size.
    public static async Task Sqlserver_pooling_wait_timeout_and_pruning(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions waiting = SqlServerServers.Options(server);
        waiting.MaxPoolSize = 1;
        waiting.ConnectTimeout = TimeSpan.FromSeconds(1);
        await using (var source = new SqlServerSource(waiting))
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

        SqlServerSourceOptions pruned = SqlServerServers.Options(server);
        pruned.MinPoolSize = 1;
        pruned.MaxPoolSize = 3;
        pruned.ConnectionIdleTimeout = TimeSpan.FromSeconds(1);
        pruned.ConnectionPruningInterval = TimeSpan.FromSeconds(1);
        await using (var source = new SqlServerSource(pruned))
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

    private sealed record State(int? TempTable, string Language, string Database, int Options, int Isolation);

    private static async Task<State> ReadStateAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        RowReader reader = await connection
            .CreateCommand(SessionState)
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the session state's row");
            return new State(
                reader.IsNull(0) ? null : reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetInt32(4)
            );
        }
    }

    // Whether another session gets the session application lock at once; its session ends with the connection, which
    // releases the lock again.
    private static async Task<bool> TryLockAsync(DatabaseServer server, string resource, CancellationToken cancellationToken)
    {
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection other = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            long result = await ScalarAsync(
                    other.CreateCommand(
                        "DECLARE @r int; EXEC @r = sp_getapplock @Resource = '"
                            + resource
                            + "', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT CAST(@r AS bigint)"
                    ),
                    cancellationToken
                )
                .ConfigureAwait(false);
            return result >= 0;
        }
    }

    private static async Task<long> ScalarAsync(DatabaseCommand command, CancellationToken cancellationToken)
    {
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the scalar's row");
            return reader.GetInt64(0);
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
}
#endif
