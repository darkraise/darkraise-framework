#if DATA_DRIVER_SQLSERVER
using System.Diagnostics;
using System.Net.Security;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Tls
{
    // A2: chain and host name are validated against Root Certificate; only TrustServerCertificate turns that off.
    public static async Task Sqlserver_tls_validation(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!SqlServerServers.RequiresCa(server))
            return;

        SqlServerSourceOptions systemStore = ByAddress(server, "127.0.0.1");
        systemStore.RootCertificate = null;
        DatabaseConnectionException untrusted = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(systemStore, cancellationToken), "the system store")
            .ConfigureAwait(false);
        Names(untrusted, SslPolicyErrors.RemoteCertificateChainErrors.ToString(), "the system store");
        Names(untrusted, "Root Certificate", "the system store");
        Names(untrusted, "TrustServerCertificate", "the system store");
        Check.True(!untrusted.IsTransient, "a failed certificate validation is not transient");
        Check.True(!untrusted.Message.Contains(server.Password, StringComparison.Ordinal), "the message omits the password");

        await ConnectAsync(ByAddress(server, "127.0.0.1"), cancellationToken).ConfigureAwait(false);

        SqlServerSourceOptions byName = ByAddress(server, "localhost");
        DatabaseConnectionException mismatch = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(byName, cancellationToken), "Data Source=localhost")
            .ConfigureAwait(false);
        Names(mismatch, SslPolicyErrors.RemoteCertificateNameMismatch.ToString(), "Data Source=localhost");

        SqlServerSourceOptions namedHost = ByAddress(server, "localhost");
        namedHost.HostNameInCertificate = "127.0.0.1";
        await ConnectAsync(namedHost, cancellationToken).ConfigureAwait(false);

        SqlServerSourceOptions trusted = ByAddress(server, "127.0.0.1");
        trusted.RootCertificate = null;
        trusted.TrustServerCertificate = true;
        await ConnectAsync(trusted, cancellationToken).ConfigureAwait(false);
    }

    // A3: Strict logs in under TDS 8.0 on 2025. The 2022 Linux image closes every TDS 8.0 handshake after ServerHello
    // (errorlog 17821), so there the open fails inside its Connect Timeout.
    public static async Task Sqlserver_tls_strict_connects(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!SqlServerServers.RequiresCa(server))
            return;

        SqlServerSourceOptions options = SqlServerServers.Options(server, encrypt: SqlServerEncrypt.Strict);
        if (server.Version != "2022")
        {
            options.Pooling = false;
            await using var source = new SqlServerSource(options);
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                SqlServerConnection session = SqlServerServers.Session(connection);
                Check.Equal(0x08000000u, session.LoginAck.TdsVersion, "the LOGINACK TDS version under Strict");
                Check.True(session.EncryptsSession, "Strict encrypts the whole session");
            }

            return;
        }

        options.ConnectTimeout = TimeSpan.FromSeconds(5);
        var watch = Stopwatch.StartNew();
        await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(options, cancellationToken), "Strict on SQL Server 2022")
            .ConfigureAwait(false);
        Check.True(
            watch.Elapsed <= TimeSpan.FromSeconds(7),
            $"Strict on SQL Server 2022 fails within 7 s, actual: {watch.Elapsed.TotalSeconds:0.0} s"
        );
    }

    // A server without TDS 8.0 is a permanent failure that names the mode; the 2022 Linux image is one.
    public static async Task Sqlserver_tls_strict_not_transient(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!SqlServerServers.RequiresCa(server) || server.Version != "2022")
            return;

        SqlServerSourceOptions options = SqlServerServers.Options(server, encrypt: SqlServerEncrypt.Strict);
        options.ConnectTimeout = TimeSpan.FromSeconds(5);
        DatabaseConnectionException refused = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(options, cancellationToken), "Strict on SQL Server 2022")
            .ConfigureAwait(false);
        Check.True(!refused.IsTransient, $"a server without TDS 8.0 is not retried: {refused.Message}");
        Names(refused, "Encrypt=Strict", "Strict on SQL Server 2022");
    }

    // A5: ServerCertificate replaces chain and name validation with byte equality.
    public static async Task Sqlserver_tls_server_certificate_pinning(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!SqlServerServers.RequiresCa(server) || server.Certificate is null)
            return;

        SqlServerSourceOptions pinned = SqlServerServers.Options(server);
        pinned.RootCertificate = null;
        pinned.ServerCertificate = server.Certificate;
        await ConnectAsync(pinned, cancellationToken).ConfigureAwait(false);

        SqlServerSourceOptions wrong = SqlServerServers.Options(server);
        wrong.RootCertificate = null;
        wrong.ServerCertificate = server.Ca;
        DatabaseConnectionException refused = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(wrong, cancellationToken), "ServerCertificate the CA")
            .ConfigureAwait(false);
        Names(refused, "ServerCertificate", "ServerCertificate the CA");
    }

    private static SqlServerSourceOptions ByAddress(DatabaseServer server, string host)
    {
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.DataSource = $"{host},{server.Port}";
        return options;
    }

    private static void Names(DatabaseConnectionException exception, string text, string what) =>
        Check.True(
            exception.Message.Contains(text, StringComparison.Ordinal),
            $"{what}: the message names {text}, actual: {exception.Message}"
        );

    private static async Task ConnectAsync(SqlServerSourceOptions options, CancellationToken cancellationToken)
    {
        options.Pooling = false;
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.DisposeAsync().ConfigureAwait(false);
    }
}
#endif
