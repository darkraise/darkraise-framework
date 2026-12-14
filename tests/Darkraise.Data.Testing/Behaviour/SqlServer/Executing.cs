#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Executing
{
    private const string Text = "Grüße, 世界";
    private const long Big = 1L << 40;

    // A42's single-command part: one result per COLMETADATA, counts before a call's first COLMETADATA belonging to it.
    public static async Task Sqlserver_executing_results_by_statement(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .CreateCommand("CREATE TABLE #t (id int, v int); INSERT INTO #t VALUES (1, 1), (2, 2); CREATE TABLE #t2 (id int)")
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);

            RowReader update = await connection
                .CreateCommand("SET NOCOUNT OFF; UPDATE #t SET v = v")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (update.ConfigureAwait(false))
            {
                Check.Equal(0, update.FieldCount, "the UPDATE result's FieldCount");
                Check.True(!await update.ReadAsync(cancellationToken).ConfigureAwait(false), "the UPDATE returns no row");
                Check.Equal(2L, update.RecordsAffected, "the UPDATE's RecordsAffected");
                Check.True(!await update.NextResultAsync(cancellationToken).ConfigureAwait(false), "SET; UPDATE is one result");
            }

            RowReader two = await connection
                .CreateCommand("SELECT 1; SELECT 2")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (two.ConfigureAwait(false))
            {
                Check.True(await two.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT 1 returns a row");
                Check.Equal(1, two.GetInt32(0), "SELECT 1");
                Check.True(!await two.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT 1 returns one row");
                Check.True(await two.NextResultAsync(cancellationToken).ConfigureAwait(false), "SELECT 2 is a second result");
                Check.True(await two.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT 2 returns a row");
                Check.Equal(2, two.GetInt32(0), "SELECT 2");
                Check.True(
                    !await two.NextResultAsync(cancellationToken).ConfigureAwait(false),
                    "SELECT 1; SELECT 2 is two results"
                );
            }

            RowReader output = await connection
                .CreateCommand(
                    "DECLARE @t TABLE(id int); INSERT INTO #t2 OUTPUT inserted.id INTO @t VALUES (1); SELECT id FROM @t"
                )
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (output.ConfigureAwait(false))
            {
                Check.True(await output.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT id FROM @t returns a row");
                Check.Equal(1, output.GetInt32(0), "the row OUTPUT INTO @t kept");
                Check.True(!await output.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT id FROM @t returns one row");
                Check.Equal(1L, output.RecordsAffected, "the INSERT's count, which arrived before the SELECT's COLMETADATA");
                Check.True(
                    !await output.NextResultAsync(cancellationToken).ConfigureAwait(false),
                    "DECLARE; INSERT … OUTPUT INTO; SELECT is one result"
                );
            }
        }
    }

    // A13's first types: int, bigint, nvarchar and NULL through a parameter and a column, read back by a parameterless
    // and a parameterized command; tinyint and smallint widened.
    public static async Task Sqlserver_executing_first_codecs(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .CreateCommand("CREATE TABLE #c (i int, b bigint, s nvarchar(100), n int)")
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO #c (i, b, s, n) VALUES (@p0, @p1, @p2, @p3)");
            insert.Parameters.Add(-42);
            insert.Parameters.Add(Big);
            insert.Parameters.Add(Text);
            insert.Parameters.AddNull(ScalarKind.Int32);
            Check.Equal(1L, await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false), "the INSERT's count");

            await ReadBackAsync(
                    connection.CreateCommand("SELECT i, b, s, n FROM #c"),
                    "a parameterless SELECT",
                    cancellationToken
                )
                .ConfigureAwait(false);
            DatabaseCommand filtered = connection.CreateCommand("SELECT i, b, s, n FROM #c WHERE b = @p0");
            filtered.Parameters.Add(Big);
            await ReadBackAsync(filtered, "a parameterized SELECT", cancellationToken).ConfigureAwait(false);

            string longText = new string('x', 5_000) + "é";
            DatabaseCommand echo = connection.CreateCommand("SELECT @p0, @p1, @p2, @p3, @p4, LEN(@p5), @p5");
            echo.Parameters.Add(-42);
            echo.Parameters.Add(Big);
            echo.Parameters.Add(Text);
            echo.Parameters.AddNull(ScalarKind.String);
            echo.Parameters.AddNull();
            echo.Parameters.Add(longText);
            RowReader echoed = await echo.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (echoed.ConfigureAwait(false))
            {
                Check.True(await echoed.ReadAsync(cancellationToken).ConfigureAwait(false), "the echo returns a row");
                Check.Equal(-42, echoed.GetInt32(0), "an int parameter echoed");
                Check.Equal(Big, echoed.GetInt64(1), "a bigint parameter echoed");
                Check.Equal(Text, echoed.GetString(2), "an nvarchar parameter echoed");
                Check.True(echoed.IsNull(3), "AddNull(String) echoed as NULL");
                Check.True(echoed.IsNull(4), "AddNull() echoed as NULL");
                Check.Equal(5_001L, echoed.GetInt64(5), "LEN of an nvarchar(max) parameter");
                Check.Equal(longText, echoed.GetString(6), "an nvarchar(max) parameter echoed");
            }

            RowReader narrow = await connection
                .CreateCommand("SELECT CAST(200 AS tinyint), CAST(-3 AS smallint)")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (narrow.ConfigureAwait(false))
            {
                Check.True(await narrow.ReadAsync(cancellationToken).ConfigureAwait(false), "the narrow integers return a row");
                Check.Equal((short)200, narrow.GetInt16(0), "a tinyint through GetInt16");
                Check.Equal(200L, narrow.GetInt64(0), "a tinyint through GetInt64");
                Check.Equal(-3, narrow.GetInt32(1), "a smallint through GetInt32");
            }
        }
    }

    // A1's query half: a connection from the options and one from the SqlClient-style string each run SELECT 1.
    public static async Task Sqlserver_executing_select_one_from_options_and_string(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        await SelectOneAsync(new SqlServerSource(SqlServerServers.Options(server)), "the options", cancellationToken)
            .ConfigureAwait(false);
        await SelectOneAsync(new SqlServerSource(Connecting.Keywords(server)), "the connection string", cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task ReadBackAsync(DatabaseCommand command, string what, CancellationToken cancellationToken)
    {
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{what} returns a row");
            Check.Equal(-42, reader.GetInt32(0), $"the int column through {what}");
            Check.Equal(-42L, reader.GetInt64(0), $"the int column widened through {what}");
            Check.Equal(Big, reader.GetInt64(1), $"the bigint column through {what}");
            Check.Equal(Text, reader.GetString(2), $"the nvarchar column through {what}");
            Check.True(reader.IsNull(3), $"the NULL column through {what}");
            Check.True(!await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{what} returns one row");
        }
    }

    private static async Task SelectOneAsync(SqlServerSource source, string what, CancellationToken cancellationToken)
    {
        await using (source.ConfigureAwait(false))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                RowReader reader = await connection
                    .CreateCommand("SELECT 1")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    Check.True(
                        await reader.ReadAsync(cancellationToken).ConfigureAwait(false),
                        $"SELECT 1 from {what} returns a row"
                    );
                    Check.Equal(1, reader.GetInt32(0), $"SELECT 1 from {what}");
                }
            }
        }
    }
}
#endif
