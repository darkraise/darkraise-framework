#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Connecting
{
    public static async Task Mysql_connecting_select_one_from_options_and_string(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        MySqlSourceOptions withoutPassword = MySqlServers.Options(server);
        withoutPassword.Password = null;
        string keywords = $"{withoutPassword};Password={Quote(server.Password)}";

        await SelectOneAsync(new MySqlSource(MySqlServers.Options(server)), cancellationToken).ConfigureAwait(false);
        await SelectOneAsync(new MySqlSource(keywords), cancellationToken).ConfigureAwait(false);
    }

    public static async Task Mysql_connecting_init_connect_autocommit_is_overridden(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        string table = $"connecting_init_connect_{Guid.NewGuid():N}";
        await using var source = new MySqlSource(MySqlServers.Options(server));
        await ScriptAsync(source, $"CREATE TABLE {table} (id INT PRIMARY KEY)", cancellationToken).ConfigureAwait(false);
        try
        {
            DatabaseConnection admin = await MySqlServers.Admin(server, cancellationToken).ConfigureAwait(false);
            await using (admin.ConfigureAwait(false))
            {
                string? original = (
                    await QueryAsync(admin, "SELECT @@GLOBAL.init_connect", cancellationToken).ConfigureAwait(false)
                )[0][0];
                await admin
                    .ExecuteScriptAsync("SET GLOBAL init_connect='SET autocommit=0'", cancellationToken)
                    .ConfigureAwait(false);
                try
                {
                    DatabaseConnection writer = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                    await using (writer.ConfigureAwait(false))
                    {
                        // A command, not a script: a script's wrap would commit the INSERT whatever autocommit is.
                        await writer
                            .CreateCommand($"INSERT INTO {table} VALUES (1)")
                            .ExecuteAsync(cancellationToken)
                            .ConfigureAwait(false);
                        string? completion = (
                            await QueryAsync(writer, "SELECT @@completion_type", cancellationToken).ConfigureAwait(false)
                        )[0][0];
                        Check.Equal("NO_CHAIN", completion, "@@completion_type after the session setup");
                    }

                    DatabaseConnection reader = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        string? count = (
                            await QueryAsync(reader, $"SELECT COUNT(*) FROM {table}", cancellationToken).ConfigureAwait(false)
                        )[0][0];
                        Check.Equal("1", count, "rows another session sees after the lone INSERT's connection closed");
                    }
                }
                finally
                {
                    await admin
                        .ExecuteScriptAsync($"SET GLOBAL init_connect={Literal(original ?? "")}", CancellationToken.None)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            await ScriptAsync(source, $"DROP TABLE IF EXISTS {table}", CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task SelectOneAsync(MySqlSource source, CancellationToken cancellationToken)
    {
        await using (source.ConfigureAwait(false))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                List<string?[]> rows = await QueryAsync(connection, "SELECT 1", cancellationToken).ConfigureAwait(false);
                Check.Equal(1, rows.Count, "rows of SELECT 1");
                Check.Equal("1", rows[0][0], "SELECT 1");
            }
        }
    }

    private static async Task ScriptAsync(MySqlSource source, string sql, CancellationToken cancellationToken)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            await connection.ExecuteScriptAsync(sql, cancellationToken).ConfigureAwait(false);
    }

    // Statement execution arrives with the driver's commands; until then the driver's own text query reads the rows.
    private static ValueTask<List<string?[]>> QueryAsync(
        DatabaseConnection connection,
        string sql,
        CancellationToken cancellationToken
    ) => MySqlServers.Session(connection).QueryTextAsync(sql, cancellationToken);

    // A string literal under the default sql_mode, where a backslash escapes.
    private static string Literal(string value) =>
        $"'{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal)}'";

    // The keyword grammar's double quotes, the quote doubled inside.
    private static string Quote(string value) => $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
#endif
