#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Preparing
{
    private const string Query = "SELECT * FROM drt_prepare WHERE id = 1";

    public static async Task Deallocate_and_alter_table(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        var firstBytes = new List<byte>();
        options.WriteObserver = bytes =>
        {
            lock (firstBytes)
            {
                firstBytes.Add(bytes.Span[0]);
            }
        };
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await ExecuteAsync(connection, "CREATE TEMP TABLE drt_prepare (id int, v int)", cancellation).ConfigureAwait(false);
            await ExecuteAsync(connection, "INSERT INTO drt_prepare VALUES (1, 7)", cancellation).ConfigureAwait(false);

            await PrepareAsync(connection, firstBytes, cancellation).ConfigureAwait(false);
            await ExecuteAsync(connection, "DEALLOCATE ALL", cancellation).ConfigureAwait(false);
            Check.Equal(
                7L,
                await ValueAsync(connection, cancellation).ConfigureAwait(false),
                "a deallocated query outside a transaction"
            );

            await PrepareAsync(connection, firstBytes, cancellation).ConfigureAwait(false);
            await ExecuteAsync(connection, "DEALLOCATE ALL", cancellation).ConfigureAwait(false);
            await ExpectFailureInTransactionAsync(connection, "26000", cancellation).ConfigureAwait(false);
            Check.Equal(
                7L,
                await ValueAsync(connection, cancellation).ConfigureAwait(false),
                "a deallocated query after the rollback"
            );

            await PrepareAsync(connection, firstBytes, cancellation).ConfigureAwait(false);
            await ExecuteAsync(connection, "ALTER TABLE drt_prepare ALTER COLUMN v TYPE bigint", cancellation)
                .ConfigureAwait(false);
            Check.Equal(
                7L,
                await ValueAsync(connection, cancellation).ConfigureAwait(false),
                "an altered query outside a transaction"
            );

            await PrepareAsync(connection, firstBytes, cancellation).ConfigureAwait(false);
            await ExecuteAsync(connection, "BEGIN", cancellation).ConfigureAwait(false);
            await ExecuteAsync(connection, "ALTER TABLE drt_prepare ALTER COLUMN v TYPE text", cancellation)
                .ConfigureAwait(false);
            await ExpectFailureInTransactionAsync(connection, "0A000", cancellation, begin: false).ConfigureAwait(false);
            Check.Equal(
                7L,
                await ValueAsync(connection, cancellation).ConfigureAwait(false),
                "an altered query after the rollback"
            );
        }
    }

    // Runs the query until an execution is sent as Bind, Execute and Sync alone, which only a prepared statement is.
    private static async Task PrepareAsync(DatabaseConnection connection, List<byte> firstBytes, CancellationToken cancellation)
    {
        for (int i = 0; i < 3; i++)
        {
            lock (firstBytes)
            {
                firstBytes.Clear();
            }

            Check.Equal(7L, await ValueAsync(connection, cancellation).ConfigureAwait(false), "the query's value");
        }

        lock (firstBytes)
        {
            Check.Equal((byte)'B', firstBytes[0], "the first message of a prepared execution");
        }
    }

    private static async Task ExpectFailureInTransactionAsync(
        DatabaseConnection connection,
        string sqlState,
        CancellationToken cancellation,
        bool begin = true
    )
    {
        if (begin)
        {
            await ExecuteAsync(connection, "BEGIN", cancellation).ConfigureAwait(false);
        }

        DatabaseServerException failure = await Check
            .ThrowsAsync<DatabaseServerException>(
                () => ValueAsync(connection, cancellation),
                "a stale statement in a transaction"
            )
            .ConfigureAwait(false);
        Check.Equal(sqlState, failure.SqlState, "the stale statement's SQLSTATE");
        await ExecuteAsync(connection, "ROLLBACK", cancellation).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(DatabaseConnection connection, string sql, CancellationToken cancellation) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellation).ConfigureAwait(false);

    private static async Task<long> ValueAsync(DatabaseConnection connection, CancellationToken cancellation)
    {
        RowReader reader = await connection.CreateCommand(Query).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a row");
            return reader.GetInt64(1);
        }
    }
}
#endif
