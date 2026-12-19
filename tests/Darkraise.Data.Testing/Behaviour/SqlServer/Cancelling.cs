#if DATA_DRIVER_SQLSERVER
using System.Diagnostics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Cancelling
{
    // A24: a timeout and a cancelled token stop a WAITFOR through ATTENTION, and the connection runs the next command.
    public static async Task Sqlserver_cancelling_waitfor(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand timed = connection.CreateCommand("WAITFOR DELAY '00:00:10'");
            timed.Timeout = TimeSpan.FromSeconds(1);
            var watch = Stopwatch.StartNew();
            await Check
                .ThrowsAsync<DatabaseTimeoutException>(
                    () => timed.ExecuteAsync(cancellationToken).AsTask(),
                    "a WAITFOR past its timeout"
                )
                .ConfigureAwait(false);
            Check.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"the timeout ended the WAITFOR within 5 s ({watch.Elapsed})");
            Check.Equal(1, await ScalarAsync(connection, cancellationToken).ConfigureAwait(false), "SELECT 1 after the timeout");

            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cancel.CancelAfter(TimeSpan.FromSeconds(1));
            watch.Restart();
            await Check
                .ThrowsAsync<OperationCanceledException>(
                    () => connection.CreateCommand("WAITFOR DELAY '00:00:10'").ExecuteAsync(cancel.Token).AsTask(),
                    "a WAITFOR whose token is cancelled"
                )
                .ConfigureAwait(false);
            Check.True(
                watch.Elapsed < TimeSpan.FromSeconds(5),
                $"the cancellation ended the WAITFOR within 5 s ({watch.Elapsed})"
            );
            Check.Equal(
                1,
                await ScalarAsync(connection, cancellationToken).ConfigureAwait(false),
                "SELECT 1 after the cancellation"
            );
        }
    }

    // A25: the attention stops the whole batch request, and the wrap rolls back, so the inserts behind the wait never stand.
    public static async Task Sqlserver_cancelling_batch_timeout(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        options.CommandTimeout = TimeSpan.FromSeconds(2);
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            string table = "dbo.drcancel_" + Guid.NewGuid().ToString("N")[..12];
            await connection
                .CreateCommand($"CREATE TABLE {table} (id int PRIMARY KEY)")
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
            try
            {
                DatabaseBatch batch = connection.CreateBatch();
                batch.Add("WAITFOR DELAY '00:00:04'");
                batch.Add($"INSERT INTO {table} VALUES (@p0)").Add(1);
                batch.Add($"INSERT INTO {table} VALUES (@p0)").Add(2);
                await Check
                    .ThrowsAsync<DatabaseTimeoutException>(
                        () => batch.ExecuteAsync(cancellationToken).AsTask(),
                        "a batch whose first statement waits past the timeout"
                    )
                    .ConfigureAwait(false);
                // Implicit transactions left on would open one at the next command, which the pool would roll back.
                RowReader settings = await connection
                    .CreateCommand("SELECT @@OPTIONS & 2")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using (settings.ConfigureAwait(false))
                {
                    Check.True(await settings.ReadAsync(cancellationToken).ConfigureAwait(false), "@@OPTIONS returns a row");
                    Check.Equal(0, settings.GetInt32(0), "IMPLICIT_TRANSACTIONS after the timed-out batch");
                }
                RowReader reader = await connection
                    .CreateCommand($"SELECT COUNT(*) FROM {table}")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the count returns a row");
                    Check.Equal(0, reader.GetInt32(0), "the rows after the timed-out batch");
                }
            }
            finally
            {
                await connection.CreateCommand($"DROP TABLE {table}").ExecuteAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task<int> ScalarAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT 1 returns a row");
            return reader.GetInt32(0);
        }
    }
}
#endif
