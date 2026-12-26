#if DATA_DRIVER_MYSQL
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// Every caching_sha2_password path against a real server. FLUSH PRIVILEGES empties the server's cache of verified
// passwords, so the next login of each user takes full authentication instead of the fast path.
public static class Authenticating
{
    private const byte RequestPublicKey = 0x02;

    public static async Task Mysql_authenticating_full_authentication_paths(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        DatabaseConnection admin = await MySqlServers.Admin(server, cancellationToken).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            await FlushAsync(admin, cancellationToken).ConfigureAwait(false);
            DatabaseRole sha2 = Role(server, "sha2");
            Login overTls = await LoginAsync(server, "sha2", MySqlSslMode.VerifyFull, null, cancellationToken)
                .ConfigureAwait(false);
            Check.True(
                overTls.Payloads.Any(p => p.AsSpan().SequenceEqual(NulTerminated(sha2.Password))),
                "the sha2 user's full authentication over TLS writes the NUL-terminated password"
            );

            await FlushAsync(admin, cancellationToken).ConfigureAwait(false);
            Login retrieved = await LoginAsync(server, "sha2_plain", MySqlSslMode.None, null, cancellationToken)
                .ConfigureAwait(false);
            Check.True(
                retrieved.Payloads.Any(p => p is [RequestPublicKey]),
                "Allow Public Key Retrieval=true over plaintext writes the public-key request 0x02"
            );

            string pem = await PublicKeyAsync(server, cancellationToken).ConfigureAwait(false);
            int blockLength = ModulusLength(pem);
            string keyFile = Path.Combine(Path.GetTempPath(), $"darkraise-mysql-rsa-{Guid.NewGuid():N}.pem");
            await File.WriteAllTextAsync(keyFile, pem, cancellationToken).ConfigureAwait(false);
            try
            {
                await FlushAsync(admin, cancellationToken).ConfigureAwait(false);
                Login fromFile = await LoginAsync(
                        server,
                        "sha2_plain",
                        MySqlSslMode.None,
                        options =>
                        {
                            options.AllowPublicKeyRetrieval = false;
                            options.ServerRsaPublicKeyFile = keyFile;
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                Check.True(
                    !fromFile.Payloads.Any(p => p is [RequestPublicKey]),
                    "Server RSA Public Key File writes no public-key request"
                );
                Check.True(
                    fromFile.Payloads.Any(p => p.Length == blockLength),
                    $"Server RSA Public Key File writes an encrypted block of the key's {blockLength} bytes"
                );
            }
            finally
            {
                File.Delete(keyFile);
            }

            await FlushAsync(admin, cancellationToken).ConfigureAwait(false);
            DatabaseRole plain = Role(server, "sha2_plain");
            DatabaseConnectionException refused = await Check
                .ThrowsAsync<DatabaseConnectionException>(
                    () =>
                        LoginAsync(
                            server,
                            "sha2_plain",
                            MySqlSslMode.None,
                            options => options.AllowPublicKeyRetrieval = false,
                            cancellationToken
                        ),
                    "full authentication over plaintext with neither key option"
                )
                .ConfigureAwait(false);
            Names(refused, "Server RSA Public Key File");
            Names(refused, "Allow Public Key Retrieval");
            Check.True(!refused.IsTransient, "a login refused for want of a key option is not transient");
            Check.True(!refused.ToString().Contains(plain.Password, StringComparison.Ordinal), "the failure omits the password");

            await FlushAsync(admin, cancellationToken).ConfigureAwait(false);
            DatabaseRole utf8 = Role(server, "sha2_utf8");
            Login nonAscii = await LoginAsync(server, "sha2_utf8", MySqlSslMode.VerifyFull, null, cancellationToken)
                .ConfigureAwait(false);
            Check.True(
                nonAscii.Payloads.Any(p => p.AsSpan().SequenceEqual(NulTerminated(utf8.Password))),
                "the sha2_utf8 user's full authentication writes the password as NUL-terminated UTF-8"
            );
        }
    }

    public static async Task Mysql_authenticating_fast_and_native(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        DatabaseRole sha2 = Role(server, "sha2");
        await LoginAsync(server, "sha2", MySqlSslMode.VerifyFull, null, cancellationToken).ConfigureAwait(false);
        Login fast = await LoginAsync(server, "sha2", MySqlSslMode.VerifyFull, null, cancellationToken).ConfigureAwait(false);
        Check.Equal(
            2,
            fast.AuthenticationWrites,
            "the sha2 user's next login writes only the SSLRequest and the handshake response (fast authentication)"
        );
        Check.True(
            !fast.Payloads.Any(p => p.AsSpan().SequenceEqual(NulTerminated(sha2.Password))),
            "fast authentication writes no password packet"
        );

        if (server.Version.StartsWith("8.", StringComparison.Ordinal))
        {
            Check.True(server.Roles.ContainsKey("native"), $"{server.Id} announces the native role");
            await LoginAsync(server, "native", MySqlSslMode.None, null, cancellationToken).ConfigureAwait(false);
        }
    }

    // Packets the client wrote before the session setup: a command starts at sequence id 0, so every write with
    // another sequence id belongs to the TLS request or the authentication exchange.
    private sealed record Login(List<byte[]> Payloads, int AuthenticationWrites);

    // Connects as the role, checks CURRENT_USER() names it, and returns the payloads of the client's writes.
    private static async Task<Login> LoginAsync(
        DatabaseServer server,
        string role,
        MySqlSslMode sslMode,
        Action<MySqlSourceOptions>? configure,
        CancellationToken cancellationToken
    )
    {
        MySqlSourceOptions options = MySqlServers.Options(server, role, sslMode);
        options.Pooling = false;
        configure?.Invoke(options);
        var writes = new ConcurrentQueue<byte[]>();
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            string user = await ScalarAsync(connection, "SELECT CURRENT_USER()", cancellationToken).ConfigureAwait(false);
            Check.Equal($"{Role(server, role).User}@%", user, $"CURRENT_USER() of the {role} login");
        }

        var payloads = new List<byte[]>();
        int authenticationWrites = 0;
        foreach (byte[] write in writes)
        {
            Check.True(write.Length >= 4, "every write holds a packet header");
            int length = write[0] | (write[1] << 8) | (write[2] << 16);
            if (write[3] == 0)
                break;
            authenticationWrites++;
            payloads.Add(write.AsSpan(4, length).ToArray());
        }

        return new Login(payloads, authenticationWrites);
    }

