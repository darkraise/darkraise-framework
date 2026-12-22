#if DATA_DRIVER_MYSQL
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.MySql;

/// <summary>Builds the driver's options for an announced MySQL server.</summary>
public static class MySqlServers
{
    /// <summary>Options for the server's own user or one of its roles.</summary>
    /// <param name="server">The server of the servers file.</param>
    /// <param name="role">A key of the server's roles (<c>sha2</c>, <c>sha2_plain</c>, <c>native</c>, <c>sha2_utf8</c>, <c>admin</c>, <c>role_user</c>); null connects as the server's own user.</param>
    /// <param name="sslMode">
    /// The TLS mode. <see cref="MySqlSslMode.None"/> allows the public key retrieval a plaintext
    /// <c>caching_sha2_password</c> login needs after a cache flush; any other mode validates against the servers file's CA.
    /// </param>
    public static MySqlSourceOptions Options(DatabaseServer server, string? role = null, MySqlSslMode sslMode = MySqlSslMode.None)
    {
        ArgumentNullException.ThrowIfNull(server);
        DatabaseRole? login = null;
        if (role is not null && !server.Roles.TryGetValue(role, out login))
            throw new ArgumentException($"The servers file lists no role {role} for {server.Id}.", nameof(role));
        var options = new MySqlSourceOptions
        {
            Server = server.Host,
            Port = server.Port,
            Database = server.Database,
            UserId = login?.User ?? server.User,
            Password = login?.Password ?? server.Password,
            SslMode = sslMode,
        };
        if (sslMode == MySqlSslMode.None)
            options.AllowPublicKeyRetrieval = true;
        else
            options.SslCa = server.Ca;
        return options;
    }

    // The session behind a connection the source opened: a pooled rent's connection, or the unpooled connection itself.
    internal static MySqlConnection Session(DatabaseConnection connection) =>
        connection is MySqlLease lease ? lease.Connection : (MySqlConnection)connection;

    /// <summary>Opens an unpooled connection as the server's <c>admin</c> role over a plaintext session.</summary>
    /// <param name="server">The server of the servers file.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    public static async Task<DatabaseConnection> Admin(DatabaseServer server, CancellationToken cancellationToken = default)
    {
        MySqlSourceOptions options = Options(server, "admin");
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        return await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends once a save's UPDATE waits on another session's lock; fails when the save ends first.</summary>
    /// <param name="scope">The save's scope, where no other UPDATE runs.</param>
    /// <param name="save">The save under way.</param>
    /// <param name="what">What the failure says was expected.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    internal static async Task WhenUpdateWaitsAsync(
        ServerScope scope,
        Task save,
        string what,
        CancellationToken cancellationToken
    )
    {
        // An UPDATE that has run for a second is waiting: an unblocked one ends at once. A user without PROCESS sees its
        // own sessions in PROCESSLIST.
        string blocked =
            $"SELECT count(*) FROM information_schema.PROCESSLIST WHERE DB = '{scope.DatabaseName}' "
            + "AND COMMAND <> 'Sleep' AND ID <> CONNECTION_ID() AND INFO LIKE 'UPDATE %' AND TIME >= 1";
        for (int poll = 0; ; poll++)
        {
            IReadOnlyList<object?[]> waiting = await scope.ReadAsync(blocked, cancellationToken).ConfigureAwait(false);
            if (Convert.ToInt64(waiting[0][0], CultureInfo.InvariantCulture) > 0)
                return;
            Check.True(poll < 600 && !save.IsCompleted, what);
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }
    }
}
#endif
