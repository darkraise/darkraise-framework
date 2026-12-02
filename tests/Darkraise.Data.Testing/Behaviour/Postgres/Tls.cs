#if DATA_DRIVER_POSTGRES
using System.Net.Security;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Tls
{
    public static async Task Prefer_validates_when_tls_is_used(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions untrusted = PostgresServers.Options(server);
        untrusted.SslMode = PostgresSslMode.Prefer;
        untrusted.RootCertificate = null;
        DatabaseConnectionException rejected = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(untrusted, cancellation), "Prefer without the CA")
            .ConfigureAwait(false);
        Names(rejected, SslPolicyErrors.RemoteCertificateChainErrors, "Prefer without the CA");

        PostgresSourceOptions trusted = PostgresServers.Options(server);
        trusted.SslMode = PostgresSslMode.Prefer;
        bool ssl = await QueryAsync(
                trusted,
                "SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()",
                reader => reader.GetBoolean(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(ssl, "pg_stat_ssl.ssl under Prefer with the CA");
    }

    public static async Task Default_mode_rejects_an_untrusted_certificate(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        var options = new PostgresSourceOptions
        {
            Host = server.Host,
            Port = server.Port,
            Database = server.Database,
            Username = server.User,
            Password = server.Password,
        };
        DatabaseConnectionException rejected = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(options, cancellation), "the default SSL Mode")
            .ConfigureAwait(false);
        Names(rejected, SslPolicyErrors.RemoteCertificateChainErrors, "the default SSL Mode");
        Check.True(!rejected.IsTransient, "a failed certificate validation is not transient");
        Check.True(!rejected.Message.Contains(server.Password, StringComparison.Ordinal), "the message omits the password");
    }

    public static async Task Verification_modes(DatabaseServer server, CancellationToken cancellation)
    {
        await ConnectAsync(PostgresServers.Options(server), cancellation).ConfigureAwait(false);

        PostgresSourceOptions wrongName = PostgresServers.Options(server);
        wrongName.Host = "localhost";
        DatabaseConnectionException mismatch = await Check
            .ThrowsAsync<DatabaseConnectionException>(() => ConnectAsync(wrongName, cancellation), "VerifyFull to localhost")
            .ConfigureAwait(false);
        Names(mismatch, SslPolicyErrors.RemoteCertificateNameMismatch, "VerifyFull to localhost");

        PostgresSourceOptions chainOnly = PostgresServers.Options(server);
        chainOnly.Host = "localhost";
        chainOnly.SslMode = PostgresSslMode.VerifyCA;
        await ConnectAsync(chainOnly, cancellation).ConfigureAwait(false);

        PostgresSourceOptions trustAll = PostgresServers.Options(server);
        trustAll.SslMode = PostgresSslMode.Require;
        trustAll.RootCertificate = null;
        trustAll.TrustServerCertificate = true;
        await ConnectAsync(trustAll, cancellation).ConfigureAwait(false);
    }

    public static async Task Password_methods(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        foreach (string role in new[] { "scram", "password", "scram_nfkc", "md5" })
        {
            string user = await QueryAsync(
                    PostgresServers.Options(server, role),
                    "SELECT current_user",
                    reader => reader.GetString(0),
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(server.Roles[role].User, user, $"current_user of the {role} role");
        }

        bool md5 = await QueryAsync(
                PostgresServers.Options(server),
                "SELECT rolpassword LIKE 'md5%' FROM pg_authid WHERE rolname = 'darkraise_md5'",
                reader => reader.GetBoolean(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(md5, "darkraise_md5's stored password is an MD5 hash");
    }

    private static void Names(DatabaseConnectionException exception, SslPolicyErrors errors, string what) =>
        Check.True(
            exception.Message.Contains(errors.ToString(), StringComparison.Ordinal),
            $"{what}: the message names {errors}, actual: {exception.Message}"
        );

    private static async Task ConnectAsync(PostgresSourceOptions options, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await connection.DisposeAsync().ConfigureAwait(false);
    }

    // The first row's value as the getter reads it, so the column keeps its server type.
    private static async Task<T> QueryAsync<T>(
        PostgresSourceOptions options,
        string sql,
        Func<RowReader, T> read,
        CancellationToken cancellation
    )
    {
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{sql} returns a row");
                return read(reader);
            }
        }
    }
}
#endif
