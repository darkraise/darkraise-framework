#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Batches
{
    // A11 and A42: the wrap makes a batch's DML all-or-nothing, and a statement that committed implicitly before a
    // failure makes the outcome unknown.
    public static async Task Mysql_batches_all_or_nothing(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string table = $"batch_{suffix}";
        string created = $"batch_ddl_{suffix}";
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .ExecuteScriptAsync($"CREATE TABLE {table} (id INT PRIMARY KEY)", cancellationToken)
                .ConfigureAwait(false);
            try
            {
                await connection.ExecuteScriptAsync($"INSERT INTO {table} VALUES (2)", cancellationToken).ConfigureAwait(false);
                DatabaseBatch batch = connection.CreateBatch();
                foreach (int id in new[] { 1, 2, 3 })
                {
                    batch.Add($"INSERT INTO {table} VALUES (?)").Add(id);
                }

                DatabaseServerException duplicate = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => batch.ExecuteAsync(cancellationToken).AsTask(),
                        "a batch whose second INSERT violates the key"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1062, duplicate.ErrorNumber, "the batch's error number");
                Check.Equal(1, duplicate.StatementIndex, "the failing statement's index");
                Check.True(!duplicate.OutcomeUnknown, "a rolled-back wrap leaves a known outcome");
                Check.Equal(
                    0L,
                    await CountAsync(connection, $"SELECT COUNT(*) FROM {table} WHERE id IN (1, 3)", cancellationToken)
                        .ConfigureAwait(false),
                    "rows of the failed batch"
                );

                DatabaseBatch ddl = connection.CreateBatch();
                ddl.Add($"CREATE TABLE {created} (id INT)");
                ddl.Add($"INSERT INTO {table} VALUES (?)").Add(2);
                DatabaseServerException partly = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => ddl.ExecuteAsync(cancellationToken).AsTask(),
                        "a batch whose CREATE TABLE precedes a failing INSERT"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1, partly.StatementIndex, "the failing statement's index after DDL");
                Check.True(partly.OutcomeUnknown, "an implicit commit before the failure makes the outcome unknown");
                Check.True(!partly.IsTransient, "partly committed work is not transient");
                Check.Equal(
                    1L,
                    await CountAsync(
                            connection,
                            $"SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = '{created}'",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the table the implicit commit kept"
                );
            }
            finally
            {
                await connection
                    .ExecuteScriptAsync($"DROP TABLE IF EXISTS {table}, {created}", CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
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
