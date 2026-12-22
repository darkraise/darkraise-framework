#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Connecting
{
    // A1's connect half: the options and the same server as a SqlClient-style string both log in and pass the session
    // check.
    public static async Task Sqlserver_connecting_opens_from_options_and_string(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        await OpenAndCloseAsync(new SqlServerSource(SqlServerServers.Options(server)), cancellationToken).ConfigureAwait(false);
        await OpenAndCloseAsync(new SqlServerSource(Keywords(server)), cancellationToken).ConfigureAwait(false);
    }

    // The server as a SqlClient-style connection string.
    internal static string Keywords(DatabaseServer server) =>
        $"Data Source={server.Host},{server.Port};Initial Catalog={server.Database};User ID={server.User};"
        + $"Password={Quote(server.Password)};TrustServerCertificate=true";

    // A7: a wrong password is 18456 and an unknown database 4060, each the inner exception of a connection failure.
    public static async Task Sqlserver_connecting_wrong_password_and_database(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions wrongPassword = SqlServerServers.Options(server);
        wrongPassword.Password = server.Password + "-wrong";
        await RefusedAsync(wrongPassword, 18456, "a wrong password", cancellationToken).ConfigureAwait(false);

        SqlServerSourceOptions unknownDatabase = SqlServerServers.Options(server);
        unknownDatabase.InitialCatalog = $"darkraise_missing_{Guid.NewGuid():N}";
        await RefusedAsync(unknownDatabase, 4060, "an unknown Initial Catalog", cancellationToken).ConfigureAwait(false);
    }

    private static async Task OpenAndCloseAsync(SqlServerSource source, CancellationToken cancellationToken)
    {
        await using (source.ConfigureAwait(false))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task RefusedAsync(
        SqlServerSourceOptions options,
        int errorNumber,
        string what,
        CancellationToken cancellationToken
    )
    {
        options.Pooling = false;
        DatabaseConnectionException refused = await Check
            .ThrowsAsync<DatabaseConnectionException>(
                () => OpenAndCloseAsync(new SqlServerSource(options), cancellationToken),
                what
            )
            .ConfigureAwait(false);
        Check.Equal(
            errorNumber,
            (refused.InnerException as DatabaseServerException)?.ErrorNumber,
            $"the error number for {what}"
        );
        Check.Equal(false, refused.IsTransient, $"IsTransient for {what}");
    }

    private static string Quote(string value) => $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
#endif
