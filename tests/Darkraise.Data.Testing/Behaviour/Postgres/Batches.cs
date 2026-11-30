#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Batches
{
    public static async Task One_round_trip_and_statement_index(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        int writes = 0;
        options.WriteObserver = _ => Interlocked.Increment(ref writes);
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await CreateTableAsync(connection, cancellation).ConfigureAwait(false);

            Volatile.Write(ref writes, 0);
            long total = await Inserts(connection, 1, 2, 3).ExecuteAsync(cancellation).ConfigureAwait(false);
            Check.Equal(1, Volatile.Read(ref writes), "socket writes for a batch of three inserts");
            Check.Equal(3L, total, "the batch's sum of affected rows");

            RowReader reader = await Inserts(connection, 4, 5, 6).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            int results = 0;
            await using (reader.ConfigureAwait(false))
            {
                do
                {
                    while (await reader.ReadAsync(cancellation).ConfigureAwait(false)) { }

                    Check.Equal(1L, reader.RecordsAffected, "an insert's RecordsAffected");
                    results++;
                } while (await reader.NextResultAsync(cancellation).ConfigureAwait(false));
            }

            Check.Equal(3, results, "results of a batch of three inserts");

            DatabaseServerException failure = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => Inserts(connection, 7, 1, 8).ExecuteAsync(cancellation).AsTask(),
                    "a batch whose second insert repeats a key"
                )
                .ConfigureAwait(false);
            Check.Equal("23505", failure.SqlState, "the failing statement's SQLSTATE");
            Check.Equal((int?)1, failure.StatementIndex, "the failing statement's index");
            Check.Equal(6L, await CountAsync(connection, cancellation).ConfigureAwait(false), "rows after the failed batch");

            RowReader early = await Inserts(connection, 7, 8, 9).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (early.ConfigureAwait(false))
            {
                Check.True(!await early.ReadAsync(cancellation).ConfigureAwait(false), "an insert returns no rows");
            }

            Check.Equal(
                9L,
                await CountAsync(connection, cancellation).ConfigureAwait(false),
                "rows after a reader disposed early"
            );
        }
    }

    public static async Task Copy_is_refused(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await CreateTableAsync(connection, cancellation).ConfigureAwait(false);
            await Check
                .ThrowsAsync<NotSupportedException>(
                    () => connection.CreateCommand("COPY drt_batch FROM STDIN").ExecuteAsync(cancellation).AsTask(),
                    "COPY FROM STDIN as a command"
                )
                .ConfigureAwait(false);
            Check.Equal(0L, await CountAsync(connection, cancellation).ConfigureAwait(false), "rows after a refused COPY");

            DatabaseBatch copyLast = connection.CreateBatch();
            copyLast.Add("INSERT INTO drt_batch VALUES (1, 'a')");
            copyLast.Add("COPY drt_batch FROM STDIN");
            RowReader early = await copyLast.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await early.DisposeAsync().ConfigureAwait(false);
            Check.Equal(
                0L,
                await CountAsync(connection, cancellation).ConfigureAwait(false),
                "rows after disposing a batch reader before its COPY"
            );

            await Check
                .ThrowsAsync<DatabaseProtocolException>(
                    () => connection.CreateCommand("COPY drt_batch TO STDOUT").ExecuteAsync(cancellation).AsTask(),
                    "COPY TO STDOUT"
                )
                .ConfigureAwait(false);
            await ExpectBrokenAsync(connection, "COPY TO STDOUT", cancellation).ConfigureAwait(false);
        }

        DatabaseConnection second = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (second.ConfigureAwait(false))
        {
            await CreateTableAsync(second, cancellation).ConfigureAwait(false);
            DatabaseBatch batch = second.CreateBatch();
            batch.Add("INSERT INTO drt_batch VALUES (1, 'a')");
            batch.Add("COPY drt_batch FROM STDIN");
            batch.Add("INSERT INTO drt_batch VALUES (2, 'b')");
            await Check
                .ThrowsAsync<NotSupportedException>(() => batch.ExecuteAsync(cancellation).AsTask(), "COPY FROM STDIN in a batch")
                .ConfigureAwait(false);
            await ExpectBrokenAsync(second, "COPY FROM STDIN in a batch", cancellation).ConfigureAwait(false);
        }
    }

    private static async Task CreateTableAsync(DatabaseConnection connection, CancellationToken cancellation) =>
        await connection
            .CreateCommand("CREATE TEMP TABLE drt_batch (id int CONSTRAINT drt_batch_pk PRIMARY KEY, name text)")
            .ExecuteAsync(cancellation)
            .ConfigureAwait(false);

    private static async Task ExpectBrokenAsync(DatabaseConnection connection, string after, CancellationToken cancellation) =>
        await Check
            .ThrowsAsync<DatabaseConnectionException>(
                () => connection.CreateCommand("SELECT 1").ExecuteAsync(cancellation).AsTask(),
                "a command after " + after
            )
            .ConfigureAwait(false);

    private static DatabaseBatch Inserts(DatabaseConnection connection, params int[] keys)
    {
        DatabaseBatch batch = connection.CreateBatch();
        foreach (int key in keys)
        {
            ParameterWriter parameters = batch.Add("INSERT INTO drt_batch VALUES ($1, $2)");
            parameters.Add(key);
            parameters.Add("row " + key.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return batch;
    }

    private static async Task<long> CountAsync(DatabaseConnection connection, CancellationToken cancellation)
    {
        RowReader reader = await connection
            .CreateCommand("SELECT count(*) FROM drt_batch")
            .ExecuteReaderAsync(cancellation)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a count row");
            return reader.GetInt64(0);
        }
    }
}
#endif
