#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The driver section's sample of src/Darkraise/Data/README.md: DriverDocumentationTests holds the README's code block
// equal to the lines between the two markers, and the behaviour suite runs them against every postgres server.
public static class Readme
{
    public static async Task Sample(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        List<string> notes = [];
        long inserted;
        DatabaseServerException? missing = null;

        // README:postgres-driver
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
        await using (connection)
        {
            await connection
                .CreateCommand("CREATE TEMP TABLE drt_notes (id int PRIMARY KEY, body text)")
                .ExecuteAsync(cancellation);

            DatabaseCommand insert = connection.CreateCommand("INSERT INTO drt_notes VALUES ($1, $2), ($3, $4)");
            insert.Parameters.Add(1);
            insert.Parameters.Add("first");
            insert.Parameters.Add(2);
            insert.Parameters.Add("second");
            inserted = await insert.ExecuteAsync(cancellation);

            DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM drt_notes WHERE id = ANY($1) ORDER BY id");
            select.Parameters.AddArray<int>([1, 2]);
            RowReader reader = await select.ExecuteReaderAsync(cancellation);
            await using (reader)
            {
                while (await reader.ReadAsync(cancellation))
                    notes.Add($"{reader.GetInt32(0)}: {reader.GetString(1)}");
            }

            try
            {
                await connection.CreateCommand("SELECT * FROM drt_missing").ExecuteAsync(cancellation);
            }
            catch (DatabaseServerException error)
            {
                // error.Message: "The server reported 42P01 (undefined_table), severity ERROR."
                // error.MessageText: the server's own text, "relation \"drt_missing\" does not exist".
                missing = error;
            }
        }
        // README:end

        Check.Equal(2L, inserted, "the rows the INSERT reports");
        Check.Equal("1: first|2: second", string.Join('|', notes), "the rows read back");
        Check.True(missing is not null, "a missing table throws DatabaseServerException");
        Check.Equal("42P01", missing!.SqlState, "the missing table's SQLSTATE");
        Check.Equal("The server reported 42P01 (undefined_table), severity ERROR.", missing.Message, "the message");
        Check.Equal("relation \"drt_missing\" does not exist", missing.MessageText, "the server's text");
    }
}
#endif
