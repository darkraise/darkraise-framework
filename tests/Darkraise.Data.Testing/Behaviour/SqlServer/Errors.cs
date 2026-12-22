#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Errors
{
    private const string Key = "dup-key-4711";

    // A11, A12: a real duplicate insert raises 2627 with 23000, and the default keeps the key value out of the message.
    public static async Task Sqlserver_errors_duplicate_key(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .CreateCommand("CREATE TABLE #dup (k nvarchar(40) PRIMARY KEY)")
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO #dup (k) VALUES (@p0)");
            insert.Parameters.Add(Key);
            await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false);

            DatabaseCommand again = connection.CreateCommand("INSERT INTO #dup (k) VALUES (@p0)");
            again.Parameters.Add(Key);
            DatabaseServerException duplicate = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => again.ExecuteAsync(cancellationToken).AsTask(),
                    "the second insert of the same key"
                )
                .ConfigureAwait(false);
            Check.Equal(2627, duplicate.ErrorNumber, "the duplicate's ErrorNumber");
            Check.Equal("23000", duplicate.SqlState, "the duplicate's SqlState");
            Check.Equal("ERROR", duplicate.Severity, "the duplicate's Severity");
            Check.True(duplicate.MessageText is null, "the duplicate's MessageText is null under the default");
            Check.True(
                !duplicate.Message.Contains(Key, StringComparison.Ordinal)
                    && !duplicate.ToString().Contains(Key, StringComparison.Ordinal),
                "the duplicate's message holds no key value"
            );
            Check.True(
                !duplicate.IsTransient && !duplicate.OutcomeUnknown,
                "a duplicate is neither transient nor of unknown outcome"
            );
            Check.True(!connection.IsBroken, "the connection survives the error");
            RowReader count = await connection
                .CreateCommand("SELECT COUNT(*) FROM #dup")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (count.ConfigureAwait(false))
            {
                Check.True(await count.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT COUNT(*) returns a row");
                Check.Equal(1, count.GetInt32(0), "rows after the failed insert");
            }
        }

        SqlServerSourceOptions detailed = SqlServerServers.Options(server);
        detailed.Pooling = false;
        detailed.IncludeErrorDetail = true;
        await using var detailSource = new SqlServerSource(detailed);
        DatabaseConnection detailConnection = await detailSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (detailConnection.ConfigureAwait(false))
        {
            DatabaseServerException missing = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () =>
                        detailConnection
                            .CreateCommand($"SELECT '{Key}' FROM dbo.no_such_table_4711")
                            .ExecuteAsync(cancellationToken)
                            .AsTask(),
                    "a query of a missing table"
                )
                .ConfigureAwait(false);
            Check.Equal(208, missing.ErrorNumber, "the missing table's ErrorNumber");
            Check.True(
                missing.MessageText?.Contains("no_such_table_4711", StringComparison.Ordinal) == true,
                "Include Error Detail carries the server's text"
            );
        }
    }
}
#endif
