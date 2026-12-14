#if DATA_DRIVER_SQLSERVER
using System.Data;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Transactions
{
    // A20: each level shows in sys.dm_exec_sessions inside its transaction, and READ COMMITTED after it and on the next rent.
    public static async Task Sqlserver_transactions_isolation_levels(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.MaxPoolSize = 1;
        await using var source = new SqlServerSource(options);
        foreach (
            (IsolationLevel level, short expected) in new[]
            {
                (IsolationLevel.ReadUncommitted, (short)1),
                (IsolationLevel.ReadCommitted, (short)2),
                (IsolationLevel.RepeatableRead, (short)3),
                (IsolationLevel.Serializable, (short)4),
                (IsolationLevel.Snapshot, (short)5),
            }
        )
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseTransaction transaction = await connection
                    .BeginTransactionAsync(level, cancellationToken)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    Check.Equal(
                        expected,
                        await LevelAsync(connection, cancellationToken).ConfigureAwait(false),
                        $"{level} inside"
                    );
                    if (level == IsolationLevel.Snapshot)
                    {
                        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                Check.Equal((short)2, await LevelAsync(connection, cancellationToken).ConfigureAwait(false), $"after {level}");
            }

            DatabaseConnection next = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (next.ConfigureAwait(false))
            {
                Check.Equal((short)2, await LevelAsync(next, cancellationToken).ConfigureAwait(false), $"the rent after {level}");
            }
        }
    }

    // A19: a raw COMMIT inside a driver transaction is the caller's commit; a raw nested BEGIN TRANSACTION makes the commit
    // fail with nothing committed; a raw transaction refuses BeginTransactionAsync before any I/O.
    public static async Task Sqlserver_transactions_caller_commit_and_nesting(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await RunAsync(connection, "CREATE TABLE #a (id int); CREATE TABLE #b (id int)", cancellationToken)
                .ConfigureAwait(false);

            DatabaseTransaction committed = await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                .ConfigureAwait(false);
            await using (committed.ConfigureAwait(false))
            {
                await RunAsync(connection, "INSERT INTO #a VALUES (1); COMMIT TRANSACTION", cancellationToken)
                    .ConfigureAwait(false);
                InvalidOperationException refused = await Check
                    .ThrowsAsync<InvalidOperationException>(
                        () => RunAsync(connection, "SELECT 1", cancellationToken),
                        "a command after the caller's COMMIT"
                    )
                    .ConfigureAwait(false);
                Check.True(
                    refused.Message.Contains("committed by the caller's statement 1", StringComparison.Ordinal),
                    refused.Message
                );
                DatabaseException commit = await Check
                    .ThrowsAsync<DatabaseException>(
                        () => committed.CommitAsync(cancellationToken).AsTask(),
                        "CommitAsync after the caller's COMMIT"
                    )
                    .ConfigureAwait(false);
                Check.True(commit.OutcomeUnknown && !commit.IsTransient, "the caller's commit leaves the outcome unknown");
                await committed.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            DatabaseTransaction nested = await connection
                .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                .ConfigureAwait(false);
            await using (nested.ConfigureAwait(false))
            {
                await RunAsync(connection, "BEGIN TRANSACTION; INSERT INTO #b VALUES (1)", cancellationToken)
                    .ConfigureAwait(false);
                DatabaseException failed = await Check
                    .ThrowsAsync<DatabaseException>(
                        () => nested.CommitAsync(cancellationToken).AsTask(),
                        "CommitAsync with @@TRANCOUNT at 2"
                    )
                    .ConfigureAwait(false);
                Check.True(failed.Message.Contains("Nothing was committed", StringComparison.Ordinal), failed.Message);
                Check.True(!failed.OutcomeUnknown, "a nested BEGIN leaves nothing committed");
            }

            Check.Equal(0, await CountAsync(connection, "#b", cancellationToken).ConfigureAwait(false), "rows of #b committed");
            Check.Equal(1, await CountAsync(connection, "#a", cancellationToken).ConfigureAwait(false), "rows of #a committed");

            await RunAsync(connection, "BEGIN TRANSACTION", cancellationToken).ConfigureAwait(false);
            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).AsTask(),
                    "BeginTransactionAsync with a raw transaction open"
                )
                .ConfigureAwait(false);
            await RunAsync(connection, "ROLLBACK TRANSACTION", cancellationToken).ConfigureAwait(false);
            Check.True(!connection.IsBroken, "the connection survives");
        }
    }

    // A11's rest and A18's transaction half: a real deadlock victim is rolled back by the server, its 1205 transient and
    // nothing committed; a Snapshot update conflict raises 3960 with 40001, transient.
    public static async Task Sqlserver_transactions_deadlock_and_snapshot_conflict(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        string table = "dbo.drtx_" + Guid.NewGuid().ToString("N")[..12];
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection setup = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (setup.ConfigureAwait(false))
        {
            await RunAsync(
                    setup,
                    $"CREATE TABLE {table} (id int PRIMARY KEY, v int); INSERT INTO {table} VALUES (1, 0), (2, 0)",
                    cancellationToken
                )
                .ConfigureAwait(false);
            try
            {
                await DeadlockAsync(source, table, cancellationToken).ConfigureAwait(false);
                await SnapshotConflictAsync(source, setup, table, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await RunAsync(setup, $"DROP TABLE {table}", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task DeadlockAsync(SqlServerSource source, string table, CancellationToken cancellationToken)
    {
        DatabaseConnection victim = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        DatabaseConnection survivor = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (victim.ConfigureAwait(false))
        await using (survivor.ConfigureAwait(false))
        {
            await RunAsync(victim, "SET DEADLOCK_PRIORITY LOW", cancellationToken).ConfigureAwait(false);
            DatabaseTransaction lost = await victim
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                .ConfigureAwait(false);
            DatabaseTransaction kept = await survivor
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                .ConfigureAwait(false);
            await using (lost.ConfigureAwait(false))
            await using (kept.ConfigureAwait(false))
            {
                await RunAsync(victim, $"UPDATE {table} SET v = 1 WHERE id = 1", cancellationToken).ConfigureAwait(false);
                await RunAsync(survivor, $"UPDATE {table} SET v = 2 WHERE id = 2", cancellationToken).ConfigureAwait(false);
                Task blocked = RunAsync(survivor, $"UPDATE {table} SET v = 2 WHERE id = 1", cancellationToken);
                DatabaseServerException deadlock = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => RunAsync(victim, $"UPDATE {table} SET v = 1 WHERE id = 2", cancellationToken),
                        "the deadlock victim's update"
                    )
                    .ConfigureAwait(false);
                await blocked.ConfigureAwait(false);
                Check.Equal(1205, deadlock.ErrorNumber, "the victim's ErrorNumber");
                Check.Equal("40001", deadlock.SqlState, "the victim's SqlState");
                Check.True(deadlock.IsTransient, "a deadlock is transient");
                InvalidOperationException refused = await Check
                    .ThrowsAsync<InvalidOperationException>(
                        () => RunAsync(victim, "SELECT 1", cancellationToken),
                        "the victim's next command"
                    )
                    .ConfigureAwait(false);
                Check.True(refused.Message.Contains("rolled back by the server", StringComparison.Ordinal), refused.Message);
                DatabaseException commit = await Check
                    .ThrowsAsync<DatabaseException>(
                        () => lost.CommitAsync(cancellationToken).AsTask(),
                        "the victim's CommitAsync"
                    )
                    .ConfigureAwait(false);
                Check.True(!commit.OutcomeUnknown, "the victim's commit outcome is known");
                await lost.RollbackAsync(cancellationToken).ConfigureAwait(false);
                await kept.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            Check.Equal(
                0,
                await ScalarAsync(survivor, $"SELECT COUNT(*) FROM {table} WHERE v = 1", cancellationToken).ConfigureAwait(false),
                "the victim's rows committed"
            );
        }
    }

    private static async Task SnapshotConflictAsync(
        SqlServerSource source,
        DatabaseConnection other,
        string table,
        CancellationToken cancellationToken
    )
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.Snapshot, cancellationToken)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                await ScalarAsync(connection, $"SELECT v FROM {table} WHERE id = 1", cancellationToken).ConfigureAwait(false);
                await RunAsync(other, $"UPDATE {table} SET v = 7 WHERE id = 1", cancellationToken).ConfigureAwait(false);
                DatabaseServerException conflict = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => RunAsync(connection, $"UPDATE {table} SET v = 8 WHERE id = 1", cancellationToken),
                        "the snapshot transaction's update of a changed row"
                    )
                    .ConfigureAwait(false);
                Check.Equal(3960, conflict.ErrorNumber, "the conflict's ErrorNumber");
                Check.Equal("40001", conflict.SqlState, "the conflict's SqlState");
                Check.True(conflict.IsTransient, "a snapshot conflict is transient");
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            Check.True(!connection.IsBroken, "the connection survives the conflict");
        }
    }

    private static async Task RunAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);

    private static async Task<int> ScalarAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
            return reader.GetInt32(0);
        }
    }

    private static Task<int> CountAsync(DatabaseConnection connection, string table, CancellationToken cancellationToken) =>
        ScalarAsync(connection, string.Create(CultureInfo.InvariantCulture, $"SELECT COUNT(*) FROM {table}"), cancellationToken);

    private static async Task<short> LevelAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        RowReader reader = await connection
            .CreateCommand("SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID")
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(
                await reader.ReadAsync(cancellationToken).ConfigureAwait(false),
                "sys.dm_exec_sessions has the session's row"
            );
            return reader.GetInt16(0);
        }
    }
}
#endif
