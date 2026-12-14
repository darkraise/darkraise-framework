#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// The SQL Server driver sample of src/Darkraise/Data/README.md: DriverDocumentationTests holds the README code block
// equal to the lines between the markers, and the behaviour suite runs them against every sqlserver server.
public static class Readme
{
    public static async Task Sqlserver_readme_driver_sample(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        List<string> notes = [];
        long inserted;
        DatabaseServerException? missing = null;

        // README:sqlserver-driver
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
        await using (connection)
        {
            // A command without parameters runs at session scope, so the #temp table outlives it.
            await connection
                .CreateCommand("CREATE TABLE #notes (id int IDENTITY PRIMARY KEY, body nvarchar(100))")
                .ExecuteAsync(cancellation);

            // Parameters are named @p0, @p1, ... in the order they are added; the statement runs in sp_executesql.
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO #notes (body) VALUES (@p0), (@p1)");
            insert.Parameters.Add("first");
            insert.Parameters.Add("second");
            inserted = await insert.ExecuteAsync(cancellation);

            DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM #notes WHERE id >= @p0 ORDER BY id");
            select.Parameters.Add(1);
            RowReader reader = await select.ExecuteReaderAsync(cancellation);
            await using (reader)
            {
                while (await reader.ReadAsync(cancellation))
                    notes.Add($"{reader.GetInt32(0)}: {reader.GetString(1)}");
            }

            try
            {
                await connection.CreateCommand("SELECT * FROM dbo.drt_missing").ExecuteAsync(cancellation);
            }
            catch (DatabaseServerException error)
            {
                // error.ErrorNumber: 208; error.Message: "SQL Server error 208, class 16, state 1, ...: Invalid object
                // name 'dbo.drt_missing'.", the server's text included because 208 is on the allowlist.
                missing = error;
            }
        }
        // README:end

        Check.Equal(2L, inserted, "the rows the INSERT added");
        Check.Equal("1: first|2: second", string.Join('|', notes), "the rows read back");
        Check.Equal(208, missing?.ErrorNumber, "the missing table's error number");
        Check.True(
            missing?.Message.StartsWith("SQL Server error 208, class 16, ", StringComparison.Ordinal) == true
                && missing.Message.EndsWith(": Invalid object name 'dbo.drt_missing'.", StringComparison.Ordinal),
            $"the missing table's message: {missing?.Message}"
        );
    }
}
#endif
