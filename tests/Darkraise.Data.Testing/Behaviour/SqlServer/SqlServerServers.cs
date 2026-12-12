#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class SqlServerServers
{
    // Options for the server's default user, a named role, or (role "integrated" on an integrated entry) the runner's
    // own login. The server's certificate is trusted without validation; a test of validation sets Root Certificate.
    public static SqlServerSourceOptions Options(
        DatabaseServer server,
        string? role = null,
        SqlServerEncrypt encrypt = SqlServerEncrypt.Mandatory
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        var options = new SqlServerSourceOptions
        {
            DataSource = $"{server.Host},{server.Port}",
            InitialCatalog = server.Database,
            Encrypt = encrypt,
            TrustServerCertificate = true,
        };
        if (role == "integrated" && server.Integrated)
        {
            options.IntegratedSecurity = true;
            return options;
        }

        DatabaseRole? login = null;
        if (role is not null && !server.Roles.TryGetValue(role, out login))
            throw new ArgumentException($"The servers file lists no role {role} for {server.Id}.", nameof(role));
        options.UserId = login?.User ?? server.User;
        options.Password = login?.Password ?? server.Password;
        return options;
    }

    // Whether a test that needs the server's CA may run: the Windows Express entry has none.
    public static bool RequiresCa(DatabaseServer server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return server.Ca is not null;
    }

    // The session behind a connection the source opened: a pooled rent's connection, or the unpooled connection itself.
    internal static SqlServerConnection Session(DatabaseConnection connection) =>
        connection is SqlServerLease lease ? lease.Connection : (SqlServerConnection)connection;

    public static async Task<DatabaseConnection> Admin(DatabaseServer server, CancellationToken cancellationToken = default)
    {
        SqlServerSourceOptions options = Options(server, "admin");
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        return await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }
}
#endif
