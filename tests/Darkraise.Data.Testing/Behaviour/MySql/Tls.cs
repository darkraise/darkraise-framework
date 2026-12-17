#if DATA_DRIVER_MYSQL
using System.Net.Security;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Tls
{
    public static async Task Mysql_tls_default_mode_validates(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        var options = new MySqlSourceOptions
        {
            Server = server.Host,
            Port = server.Port,
            Database = server.Database,
            UserId = server.User,
            Password = server.Password,
        };
        DatabaseConnectionException rejected = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(options, cancellationToken), "the default SslMode")
            .ConfigureAwait(false);
        Names(rejected, SslPolicyErrors.RemoteCertificateChainErrors.ToString(), "the default SslMode");
        Names(rejected, "SslCa", "the default SslMode");
        Names(rejected, "Trust Server Certificate", "the default SslMode");
        Names(rejected, "MySqlConnector", "the default SslMode");
        Check.True(!rejected.IsTransient, "a failed certificate validation is not transient");
        Check.True(!rejected.ToString().Contains(server.Password, StringComparison.Ordinal), "the failure omits the password");
    }

    public static async Task Mysql_tls_modes(DatabaseServer server, CancellationToken cancellationToken)
    {
        string version = await TlsVersionAsync(MySqlServers.Options(server, sslMode: MySqlSslMode.VerifyFull), cancellationToken)
            .ConfigureAwait(false);
        Check.True(version is "TLSv1.2" or "TLSv1.3", $"VerifyFull negotiates TLS 1.2 or 1.3, actual: {version}");

        MySqlSourceOptions wrongName = MySqlServers.Options(server, sslMode: MySqlSslMode.VerifyFull);
        wrongName.Server = "localhost";
        DatabaseConnectionException mismatch = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(wrongName, cancellationToken), "VerifyFull to localhost")
            .ConfigureAwait(false);
        Names(mismatch, SslPolicyErrors.RemoteCertificateNameMismatch.ToString(), "VerifyFull to localhost");

        MySqlSourceOptions chainOnly = MySqlServers.Options(server, sslMode: MySqlSslMode.VerifyCA);
        chainOnly.Server = "localhost";
        await ConnectAsync(chainOnly, cancellationToken).ConfigureAwait(false);

        MySqlSourceOptions trustAll = MySqlServers.Options(server, sslMode: MySqlSslMode.Required);
        trustAll.SslCa = null;
        trustAll.TrustServerCertificate = true;
        string trusted = await TlsVersionAsync(trustAll, cancellationToken).ConfigureAwait(false);
        Check.True(trusted.Length > 0, "Trust Server Certificate=true connects over TLS");
    }

    private static void Names(DatabaseConnectionException exception, string text, string what) =>
        Check.True(
            exception.Message.Contains(text, StringComparison.Ordinal),
            $"{what}: the message names {text}, actual: {exception.Message}"
        );

    private static async Task ConnectAsync(MySqlSourceOptions options, CancellationToken cancellationToken)
    {
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.DisposeAsync().ConfigureAwait(false);
    }

    // The session's Ssl_version status: empty over plaintext.
    private static async Task<string> TlsVersionAsync(MySqlSourceOptions options, CancellationToken cancellationToken)
    {
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection
                .CreateCommand("SHOW SESSION STATUS LIKE 'Ssl_version'")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "Ssl_version has a row");
                return reader.GetString(1);
            }
        }
    }
}
#endif
