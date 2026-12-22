#if DATA_DRIVER_SQLSERVER
using System.Data;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Scripts
{
    // A49: outside a transaction a script runs in the wrap, so one whose second statement hits a duplicate key commits
    // no row, and a CREATE DATABASE in it fails with 226; a passing script commits and returns its summed counts.
    public static async Task Sqlserver_scripts_all_or_nothing(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            string table = "dbo.drscript_" + Guid.NewGuid().ToString("N")[..12];
            await RunAsync(
                    connection,
                    $"CREATE TABLE {table} (id int PRIMARY KEY, v int); INSERT INTO {table} VALUES (0, 0)",
                    cancellationToken
                )
                .ConfigureAwait(false);
            try
            {
                DatabaseServerException duplicate = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            connection
                                .ExecuteScriptAsync(
                                    $"INSERT INTO {table} VALUES (1, 0); INSERT INTO {table} VALUES (0, 0); INSERT INTO {table} VALUES (2, 0)",
                                    cancellationToken
                                )
                                .AsTask(),
                        "a script whose second statement hits a duplicate key"
                    )
                    .ConfigureAwait(false);
                Check.Equal(2627, duplicate.ErrorNumber, "the duplicate key's ErrorNumber");
                Check.Equal(
                    1,
                    await CountAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
                    "the rows after the failed script"
                );

                DatabaseServerException createDatabase = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            connection
                                .ExecuteScriptAsync(
                                    "CREATE DATABASE drscript_" + Guid.NewGuid().ToString("N")[..12],
                                    cancellationToken
                                )
                                .AsTask(),
                        "a script holding CREATE DATABASE"
                    )
                    .ConfigureAwait(false);
                Check.Equal(226, createDatabase.ErrorNumber, "CREATE DATABASE's ErrorNumber in the wrap");

                Check.Equal(
                    4L,
                    await connection
                        .ExecuteScriptAsync(
                            $"INSERT INTO {table} VALUES (1, 0), (2, 0); SET NOCOUNT OFF; UPDATE {table} SET v = 1 WHERE id = 1; DELETE FROM {table} WHERE id = 2",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the summed counts of a passing script"
                );
                Check.Equal(
                    2,
                    await CountAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
                    "the rows after the passing script"
                );

                DatabaseTransaction transaction = await connection
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    await connection
                        .ExecuteScriptAsync(
                            $"INSERT INTO {table} VALUES (3, 0); INSERT INTO {table} VALUES (4, 0)",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                Check.Equal(
                    2,
                    await CountAsync(connection, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false),
                    "the rows after a script the caller's transaction rolled back"
                );
            }
            finally
            {
                await RunAsync(connection, $"DROP TABLE {table}", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // A40: a parameterized command runs in sp_executesql's inner scope, whose #temp tables end with it and in which a
    // BEGIN TRANSACTION fails with 266; a parameterless command runs at session scope.
    public static async Task Sqlserver_scripts_scopes(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand inner = connection.CreateCommand("CREATE TABLE #inner (v int); INSERT INTO #inner VALUES (@p0)");
            inner.Parameters.Add(1);
            await inner.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            Check.Equal(
                0,
                await CountAsync(
                        connection,
                        "SELECT CASE WHEN OBJECT_ID('tempdb..#inner') IS NULL THEN 0 ELSE 1 END",
                        cancellationToken
                    )
                    .ConfigureAwait(false),
                "the parameterized command's #temp table after it ended"
            );

            DatabaseCommand begin = connection.CreateCommand("BEGIN TRANSACTION; DECLARE @v int = @p0");
            begin.Parameters.Add(1);
            DatabaseServerException mismatch = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => begin.ExecuteAsync(cancellationToken).AsTask(),
                    "a parameterized BEGIN TRANSACTION"
                )
                .ConfigureAwait(false);
            Check.Equal(266, mismatch.ErrorNumber, "the parameterized BEGIN TRANSACTION's ErrorNumber");
            await RunAsync(connection, "IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION", cancellationToken).ConfigureAwait(false);

            await RunAsync(connection, "CREATE TABLE #outer (v int); INSERT INTO #outer VALUES (1)", cancellationToken)
                .ConfigureAwait(false);
            Check.Equal(
                1,
                await CountAsync(connection, "SELECT COUNT(*) FROM #outer", cancellationToken).ConfigureAwait(false),
                "the parameterless command's #temp table in the next command"
            );
        }
    }

    // A39: sp_executesql takes 2,098 caller parameters; one more is refused before any I/O and the connection stays usable.
    public static async Task Sqlserver_scripts_parameter_limit(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new SqlServerSource(Unpooled(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            ArgumentException refused = await Check
                .ThrowsAsync<ArgumentException>(
                    () => Parameters(connection, 2099).ExecuteAsync(cancellationToken).AsTask(),
                    "a command with 2,099 parameters"
                )
                .ConfigureAwait(false);
            Check.True(refused.Message.Contains("2,098", StringComparison.Ordinal), "the refusal names the limit");
            Check.Equal(
                2098,
                await CountAsync(connection, "SELECT 2098", cancellationToken).ConfigureAwait(false),
                "the connection after the refusal"
            );

            RowReader reader = await Parameters(connection, 2098).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(
                    await reader.ReadAsync(cancellationToken).ConfigureAwait(false),
                    "a command with 2,098 parameters returns a row"
                );
                Check.Equal(2097, reader.GetInt32(0), "the value of the last of 2,098 parameters");
            }
        }
    }

    // A command selecting its last parameter, each parameter holding its index.
    private static DatabaseCommand Parameters(DatabaseConnection connection, int count)
    {
        DatabaseCommand command = connection.CreateCommand("SELECT @p" + (count - 1).ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < count; i++)
        {
            command.Parameters.Add(i);
        }

        return command;
    }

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
