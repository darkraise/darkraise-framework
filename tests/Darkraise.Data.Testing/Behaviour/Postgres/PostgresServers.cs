using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

/// <summary>Builds the driver's options for an announced PostgreSQL server.</summary>
public static class PostgresServers
{
    /// <param name="role">A role of the servers file; null connects as the server's own user.</param>
    public static PostgresSourceOptions Options(DatabaseServer server, string? role = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (role is not null)
            throw new ArgumentException("The servers file lists no roles yet; connect as the server's own user.", nameof(role));
        return new PostgresSourceOptions
        {
            Host = server.Host,
            Port = server.Port,
            Database = server.Database,
            Username = server.User,
            Password = server.Password,
            SslMode = PostgresSslMode.Disable,
        };
    }
}
