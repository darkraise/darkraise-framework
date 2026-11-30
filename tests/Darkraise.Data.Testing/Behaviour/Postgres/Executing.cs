#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Executing
{
    public static async Task Select_one_and_parameters(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader one = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (one.ConfigureAwait(false))
            {
                Check.True(await one.ReadAsync(cancellation).ConfigureAwait(false), "SELECT 1 returns a row");
                Check.Equal(1, one.GetInt32(0), "SELECT 1");
            }

            // The first column is named, so ?column? names only the second.
            DatabaseCommand command = connection.CreateCommand("SELECT $1::int8 + 1 AS sum, $2");
            command.Parameters.Add(41L);
            command.Parameters.Add("ü");
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the parameter query returns a row");
                Check.Equal(42L, reader.GetInt64(0), "$1::int8 + 1");
                Check.Equal("ü", reader.GetString(1), "$2");
                Check.Equal("?column?", reader.GetFieldName(1), "the second column's name");
                Check.Equal(1, reader.GetOrdinal("?column?"), "the ordinal of ?column?");
                Check.True(!await reader.ReadAsync(cancellation).ConfigureAwait(false), "one row only");
                Check.Equal(1L, reader.RecordsAffected, "RecordsAffected");
            }
        }
    }
}
#endif
