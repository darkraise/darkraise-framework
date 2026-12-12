#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Scripts
{
    // A33 and A42: a CALL's results through NextResultAsync, its OUT parameters as the last result, one statement per
    // command, a script's summed counts, and the wrap around a script outside a transaction.
    public static async Task Mysql_scripts_calls_and_scripts(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string table = $"script_{suffix}";
        string created = $"script_ddl_{suffix}";
        string noArgument = $"script_p0_{suffix}";
        string oneArgument = $"script_p1_{suffix}";
        string output = $"script_p2_{suffix}";
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            try
            {
                await connection
                    .ExecuteScriptAsync(
                        $"CREATE TABLE {table} (id INT PRIMARY KEY, n INT);"
                            + $"CREATE PROCEDURE {noArgument}() BEGIN SELECT 1; SELECT 2; END;"
                            + $"CREATE PROCEDURE {oneArgument}(IN v INT) BEGIN SELECT v; SELECT v + 1; END;"
                            + $"CREATE PROCEDURE {output}(IN v INT, OUT r INT) BEGIN SELECT v; SET r = v * 2; END",
                        cancellationToken
                    )
                    .ConfigureAwait(false);

                Check.Equal(
                    "1 2",
                    await ResultsAsync(connection.CreateCommand($"CALL {noArgument}()"), cancellationToken).ConfigureAwait(false),
                    "the result sets of a CALL without parameters"
                );
                DatabaseCommand withArgument = connection.CreateCommand($"CALL {oneArgument}(?)");
                withArgument.Parameters.Add(5);
                Check.Equal(
                    "5 6",
                    await ResultsAsync(withArgument, cancellationToken).ConfigureAwait(false),
                    "the result sets of a CALL with one parameter"
                );
                DatabaseCommand withOutput = connection.CreateCommand($"CALL {output}(?, ?)");
                withOutput.Parameters.Add(4);
                withOutput.Parameters.AddNull();
                Check.Equal(
                    "4 8",
                    await ResultsAsync(withOutput, cancellationToken).ConfigureAwait(false),
                    "a CALL's result set, then its OUT parameter as the last result"
                );

                DatabaseServerException twoStatements = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => connection.CreateCommand("SELECT 1; SELECT 2").ExecuteAsync(cancellationToken).AsTask(),
                        "a command holding two statements"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1064, twoStatements.ErrorNumber, "the error number of a command holding two statements");

                Check.Equal(
                    4L,
                    await connection
                        .ExecuteScriptAsync(
                            $"INSERT INTO {table} VALUES (1, 0), (2, 0); UPDATE {table} SET n = 1 WHERE id = 1; DELETE FROM {table} WHERE id = 2",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the summed counts of a three-statement script"
                );

                DatabaseServerException duplicate = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            connection
                                .ExecuteScriptAsync(
                                    $"INSERT INTO {table} VALUES (10, 0); INSERT INTO {table} VALUES (1, 0)",
                                    cancellationToken
                                )
                                .AsTask(),
                        "a script whose second INSERT violates the key"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1062, duplicate.ErrorNumber, "the script's error number");
                Check.True(!duplicate.OutcomeUnknown, "a rolled-back script leaves a known outcome");
                Check.Equal(
                    0L,
                    await CountAsync(connection, $"SELECT COUNT(*) FROM {table} WHERE id = 10", cancellationToken)
                        .ConfigureAwait(false),
                    "rows of the failed script"
                );

                DatabaseServerException partly = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            connection
                                .ExecuteScriptAsync(
                                    $"CREATE TABLE {created} (id INT); INSERT INTO {table} VALUES (1, 0)",
                                    cancellationToken
                                )
                                .AsTask(),
                        "a script whose CREATE TABLE precedes a failing INSERT"
                    )
                    .ConfigureAwait(false);
                Check.True(partly.OutcomeUnknown, "an implicit commit before the script's failure makes the outcome unknown");
                Check.True(!partly.IsTransient, "a partly committed script is not transient");
            }
            finally
            {
                await connection
                    .ExecuteScriptAsync(
                        $"DROP TABLE IF EXISTS {table}, {created}; DROP PROCEDURE IF EXISTS {noArgument};"
                            + $"DROP PROCEDURE IF EXISTS {oneArgument}; DROP PROCEDURE IF EXISTS {output}",
                        CancellationToken.None
                    )
                    .ConfigureAwait(false);
            }
        }
    }

    // A34 and A35: LastInsertId for a command and per batch statement; RecordsAffected counts matched rows unless
    // Use Affected Rows is on.
    public static async Task Mysql_scripts_generated_keys_and_found_rows(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        string table = $"script_keys_{Guid.NewGuid().ToString("N")[..12]}";
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .ExecuteScriptAsync($"CREATE TABLE {table} (id INT AUTO_INCREMENT PRIMARY KEY, n INT)", cancellationToken)
                .ConfigureAwait(false);
            try
            {
                DatabaseCommand insert = connection.CreateCommand($"INSERT INTO {table} (n) VALUES (?)");
                insert.Parameters.Add(7);
                long commandKey;
                RowReader inserted = await insert.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (inserted.ConfigureAwait(false))
                    commandKey = inserted.LastInsertId;
                Check.Equal(
                    await KeyAsync(connection, table, 7, cancellationToken).ConfigureAwait(false),
                    commandKey,
                    "LastInsertId of a command's INSERT"
                );

                DatabaseBatch batch = connection.CreateBatch();
                batch.Add($"INSERT INTO {table} (n) VALUES (?)").Add(8);
                batch.Add($"INSERT INTO {table} (n) VALUES (?)").Add(9);
                var batchKeys = new List<long>();
                RowReader reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    do
                    {
                        batchKeys.Add(reader.LastInsertId);
                    } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));
                }

                long first = await KeyAsync(connection, table, 8, cancellationToken).ConfigureAwait(false);
                long second = await KeyAsync(connection, table, 9, cancellationToken).ConfigureAwait(false);
                Check.Equal($"{first} {second}", string.Join(' ', batchKeys), "LastInsertId of each INSERT of a batch");

                Check.Equal(
                    1L,
                    await SameValueAsync(connection, table, cancellationToken).ConfigureAwait(false),
                    "an UPDATE to the held value counts the matched row by default"
                );
                MySqlSourceOptions affectedRows = MySqlServers.Options(server);
                affectedRows.Pooling = false;
                affectedRows.UseAffectedRows = true;
                await using var affectedSource = new MySqlSource(affectedRows);
                DatabaseConnection affected = await affectedSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (affected.ConfigureAwait(false))
                {
                    Check.Equal(
                        0L,
                        await SameValueAsync(affected, table, cancellationToken).ConfigureAwait(false),
                        "an UPDATE to the held value counts no row with Use Affected Rows=true"
                    );
                }
            }
            finally
            {
                await connection
                    .ExecuteScriptAsync($"DROP TABLE IF EXISTS {table}", CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    // The first column of every row of every result, space-separated.
    private static async Task<string> ResultsAsync(DatabaseCommand command, CancellationToken cancellationToken)
    {
        var values = new List<long>();
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            do
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    values.Add(reader.GetInt64(0));
            } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

            Check.True(!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false), "no result after the last");
        }

        return string.Join(' ', values);
    }

    private static async Task<long> KeyAsync(
        DatabaseConnection connection,
        string table,
        int n,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand select = connection.CreateCommand($"SELECT id FROM {table} WHERE n = ?");
        select.Parameters.Add(n);
        RowReader reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"the row holding {n}");
            return reader.GetInt64(0);
        }
    }

    private static async Task<long> SameValueAsync(
        DatabaseConnection connection,
        string table,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand update = connection.CreateCommand($"UPDATE {table} SET n = 7 WHERE n = 7");
        return await update.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<long> CountAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
            return reader.GetInt64(0);
        }
    }
}
#endif
