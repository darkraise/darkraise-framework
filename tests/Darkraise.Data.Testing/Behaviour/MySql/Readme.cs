#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// The MySQL driver sample of src/Darkraise/Data/README.md: DriverDocumentationTests holds the README's code block
// equal to the lines between the markers, and the behaviour suite runs them against every mysql server.
public static class Readme
{
    public static async Task Mysql_readme_driver_sample(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        MySqlSourceOptions options = MySqlServers.Options(server);
        List<string> notes = [];
        long firstId;
        DatabaseServerException? missing = null;

        // README:mysql-driver
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
        await using (connection)
        {
            await connection
                .CreateCommand("CREATE TEMPORARY TABLE drt_notes (id INT AUTO_INCREMENT PRIMARY KEY, body TEXT)")
                .ExecuteAsync(cancellation);

            DatabaseCommand insert = connection.CreateCommand("INSERT INTO drt_notes (body) VALUES (?), (?)");
            insert.Parameters.Add("first");
            insert.Parameters.Add("second");
            RowReader inserted = await insert.ExecuteReaderAsync(cancellation);
            await using (inserted)
            {
                // The id of the first row a multi-row INSERT added, as LAST_INSERT_ID() reports it.
                firstId = inserted.LastInsertId;
            }

            DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM drt_notes WHERE id >= ? ORDER BY id");
            select.Parameters.Add(firstId);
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
                // error.ErrorNumber: 1146; error.SqlState: "42S02".
                // error.Message: "1146 ER_NO_SUCH_TABLE 42S02: Table '<database>.drt_missing' doesn't exist", the
                // server's text included because 1146 is on the allowlist of texts that quote no value.
                missing = error;
            }
        }
        // README:end

        Check.Equal(1L, firstId, "the first id the INSERT added");
        Check.Equal("1: first|2: second", string.Join('|', notes), "the rows read back");
        Check.Equal(1146, missing?.ErrorNumber, "the missing table's error number");
        Check.Equal("42S02", missing?.SqlState, "the missing table's SQLSTATE");
        Check.True(
            missing?.Message.StartsWith("1146 ER_NO_SUCH_TABLE 42S02: Table '", StringComparison.Ordinal) == true,
            "the missing table's message"
        );
    }
}
#endif
