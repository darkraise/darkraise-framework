#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Pooling
{
    // Streams rows for longer than any test runs: a set-returning function in the target list is not materialized.
    private const string Endless = "SELECT generate_series(1, 1000000000)";

    // The idle rule's cases (architecture §3.9, A15) on a pool of one connection, so each next command runs on the
    // connection the case left behind, unless the case broke it; each must see only its own marker.
    public static async Task Idle_rule_cases(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        options.MaximumPoolSize = 1;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = new StrongBox<bool>();
        // The sixth case holds its timeout's cancel until the command has ended; the hook passes every other cancel.
        options.BeforeCancelSend = _ => Volatile.Read(ref hold.Value) ? done.Task : Task.CompletedTask;
        await using var source = new PostgresSource(options);
        int marker = 100;

        // 1. The caller's token cancelled in the middle of a result.
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            RowReader reader = await connection.CreateCommand(Endless).ExecuteReaderAsync(token.Token).ConfigureAwait(false);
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

        await MarkerAsync(source, ++marker, cancellation).ConfigureAwait(false);

        // 2. The command timeout in the middle of a result: the rows before 2000 arrive, then the server sleeps.
        connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand command = connection.CreateCommand(
                "SELECT x FROM generate_series(1, 4000) x WHERE x < 2000 OR pg_sleep(30) IS NOT NULL"
            );
            command.Timeout = TimeSpan.FromSeconds(1);
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                await Check
                    .ThrowsAsync<DatabaseTimeoutException>(
                        () => ReadAllAsync(reader, cancellation),
                        "a result the server stalls in"
                    )
                    .ConfigureAwait(false);
            }
        }

        await MarkerAsync(source, ++marker, cancellation).ConfigureAwait(false);

        // 3. The connection disposed with its reader unread; the pool drains it, and the reader is closed with it.
        RowReader abandoned;
        connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            abandoned = await connection
                .CreateCommand("SELECT generate_series(1, 1000)")
                .ExecuteReaderAsync(cancellation)
                .ConfigureAwait(false);
            Check.True(await abandoned.ReadAsync(cancellation).ConfigureAwait(false), "a first row of the abandoned reader");
        }

        await Check
            .ThrowsAsync<ObjectDisposedException>(
                () => abandoned.ReadAsync(cancellation).AsTask(),
                "the abandoned reader after its connection returned"
            )
            .ConfigureAwait(false);
        await MarkerAsync(source, ++marker, cancellation).ConfigureAwait(false);

        // 4. The connection disposed inside a transaction: it is rolled back, so the next renter is outside it.
        connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellation).ConfigureAwait(false);
            Check.Equal(
                "serializable",
                await TextAsync(connection, "SELECT current_setting('transaction_isolation')", cancellation)
                    .ConfigureAwait(false),
                "the isolation inside the transaction"
            );
        }

        connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            Check.Equal(
                "read committed",
                await TextAsync(connection, "SELECT current_setting('transaction_isolation')", cancellation)
                    .ConfigureAwait(false),
                "the isolation after the return"
            );
        }

        await MarkerAsync(source, ++marker, cancellation).ConfigureAwait(false);

        // 5. A reader disposed early, then a command in the same transaction: the rest of a small result is drained.
        connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                await ReadOneAsync(connection, "SELECT generate_series(1, 1000)", cancellation).ConfigureAwait(false);
                Check.Equal(
                    ++marker,
                    await MarkerOnAsync(connection, marker, cancellation).ConfigureAwait(false),
                    "the marker in the transaction"
                );
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
        }

        await MarkerAsync(source, ++marker, cancellation).ConfigureAwait(false);

        // 5, over the cap: the reader's rest exceeds MaxDrainBytes, so it is cancelled, which aborts the transaction (25P02)
        // or, if the cancel came too late, breaks the connection; the next command never reads another command's rows.
        PostgresSourceOptions capped = PostgresServers.Options(server);
        capped.MaximumPoolSize = 1;
        capped.Limits = new DatabaseLimits { MaxDrainBytes = 64 * 1024 };
        await using (var cappedSource = new PostgresSource(capped))
        {
            connection = await cappedSource.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseTransaction transaction = await connection
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    await ReadOneAsync(connection, Endless, cancellation).ConfigureAwait(false);
                    string outcome;
                    try
                    {
                        await MarkerOnAsync(connection, ++marker, cancellation).ConfigureAwait(false);
                        outcome = "the marker";
                    }
                    catch (DatabaseServerException e)
                    {
                        outcome = e.SqlState;
                    }
                    catch (DatabaseConnectionException)
                    {
                        outcome = "broken";
                    }

                    Check.True(outcome is "25P02" or "broken", $"the command after the over-cap reader saw {outcome}");
                }
            }

            await MarkerAsync(cappedSource, ++marker, cancellation).ConfigureAwait(false);
        }

        // 6. The timeout's cancel held until the command's ReadyForQuery was read: the command returns its result, its
        // connection is closed, and the late cancel can hit no later command.
        Volatile.Write(ref hold.Value, true);
        try
        {
            connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseCommand sleep = connection.CreateCommand("SELECT 7 FROM pg_sleep(1.5)");
                sleep.Timeout = TimeSpan.FromSeconds(1);
                Check.Equal(
                    1L,
                    await sleep.ExecuteAsync(cancellation).ConfigureAwait(false),
                    "the row the slow command returned"
                );
            }
        }
        finally
        {
            done.TrySetResult();
            Volatile.Write(ref hold.Value, false);
        }

        for (int i = 0; i < 3; i++)
        {
            await MarkerAsync(source, ++marker, cancellation).ConfigureAwait(false);
        }
    }

    // Sixteen tasks share a pool of four for 2,000 operations each (A16): every result is the task's own, the server
    // never sees more than four of the pool's sessions, and the pool ends idle.
    public static async Task Concurrent_stress(DatabaseServer server, CancellationToken cancellation)
    {
        string application = "drt_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        PostgresSourceOptions options = PostgresServers.Options(server);
        options.MaximumPoolSize = 4;
        options.ApplicationName = application;
        PostgresSourceOptions observing = PostgresServers.Options(server);
        observing.Pooling = false;
        await using var source = new PostgresSource(options);
        await using var observer = new PostgresSource(observing);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task<int> watch = WatchSessionsAsync(observer, application, stop.Token);
        try
        {
            Task[] workers = new Task[16];
            for (int t = 0; t < workers.Length; t++)
            {
                int task = t;
                workers[t] = Task.Run(
                    async () =>
                    {
                        for (int i = 0; i < 2000; i++)
                        {
                            int value = task * 100_000 + i;
                            DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
                            await using (connection.ConfigureAwait(false))
                            {
                                DatabaseCommand command = connection.CreateCommand("SELECT $1::int4 + 1");
                                command.Parameters.Add(value);
                                Check.Equal(
                                    value + 1,
                                    await IntAsync(command, cancellation).ConfigureAwait(false),
                                    "a task's own result"
                                );
                            }
                        }
                    },
                    cancellation
                );
            }

            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            // A worker's failure leaves the block before the watch is awaited, so the watch would still be querying
            // when the sources are disposed.
            await ((Task)watch).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        int most = await watch.ConfigureAwait(false);
        Check.True(most <= 4, $"the server saw {most} of the pool's sessions at once");
        Check.True(source.Pool is { InUse: 0, Waiting: 0, Open: <= 4 } pool && pool.Idle == pool.Open, "the pool ends idle");
    }

    // A changed setting does not reach the next renter, and the connection's prepared statements survive the reset (A18);
    // a session advisory lock is held while the connection is idle and freed by its next use (A32, spec §3.4).
    public static async Task Reset_and_advisory_lock(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        options.MaximumPoolSize = 1;
        PostgresSourceOptions observing = PostgresServers.Options(server);
        observing.Pooling = false;
        long key = BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8));
        await using var source = new PostgresSource(options);
        await using var observer = new PostgresSource(observing);

        string path;
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            path = await TextAsync(connection, "SHOW search_path", cancellation).ConfigureAwait(false);
            await connection.CreateCommand("SET search_path = pg_catalog").ExecuteAsync(cancellation).ConfigureAwait(false);
            // Prepared on its second execution (Auto Prepare Min Usages 2).
            for (int i = 0; i < 2; i++)
            {
                Check.Equal(
                    42,
                    await IntAsync(connection.CreateCommand("SELECT 42"), cancellation).ConfigureAwait(false),
                    "SELECT 42"
                );
            }

            DatabaseCommand lockCommand = connection.CreateCommand("SELECT 1 FROM pg_advisory_lock($1)");
            lockCommand.Parameters.Add(key);
            await lockCommand.ExecuteAsync(cancellation).ConfigureAwait(false);
        }

        Check.True(path != "pg_catalog", "the default search_path differs from the one set");
        Check.True(
            !await TryLockAsync(observer, key, cancellation).ConfigureAwait(false),
            "the lock while the connection is idle"
        );

        connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            Check.Equal(
                path,
                await TextAsync(connection, "SHOW search_path", cancellation).ConfigureAwait(false),
                "search_path after the return"
            );
            Check.Equal(
                1,
                await IntAsync(
                        connection.CreateCommand(
                            "SELECT count(*)::int4 FROM pg_prepared_statements WHERE statement = 'SELECT 42'"
                        ),
                        cancellation
                    )
                    .ConfigureAwait(false),
                "SELECT 42 still prepared after the reset"
            );
        }

        Check.True(
            await TryLockAsync(observer, key, cancellation).ConfigureAwait(false),
            "the lock after the connection's next use"
        );
    }

    // The most sessions of the application the server listed at once, sampled until the token ends the watch.
    private static async Task<int> WatchSessionsAsync(PostgresSource observer, string application, CancellationToken stop)
    {
        int most = 0;
        DatabaseConnection connection = await observer.OpenConnectionAsync(stop).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            while (!stop.IsCancellationRequested)
            {
                DatabaseCommand count = connection.CreateCommand(
                    "SELECT count(*)::int4 FROM pg_stat_activity WHERE application_name = $1"
                );
                count.Parameters.Add(application);
                try
                {
                    most = Math.Max(most, await IntAsync(count, stop).ConfigureAwait(false));
                    await Task.Delay(TimeSpan.FromMilliseconds(20), stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        return most;
    }

    // Takes and at once releases the lock on a connection of its own; false when another session holds it.
    private static async Task<bool> TryLockAsync(PostgresSource observer, long key, CancellationToken cancellation)
    {
        DatabaseConnection connection = await observer.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand command = connection.CreateCommand("SELECT pg_try_advisory_lock($1) AND pg_advisory_unlock($1)");
            command.Parameters.Add(key);
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a row");
                return reader.GetBoolean(0);
            }
        }
    }

    private static async Task MarkerAsync(PostgresSource source, int marker, CancellationToken cancellation)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            Check.Equal(marker, await MarkerOnAsync(connection, marker, cancellation).ConfigureAwait(false), "the marker");
        }
    }

    // Reads every row of every result, so a leftover answer of an earlier command would show as an extra row or result.
    private static async Task<int> MarkerOnAsync(DatabaseConnection connection, int marker, CancellationToken cancellation)
    {
        DatabaseCommand command = connection.CreateCommand("SELECT $1::int4");
        command.Parameters.Add(marker);
        return await IntAsync(command, cancellation).ConfigureAwait(false);
    }

    private static async Task<int> IntAsync(DatabaseCommand command, CancellationToken cancellation)
    {
        RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a row");
            int value = reader.GetInt32(0);
            Check.True(!await reader.ReadAsync(cancellation).ConfigureAwait(false), "exactly one row");
            Check.True(!await reader.NextResultAsync(cancellation).ConfigureAwait(false), "exactly one result");
            return value;
        }
    }

    private static async Task<string> TextAsync(DatabaseConnection connection, string sql, CancellationToken cancellation)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a row");
            return reader.GetString(0);
        }
    }

    // Reads the first row and disposes the reader early.
    private static async Task ReadOneAsync(DatabaseConnection connection, string sql, CancellationToken cancellation)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a first row");
        }
    }

    private static async Task ReadAllAsync(RowReader reader, CancellationToken cancellation)
    {
        while (await reader.ReadAsync(cancellation).ConfigureAwait(false)) { }
    }
}
#endif
