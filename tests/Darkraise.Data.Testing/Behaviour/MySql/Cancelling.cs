#if DATA_DRIVER_MYSQL
using System.Data;
using System.Diagnostics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// The same-source checks run on unpooled connections until the pool driver exists; with it they rent the connection
// the cancelled command ran on (ledger ruling preflight-34).
public static class Cancelling
{
    // A15: a killable SLEEP ends in the timeout or the cancellation and leaves the connection usable; a bare SLEEP
    // completes despite the kill and its connection is closed behind it.
    public static async Task Mysql_cancelling_timeout_and_token(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string one = $"cancel_one_{Guid.NewGuid().ToString("N")[..12]}";
        string killable = $"SELECT 1 FROM {one} WHERE SLEEP(10) = 0";
        await using var source = new MySqlSource(MySqlServers.Options(server));
        DatabaseConnection setup = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (setup.ConfigureAwait(false))
        {
            await setup
                .ExecuteScriptAsync($"CREATE TABLE {one} (a INT); INSERT INTO {one} VALUES (1)", cancellationToken)
                .ConfigureAwait(false);
            try
            {
                DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (connection.ConfigureAwait(false))
                {
                    DatabaseCommand timed = connection.CreateCommand(killable);
                    timed.Timeout = TimeSpan.FromSeconds(1);
                    var clock = Stopwatch.StartNew();
                    DatabaseTimeoutException timeout = await Check
                        .ThrowsAsync<DatabaseTimeoutException>(
                            () => DrainAsync(timed, cancellationToken),
                            "a killable SLEEP(10) under a 1-second timeout"
                        )
                        .ConfigureAwait(false);
                    Check.True(
                        clock.Elapsed < TimeSpan.FromSeconds(8),
                        $"the timeout ends the command within 8 s: {clock.Elapsed}"
                    );
                    Check.True(!timeout.OutcomeUnknown && !timeout.IsTransient, "a 1317 timeout has a known outcome");
                    Check.Equal(
                        2L,
                        await NumberAsync(connection, "SELECT 2", cancellationToken).ConfigureAwait(false),
                        "the next command after the timeout"
                    );

                    using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    cancel.CancelAfter(TimeSpan.FromSeconds(1));
                    clock.Restart();
                    await Check
                        .ThrowsAsync<OperationCanceledException>(
                            () => DrainAsync(connection.CreateCommand(killable), cancel.Token),
                            "a killable SLEEP(10) whose token is cancelled after 1 s"
                        )
                        .ConfigureAwait(false);
                    Check.True(
                        clock.Elapsed < TimeSpan.FromSeconds(8),
                        $"the token ends the command within 8 s: {clock.Elapsed}"
                    );
                    Check.Equal(
                        3L,
                        await NumberAsync(connection, "SELECT 3", cancellationToken).ConfigureAwait(false),
                        "the next command after the token"
                    );
                }

                DatabaseConnection next = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (next.ConfigureAwait(false))
                {
                    Check.Equal(
                        4L,
                        await NumberAsync(next, "SELECT 4", cancellationToken).ConfigureAwait(false),
                        "a command on the source after the kills"
                    );
                }

                DatabaseConnection bare = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (bare.ConfigureAwait(false))
                {
                    DatabaseCommand sleep = bare.CreateCommand("SELECT SLEEP(10)");
                    sleep.Timeout = TimeSpan.FromSeconds(1);
                    var clock = Stopwatch.StartNew();
                    Check.Equal(
                        1L,
                        await ScalarAsync(sleep, cancellationToken).ConfigureAwait(false),
                        "a killed bare SELECT SLEEP(10) returns 1"
                    );
                    Check.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"the bare SLEEP ends at the kill: {clock.Elapsed}");
                    await Check
                        .ThrowsAsync<DatabaseConnectionException>(
                            () => bare.CreateCommand("SELECT 5").ExecuteAsync(cancellationToken).AsTask(),
                            "a command on the connection closed behind the completed SLEEP"
                        )
                        .ConfigureAwait(false);
                }

                DatabaseConnection after = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (after.ConfigureAwait(false))
                {
                    Check.Equal(
                        6L,
                        await NumberAsync(after, "SELECT 6", cancellationToken).ConfigureAwait(false),
                        "a command on the source after the bare SLEEP"
                    );
                }
            }
            finally
            {
                await setup.ExecuteScriptAsync($"DROP TABLE IF EXISTS {one}", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // A44: a batch's killed statement is followed by its later answers when they come in time, rolling the wrap back or
    // marking an explicit transaction interrupted; when a later statement outlasts the Cancellation Timeout the
    // connection breaks and nothing of the batch is committed.
    public static async Task Mysql_cancelling_batch_timeouts(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string one = $"cancel_one_{suffix}";
        string table = $"cancel_rows_{suffix}";
        string sleeper = $"INSERT INTO {table} (id) SELECT ? FROM {one} WHERE SLEEP(4) = 0";
        string instant = $"INSERT INTO {table} (id) VALUES (?)";
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.DefaultCommandTimeout = TimeSpan.FromSeconds(2);
        await using var source = new MySqlSource(options);
        DatabaseConnection setup = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (setup.ConfigureAwait(false))
        {
            await setup
                .ExecuteScriptAsync(
                    $"CREATE TABLE {one} (a INT); INSERT INTO {one} VALUES (1); CREATE TABLE {table} (id INT PRIMARY KEY)",
                    cancellationToken
                )
                .ConfigureAwait(false);
            try
            {
                DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (connection.ConfigureAwait(false))
                {
                    DatabaseBatch wrapped = connection.CreateBatch();
                    wrapped.Add(sleeper).Add(1);
                    wrapped.Add(instant).Add(2);
                    wrapped.Add(instant).Add(3);
                    DatabaseTimeoutException timeout = await Check
                        .ThrowsAsync<DatabaseTimeoutException>(
                            () => wrapped.ExecuteAsync(cancellationToken).AsTask(),
                            "a wrapped batch whose first statement outlasts the timeout"
                        )
                        .ConfigureAwait(false);
                    Check.True(
                        !timeout.OutcomeUnknown,
                        "the wrapped batch's later answers came in time, so its outcome is known"
                    );
                    Check.Equal(
                        0L,
                        await NumberAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
                        "rows of the rolled-back wrap"
                    );

                    DatabaseTransaction transaction = await connection
                        .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                        .ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        DatabaseBatch inside = connection.CreateBatch();
                        inside.Add(sleeper).Add(1);
                        inside.Add(instant).Add(2);
                        inside.Add(instant).Add(3);
                        await Check
                            .ThrowsAsync<DatabaseTimeoutException>(
                                () => inside.ExecuteAsync(cancellationToken).AsTask(),
                                "a batch inside a transaction whose first statement outlasts the timeout"
                            )
                            .ConfigureAwait(false);
                        InvalidOperationException refused = await Check
                            .ThrowsAsync<InvalidOperationException>(
                                () => connection.CreateCommand("SELECT 1").ExecuteAsync(cancellationToken).AsTask(),
                                "a command in the interrupted transaction"
                            )
                            .ConfigureAwait(false);
                        Check.True(
                            refused.Message.Contains("timeout interrupted", StringComparison.Ordinal),
                            $"the refusal names the interruption: {refused.Message}"
                        );
                        DatabaseException commit = await Check
                            .ThrowsAsync<DatabaseException>(
                                () => transaction.CommitAsync(cancellationToken).AsTask(),
                                "the commit of the interrupted transaction"
                            )
                            .ConfigureAwait(false);
                        Check.True(
                            commit.Message.Contains("timeout interrupted", StringComparison.Ordinal),
                            $"the commit's failure names the interruption: {commit.Message}"
                        );
                        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    }

                    Check.Equal(
                        0L,
                        await NumberAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
                        "rows of the rolled-back transaction"
                    );
                }

                DatabaseConnection next = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (next.ConfigureAwait(false))
                {
                    Check.Equal(
                        7L,
                        await NumberAsync(next, "SELECT 7", cancellationToken).ConfigureAwait(false),
                        "a command on the source after the interrupted batches"
                    );
                }

                DatabaseConnection breaking = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                long session;
                await using (breaking.ConfigureAwait(false))
                {
                    session = await NumberAsync(breaking, "SELECT CONNECTION_ID()", cancellationToken).ConfigureAwait(false);
                    DatabaseBatch slow = breaking.CreateBatch();
                    foreach (int id in new[] { 11, 12, 13 })
                    {
                        slow.Add(sleeper).Add(id);
                    }

                    var clock = Stopwatch.StartNew();
                    DatabaseTimeoutException broken = await Check
                        .ThrowsAsync<DatabaseTimeoutException>(
                            () => slow.ExecuteAsync(cancellationToken).AsTask(),
                            "a batch of three statements each outlasting the timeout"
                        )
                        .ConfigureAwait(false);
                    Check.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"the break ends the batch within 8 s: {clock.Elapsed}");
                    Check.True(broken.OutcomeUnknown && !broken.IsTransient, "a broken batch has an unknown outcome");
                    await Check
                        .ThrowsAsync<DatabaseConnectionException>(
                            () => breaking.CreateCommand("SELECT 1").ExecuteAsync(cancellationToken).AsTask(),
                            "a command on the broken connection"
                        )
                        .ConfigureAwait(false);
                }

                // The pipelined statements run to their end on the server; count only once the session is gone.
                await GoneAsync(setup, session, cancellationToken).ConfigureAwait(false);
                Check.Equal(
                    0L,
                    await NumberAsync(setup, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
                    "rows of the broken batch"
                );

                DatabaseConnection after = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (after.ConfigureAwait(false))
                {
                    Check.Equal(
                        8L,
                        await NumberAsync(after, "SELECT 8", cancellationToken).ConfigureAwait(false),
                        "a command on another connection after the break"
                    );
                }
            }
            finally
            {
                await setup
                    .ExecuteScriptAsync($"DROP TABLE IF EXISTS {one}, {table}", CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async Task GoneAsync(DatabaseConnection connection, long session, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            DatabaseCommand probe = connection.CreateCommand("SELECT COUNT(*) FROM information_schema.processlist WHERE id = ?");
            probe.Parameters.Add(session);
            if (await ScalarAsync(probe, cancellationToken).ConfigureAwait(false) == 0)
            {
                return;
            }

            Check.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"session {session} ends within 30 s of the break");
            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task DrainAsync(DatabaseCommand command, CancellationToken cancellationToken)
    {
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
        }
    }

    private static Task<long> NumberAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken) =>
        ScalarAsync(connection.CreateCommand(sql), cancellationToken);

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
