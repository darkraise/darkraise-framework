#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

/// <summary>Builds the driver's options for an announced PostgreSQL server.</summary>
public static class PostgresServers
{
    /// <summary>Options that connect over TLS, validating the server's certificate against the servers file's CA.</summary>
    /// <param name="server">The server of the servers file.</param>
    /// <param name="role">A key of the server's roles (<c>scram</c>, <c>password</c>, <c>md5</c>, <c>scram_nfkc</c>); null connects as the server's own user.</param>
    public static PostgresSourceOptions Options(DatabaseServer server, string? role = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        DatabaseRole? login = null;
        if (role is not null && !server.Roles.TryGetValue(role, out login))
            throw new ArgumentException($"The servers file lists no role {role} for {server.Id}.", nameof(role));
        return new PostgresSourceOptions
        {
            Host = server.Host,
            Port = server.Port,
            Database = server.Database,
            Username = login?.User ?? server.User,
            Password = login?.Password ?? server.Password,
            SslMode = PostgresSslMode.VerifyFull,
            RootCertificate = server.Ca,
        };
    }
}
#endif