    // The server's RSA public key, read over TLS as Server RSA Public Key File would hold it.
    private static async Task<string> PublicKeyAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        MySqlSourceOptions options = MySqlServers.Options(server, sslMode: MySqlSslMode.VerifyFull);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection
                .CreateCommand("SHOW STATUS LIKE 'Caching_sha2_password_rsa_public_key'")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the public key status has a row");
                string pem = reader.GetString(1);
                Check.True(pem.Contains("BEGIN PUBLIC KEY", StringComparison.Ordinal), "the status holds a PEM public key");
                return pem;
            }
        }
    }

    private static int ModulusLength(string pem)
    {
        using RSA rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        return rsa.KeySize / 8;
    }

    private static async Task<string> ScalarAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} has a row");
            return reader.GetString(0);
        }
    }

    private static async Task FlushAsync(DatabaseConnection admin, CancellationToken cancellationToken) =>
        await admin.ExecuteScriptAsync("FLUSH PRIVILEGES", cancellationToken).ConfigureAwait(false);

    private static DatabaseRole Role(DatabaseServer server, string role) =>
        server.Roles.TryGetValue(role, out DatabaseRole? login)
            ? login
            : throw new InvalidOperationException($"The servers file lists no role {role} for {server.Id}.");

    private static byte[] NulTerminated(string password) => [.. Encoding.UTF8.GetBytes(password), 0];

    private static void Names(DatabaseConnectionException exception, string text) =>
        Check.True(
            exception.Message.Contains(text, StringComparison.Ordinal),
            $"the refusal names {text}, actual: {exception.Message}"
        );
}
#endif
