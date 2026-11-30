#if DATA_DRIVER_POSTGRES
using System.Diagnostics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Cancelling
{
    public static async Task Sleep_timeout_and_token(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand timed = connection.CreateCommand("SELECT pg_sleep(10)");
            timed.Timeout = TimeSpan.FromSeconds(1);
            var clock = Stopwatch.StartNew();
            await Check
                .ThrowsAsync<DatabaseTimeoutException>(
                    () => timed.ExecuteAsync(cancellation).AsTask(),
                    "pg_sleep(10) with a 1 s command timeout"
                )
                .ConfigureAwait(false);
            Check.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"the timeout ended the command after {clock.Elapsed}");
            Check.Equal(2, await SelectTwoAsync(connection, cancellation).ConfigureAwait(false), "SELECT 2 after the timeout");

            using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            token.CancelAfter(TimeSpan.FromSeconds(1));
            clock.Restart();
            await Check
                .ThrowsAsync<OperationCanceledException>(
                    () => connection.CreateCommand("SELECT pg_sleep(10)").ExecuteAsync(token.Token).AsTask(),
                    "pg_sleep(10) with a token cancelled after 1 s"
                )
                .ConfigureAwait(false);
            Check.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"the token ended the command after {clock.Elapsed}");
            Check.Equal(2, await SelectTwoAsync(connection, cancellation).ConfigureAwait(false), "SELECT 2 after the cancel");
        }
    }

    // Reads every row of every result, so a leftover answer of the cancelled command would show as an extra row or result.
    private static async Task<int> SelectTwoAsync(DatabaseConnection connection, CancellationToken cancellation)
    {
        RowReader reader = await connection.CreateCommand("SELECT 2").ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a row");
            int value = reader.GetInt32(0);
            Check.True(!await reader.ReadAsync(cancellation).ConfigureAwait(false), "exactly one row");
            Check.True(!await reader.NextResultAsync(cancellation).ConfigureAwait(false), "exactly one result");
            return value;
        }
    }
}
#endif
