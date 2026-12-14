#if DATA_DRIVER_SQLSERVER
using System.Data;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Batches
{
    private const int NoCount = 512;
    private const int ImplicitTransactions = 2;
    private const int XactAbort = 16384;

    // A17: outside a transaction the wrap commits nothing of a batch whose second statement hits a duplicate key; inside
    // an explicit transaction the third statement still ran until the caller rolls back.
    public static async Task Sqlserver_batches_duplicate_key(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        await WithTableAsync(
                source,
                async (connection, table) =>
                {
                    await DuplicateKeyOutsideAsync(connection, table, cancellationToken).ConfigureAwait(false);
                    DatabaseTransaction transaction = await connection
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                        .ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        DatabaseServerException failed = await Check
                            .ThrowsAsync<DatabaseServerException>(
                                () => DuplicateBatch(connection, table).ExecuteAsync(cancellationToken).AsTask(),
                                "the batch inside the transaction"
                            )
                            .ConfigureAwait(false);
                        Check.Equal(2627, failed.ErrorNumber, "the duplicate key's ErrorNumber");
                        Check.Equal(1, failed.StatementIndex, "the duplicate key's StatementIndex");
                        Check.Equal(
                            1,
                            await CountAsync(connection, $"SELECT COUNT(*) FROM {table} WHERE id = 2", cancellationToken)
                                .ConfigureAwait(false),
                            "the third row inside the transaction"
                        );
                        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    }

                    Check.Equal(
                        1,
                        await CountAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
                        "the rows after the caller's rollback"
                    );
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // A18, the batch half: a batch whose statement is a real deadlock victim commits no row of the batch.
    public static async Task Sqlserver_batches_deadlock_outside_transaction(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        DatabaseConnection admin = await SqlServerServers.Admin(server, cancellationToken).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            await using var source = new SqlServerSource(Unpooled(server));
            await DeadlockOutsideAsync(source, admin, cancellationToken).ConfigureAwait(false);
        }
    }

    // A42, the batch part: SAVE TRANSACTION, an UPDATE of two rows and a SELECT are three results; an INSERT … OUTPUT …
    // INTO @t followed by a SELECT in one entry is one result counting the insert.
    public static async Task Sqlserver_batches_results(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        await WithTableAsync(
                source,
                async (connection, table) =>
                {
                    await RunAsync(connection, $"INSERT INTO {table} VALUES (1, 0), (2, 0)", cancellationToken)
                        .ConfigureAwait(false);
                    DatabaseBatch batch = connection.CreateBatch();
                    batch.Add("SAVE TRANSACTION s");
                    batch.Add($"UPDATE {table} SET v = v + 1 WHERE id IN (1, 2)");
                    batch.Add($"SELECT id FROM {table} WHERE id IN (1, 2) ORDER BY id");
                    RowReader reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        Check.Equal(0, reader.FieldCount, "SAVE TRANSACTION's FieldCount");
                        Check.Equal(-1L, reader.RecordsAffected, "SAVE TRANSACTION's RecordsAffected");
                        Check.True(await reader.NextResultAsync(cancellationToken).ConfigureAwait(false), "the UPDATE's result");
                        Check.Equal(0, reader.FieldCount, "the UPDATE's FieldCount");
                        Check.Equal(2L, reader.RecordsAffected, "the UPDATE's RecordsAffected");
                        Check.True(await reader.NextResultAsync(cancellationToken).ConfigureAwait(false), "the SELECT's result");
                        Check.Equal(1, reader.FieldCount, "the SELECT's FieldCount");
                        var ids = new List<int>();
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            ids.Add(reader.GetInt32(0));
                        }

                        Check.Equal("1,2", string.Join(',', ids), "the SELECT's rows");
                        Check.True(!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false), "a fourth result");
                    }

                    batch = connection.CreateBatch();
                    batch.Add(
                        $"DECLARE @t TABLE (id int); INSERT INTO {table} (id, v) OUTPUT inserted.id INTO @t VALUES (5, 0); SELECT id FROM @t"
                    );
                    batch.Add("SELECT 1");
                    reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        Check.Equal(1, reader.FieldCount, "the OUTPUT INTO entry's FieldCount");
                        Check.True(
                            await reader.ReadAsync(cancellationToken).ConfigureAwait(false),
                            "the OUTPUT INTO entry's row"
                        );
                        Check.Equal(5, reader.GetInt32(0), "the OUTPUT INTO entry's id");
                        Check.True(!await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "a second row");
                        Check.Equal(1L, reader.RecordsAffected, "the OUTPUT INTO entry's RecordsAffected");
                        Check.True(await reader.NextResultAsync(cancellationToken).ConfigureAwait(false), "the second entry");
                        Check.True(!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false), "a third result");
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // A47: a wrapped two-statement batch disposed after its first row commits both, or rolls both back without
    // throwing when the second failed.
    public static async Task Sqlserver_batches_reader_disposed_early(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        await WithTableAsync(
                source,
                async (connection, table) =>
                {
                    foreach ((int first, int second, int rows) in new[] { (20, 22, 3), (30, 30, 0) })
                    {
                        DatabaseBatch batch = connection.CreateBatch();
                        batch.Add(
                            string.Create(
                                CultureInfo.InvariantCulture,
                                $"INSERT INTO {table} (id, v) OUTPUT inserted.id VALUES ({first}, 0), ({first + 1}, 0)"
                            )
                        );
                        batch.Add(string.Create(CultureInfo.InvariantCulture, $"INSERT INTO {table} VALUES ({second}, 0)"));
                        RowReader reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the first row");
                        await reader.DisposeAsync().ConfigureAwait(false);
                        Check.Equal(
                            rows,
                            await CountAsync(
                                    connection,
                                    string.Create(
                                        CultureInfo.InvariantCulture,
                                        $"SELECT COUNT(*) FROM {table} WHERE id BETWEEN {first} AND {first + 2}"
                                    ),
                                    cancellationToken
                                )
                                .ConfigureAwait(false),
                            string.Create(CultureInfo.InvariantCulture, $"the rows of the batch starting at {first}")
                        );
                    }

                    Check.True(!connection.IsBroken, "the connection after both batches");
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // A23 as ruled on Task 9's findings: IMPLICIT_TRANSACTIONS never reaches a TDS login, NOCOUNT is refused at the
    // session check, and under XACT_ABORT the wrap still commits nothing of a failed batch while inside an explicit
    // transaction the server rolls the transaction back. The admin connection stays open through the restore, because
    // a new login is refused while user options turn NOCOUNT on.
    public static async Task Sqlserver_batches_user_options(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        DatabaseConnection admin = await SqlServerServers.Admin(server, cancellationToken).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            int original = await CountAsync(
                    admin,
                    "SELECT CAST(value_in_use AS int) FROM sys.configurations WHERE name = 'user options'",
                    cancellationToken
                )
                .ConfigureAwait(false);
            try
            {
                await SetUserOptionsAsync(admin, ImplicitTransactions, cancellationToken).ConfigureAwait(false);
                await using (var source = new SqlServerSource(Unpooled(server)))
                {
                    DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                    await using (connection.ConfigureAwait(false))
                    {
                        Check.Equal(
                            0,
                            await CountAsync(connection, "SELECT @@OPTIONS & 2", cancellationToken).ConfigureAwait(false),
                            "IMPLICIT_TRANSACTIONS on a new login"
                        );
                    }
                }

                await SetUserOptionsAsync(admin, NoCount, cancellationToken).ConfigureAwait(false);
                await using (var source = new SqlServerSource(Unpooled(server)))
                {
                    DatabaseConnectionException refused = await Check
                        .ThrowsAsync<DatabaseConnectionException>(
                            async () =>
                            {
                                DatabaseConnection connection = await source
                                    .OpenConnectionAsync(cancellationToken)
                                    .ConfigureAwait(false);
                                await connection.DisposeAsync().ConfigureAwait(false);
                            },
                            "opening with NOCOUNT in user options"
                        )
                        .ConfigureAwait(false);
                    Check.True(
                        refused.Message.Contains("user options", StringComparison.Ordinal)
                            && refused.Message.Contains("NOCOUNT", StringComparison.Ordinal),
                        refused.Message
                    );
                }

                await SetUserOptionsAsync(admin, XactAbort, cancellationToken).ConfigureAwait(false);
                await using (var source = new SqlServerSource(Unpooled(server)))
                {
                    await WithTableAsync(
                            source,
                            async (connection, table) =>
                            {
                                await DuplicateKeyOutsideAsync(connection, table, cancellationToken).ConfigureAwait(false);
                                await RolledBackInsideAsync(connection, table, cancellationToken).ConfigureAwait(false);
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    await DeadlockOutsideAsync(source, admin, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                await SetUserOptionsAsync(admin, original, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task DuplicateKeyOutsideAsync(
        DatabaseConnection connection,
        string table,
        CancellationToken cancellationToken
    )
    {
        DatabaseServerException failed = await Check
            .ThrowsAsync<DatabaseServerException>(
                () => DuplicateBatch(connection, table).ExecuteAsync(cancellationToken).AsTask(),
                "the batch outside a transaction"
            )
            .ConfigureAwait(false);
        Check.Equal(2627, failed.ErrorNumber, "the duplicate key's ErrorNumber");
        Check.Equal(1, failed.StatementIndex, "the duplicate key's StatementIndex");
        Check.Equal(
            1,
            await CountAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
            "the rows after the wrapped batch"
        );
    }

    // Under XACT_ABORT the duplicate key ends the request and the server rolls the explicit transaction back.
    private static async Task RolledBackInsideAsync(
        DatabaseConnection connection,
        string table,
        CancellationToken cancellationToken
    )
    {
        DatabaseTransaction transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await RunAsync(connection, $"INSERT INTO {table} VALUES (7, 0)", cancellationToken).ConfigureAwait(false);
            DatabaseServerException failed = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => DuplicateBatch(connection, table).ExecuteAsync(cancellationToken).AsTask(),
                    "the batch inside the transaction under XACT_ABORT"
                )
                .ConfigureAwait(false);
            Check.Equal(2627, failed.ErrorNumber, "the duplicate key's ErrorNumber under XACT_ABORT");
            InvalidOperationException refused = await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => RunAsync(connection, "SELECT 1", cancellationToken),
                    "the next command after the server's rollback"
                )
                .ConfigureAwait(false);
            Check.True(refused.Message.Contains("rolled back by the server", StringComparison.Ordinal), refused.Message);
            DatabaseException commit = await Check
                .ThrowsAsync<DatabaseException>(() => transaction.CommitAsync(cancellationToken).AsTask(), "the CommitAsync")
                .ConfigureAwait(false);
            Check.True(!commit.OutcomeUnknown, "the commit's outcome is known");
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }

        Check.Equal(
            1,
            await CountAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
            "the rows after the rolled-back transaction"
        );
    }

    // The victim (deadlock priority low) runs a wrapped batch: a marker insert, an update of row 1, then an update of
    // row 2, which the survivor's transaction holds; once the admin connection sees the victim blocked, the survivor
    // updates row 1.
    private static async Task DeadlockOutsideAsync(
        SqlServerSource source,
        DatabaseConnection admin,
        CancellationToken cancellationToken
    )
    {
        DatabaseConnection setup = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (setup.ConfigureAwait(false))
        {
            string table = NewTable();
            await RunAsync(setup, $"CREATE TABLE {table} (id int PRIMARY KEY, v int)", cancellationToken).ConfigureAwait(false);
            try
            {
                await RunAsync(setup, $"INSERT INTO {table} VALUES (1, 0), (2, 0)", cancellationToken).ConfigureAwait(false);
                DatabaseConnection victim = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                DatabaseConnection survivor = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (victim.ConfigureAwait(false))
                await using (survivor.ConfigureAwait(false))
                {
                    await RunAsync(victim, "SET DEADLOCK_PRIORITY LOW", cancellationToken).ConfigureAwait(false);
                    int victimSession = await CountAsync(victim, "SELECT @@SPID", cancellationToken).ConfigureAwait(false);
                    DatabaseTransaction kept = await survivor
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                        .ConfigureAwait(false);
                    await using (kept.ConfigureAwait(false))
                    {
                        await RunAsync(survivor, $"UPDATE {table} SET v = 2 WHERE id = 2", cancellationToken)
                            .ConfigureAwait(false);
                        DatabaseBatch batch = victim.CreateBatch();
                        batch.Add($"INSERT INTO {table} VALUES (10, 1)");
                        batch.Add($"UPDATE {table} SET v = 1 WHERE id = 1");
                        batch.Add($"UPDATE {table} SET v = 1 WHERE id = 2");
                        Task<long> blocked = batch.ExecuteAsync(cancellationToken).AsTask();
                        await WaitBlockedAsync(admin, victimSession, cancellationToken).ConfigureAwait(false);
                        await RunAsync(survivor, $"UPDATE {table} SET v = 2 WHERE id = 1", cancellationToken)
                            .ConfigureAwait(false);
                        DatabaseServerException deadlock = await Check
                            .ThrowsAsync<DatabaseServerException>(() => blocked, "the victim's batch")
                            .ConfigureAwait(false);
                        Check.Equal(1205, deadlock.ErrorNumber, "the victim's ErrorNumber");
                        Check.Equal(2, deadlock.StatementIndex, "the victim's StatementIndex");
                        Check.True(deadlock.IsTransient, "a deadlock is transient");
                        await kept.CommitAsync(cancellationToken).ConfigureAwait(false);
                    }

                    Check.True(!victim.IsBroken, "the victim's connection after the deadlock");
                    Check.Equal(
                        0,
                        await CountAsync(victim, $"SELECT COUNT(*) FROM {table} WHERE v = 1", cancellationToken)
                            .ConfigureAwait(false),
                        "the victim's rows committed"
                    );
                }
            }
            finally
            {
                await RunAsync(setup, $"DROP TABLE {table}", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task WaitBlockedAsync(DatabaseConnection admin, int session, CancellationToken cancellationToken)
    {
        string sql = string.Create(
            CultureInfo.InvariantCulture,
            $"SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = {session} AND blocking_session_id <> 0"
        );
        for (int attempt = 0; attempt < 300; attempt++)
        {
            if (await CountAsync(admin, sql, cancellationToken).ConfigureAwait(false) > 0)
            {
                return;
            }

            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }

        throw new BehaviourFailedException("the victim's batch never blocked on the survivor's row");
    }

    private static async Task SetUserOptionsAsync(DatabaseConnection admin, int value, CancellationToken cancellationToken) =>
        await RunAsync(
                admin,
                string.Create(CultureInfo.InvariantCulture, $"EXEC sp_configure 'user options', {value}; RECONFIGURE"),
                cancellationToken
            )
            .ConfigureAwait(false);

    // Row 0 exists; the batch inserts 1, 0 (the duplicate) and 2.
    private static DatabaseBatch DuplicateBatch(DatabaseConnection connection, string table)
    {
        DatabaseBatch batch = connection.CreateBatch();
        foreach (int id in new[] { 1, 0, 2 })
        {
            batch.Add($"INSERT INTO {table} VALUES (@p0, 0)").Add(id);
        }

        return batch;
    }

    private static async Task WithTableAsync(
        SqlServerSource source,
        Func<DatabaseConnection, string, Task> body,
        CancellationToken cancellationToken
    )
    {
        string table = NewTable();
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await RunAsync(
                    connection,
                    $"CREATE TABLE {table} (id int PRIMARY KEY, v int); INSERT INTO {table} VALUES (0, 0)",
                    cancellationToken
                )
                .ConfigureAwait(false);
            try
            {
                await body(connection, table).ConfigureAwait(false);
            }
            finally
            {
                await RunAsync(connection, $"DROP TABLE {table}", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static string NewTable() => "dbo.drbatch_" + Guid.NewGuid().ToString("N")[..12];

    private static SqlServerSourceOptions Unpooled(DatabaseServer server)
    {
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        return options;
    }

    private static async Task RunAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);

    private static async Task<int> CountAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
            return reader.GetInt32(0);
        }
    }
}
#endif
