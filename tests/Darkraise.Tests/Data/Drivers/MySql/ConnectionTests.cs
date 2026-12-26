using System.Buffers.Binary;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class ConnectionTests
{
    private const string Password = "S3cr3t-connect";

    [Theory]
    [InlineData("5.5.5-10.11.6-MariaDB")]
    [InlineData("5.7.44")]
    public async Task Refuses_mariadb_and_old_versions(string version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.SendHandshakeAsync(version, cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
            }
        );

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await OpenAsync(Options(server.Port), timeout.Token)
        );

        Assert.Contains(version, error.Message, StringComparison.Ordinal);
        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.Empty(Assert.Single(server.Sessions).Received);
    }

    [Fact]
    public async Task Requires_capabilities_and_sets_flags()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using (
            MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.SendHandshakeAsync(
                        capabilities: MySqlScriptedSession.DefaultCapabilities & ~CapabilityFlags.SessionTrack,
                        cancellationToken: cancellation
                    );
                    await session.ReadPacketAsync(cancellation);
                }
            )
        )
        {
            var error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                await OpenAsync(Options(server.Port), timeout.Token)
            );
            Assert.Contains("CLIENT_SESSION_TRACK", error.Message, StringComparison.Ordinal);
            await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
            Assert.Empty(Assert.Single(server.Sessions).Received);
        }

        await using (
            MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.SendHandshakeAsync(
                        capabilities: MySqlScriptedSession.DefaultCapabilities & ~CapabilityFlags.SecureConnection,
                        cancellationToken: cancellation
                    );
                    await session.ReadPacketAsync(cancellation);
                    await session.SendPacketAsync(new byte[] { 0x01, 0x03 }, cancellation);
                    await session.SendOkAsync(cancellationToken: cancellation);
                    await session.AnswerSessionSetupAsync(cancellationToken: cancellation);
                }
            )
        )
        {
            await (await OpenAsync(Options(server.Port), timeout.Token)).DisposeAsync();
            await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        }

        HandshakeResponse found = await LoginAsync(Options(server: 0), timeout.Token);
        Assert.Equal(CapabilityFlags.MultiResults, found.Flags & CapabilityFlags.MultiResults);
        Assert.Equal(CapabilityFlags.PsMultiResults, found.Flags & CapabilityFlags.PsMultiResults);
        Assert.Equal(CapabilityFlags.FoundRows, found.Flags & CapabilityFlags.FoundRows);
        Assert.Equal(CapabilityFlags.SecureConnection, found.Flags & CapabilityFlags.SecureConnection);
        Assert.Equal(CapabilityFlags.ConnectWithDb, found.Flags & CapabilityFlags.ConnectWithDb);
        Assert.Equal(0u, found.Flags & (CapabilityFlags.MultiStatements | CapabilityFlags.LocalFiles | CapabilityFlags.Compress));
        Assert.Equal(0u, found.Flags & (CapabilityFlags.Ssl | CapabilityFlags.ZstdCompressionAlgorithm));
        Assert.Equal(255, found.Collation);
        Assert.Equal("user", found.User);
        Assert.Equal("db", found.Database);
        Assert.Equal("caching_sha2_password", found.Plugin);
        Assert.Equal("Darkraise.Data", found.Attributes["_client_name"]);
        Assert.False(string.IsNullOrEmpty(found.Attributes["_client_version"]));
        Assert.Equal("app", found.Attributes["program_name"]);
        Assert.DoesNotContain(Password, Encoding.UTF8.GetString(found.Raw), StringComparison.Ordinal);

        MySqlSourceOptions affected = Options(server: 0);
        affected.UseAffectedRows = true;
        affected.Database = null;
        affected.ApplicationName = null;
        HandshakeResponse withAffected = await LoginAsync(affected, timeout.Token);
        Assert.Equal(0u, withAffected.Flags & CapabilityFlags.FoundRows);
        Assert.Equal(0u, withAffected.Flags & CapabilityFlags.ConnectWithDb);
        Assert.Null(withAffected.Database);
        Assert.False(withAffected.Attributes.ContainsKey("program_name"));

        await using var source = new MySqlSource(new MySqlSourceOptions { Server = "localhost", UserId = "u" });
        Assert.Equal(4096, source.Limits.MaxColumns);
    }

    [Fact]
    public async Task First_packet_err_is_inner_exception()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
                await session.SendErrAsync(1040, "", $"Too many connections ({Password})", cancellation)
        );

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await OpenAsync(Options(server.Port), timeout.Token)
        );

        var inner = Assert.IsType<DatabaseServerException>(error.InnerException);
        Assert.Equal(1040, inner.ErrorNumber);
        Assert.Equal("HY000", inner.SqlState);
        Assert.Equal("ERROR", inner.Severity);
        Assert.Null(inner.MessageText);
        Assert.Contains("1040", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, error.ToString(), StringComparison.Ordinal);
        // Too many connections clears by itself, so a retry may succeed.
        Assert.True(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
    }

    // A NUL would end the NUL-terminated field early and log in under a shorter name: nothing is sent.
    [Theory]
    [InlineData("user")]
    [InlineData("database")]
    public async Task Nul_in_a_name_is_refused_before_the_response(string field)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        byte[]? received = [];
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.SendHandshakeAsync(cancellationToken: cancellation);
                received = await session.ReadPacketAsync(cancellation);
            }
        );
        MySqlSourceOptions options = Options(server.Port);
        if (field == "user")
        {
            options.UserId = "root\0evil";
        }
        else
        {
            options.Database = "db\0evil";
        }

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenAsync(options, timeout.Token));
        Assert.Contains("NUL", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.Null(received);
    }

    [Fact]
    public async Task Silent_server_fails_at_the_connect_timeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) => await session.ReadPacketAsync(cancellation)
        );
        MySqlSourceOptions options = Options(server.Port);
        options.ConnectTimeout = TimeSpan.FromSeconds(1);

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenAsync(options, timeout.Token));
        Assert.Contains("within the Connect Timeout of 1 s", error.Message, StringComparison.Ordinal);
        Assert.True(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
    }

    // A first packet that is no handshake is a protocol failure: no command was sent, and it does not clear by itself.
    [Fact]
    public async Task Garbage_first_packet_is_a_known_outcome_failure()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.SendPacketAsync(new byte[] { 10, (byte)'8' }, cancellation);
                await session.ReadPacketAsync(cancellation);
            }
        );

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await OpenAsync(Options(server.Port), timeout.Token)
        );
        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
    }

    [Fact]
    public async Task Session_setup_is_one_write()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) => await session.AcceptLoginAsync(cancellationToken: cancellation)
        );
        var writes = new List<string>();
        MySqlSourceOptions options = Options(server.Port);
        options.WriteObserver = bytes =>
        {
            lock (writes)
            {
                writes.Add(Encoding.UTF8.GetString(bytes.Span));
            }
        };

        var connection = (MySqlConnection)await OpenAsync(options, timeout.Token);
        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);

        string setup = Assert.Single(writes, w => w.Contains("SET NAMES", StringComparison.Ordinal));
        Assert.Contains("SET NAMES utf8mb4 COLLATE utf8mb4_0900_ai_ci", setup, StringComparison.Ordinal);
        foreach (
            string setting in (string[])
                [
                    "SET SESSION ",
                    "session_track_state_change=ON",
                    "session_track_schema=ON",
                    "session_track_transaction_info=STATE",
                    "autocommit=1",
                    "completion_type=NO_CHAIN",
                    "SELECT @@innodb_rollback_on_timeout, @@max_allowed_packet, @@activate_all_roles_on_login",
                ]
        )
        {
            Assert.Contains(setting, setup, StringComparison.Ordinal);
        }

        Assert.Single(writes, w => w.Contains("SET SESSION", StringComparison.Ordinal));
        Assert.Single(writes, w => w.Contains("SELECT @@", StringComparison.Ordinal));
        ReceivedPacket[] queries = [.. Assert.Single(server.Sessions).Received.Skip(1)];
        Assert.Equal(3, queries.Length);
        Assert.All(queries, q => Assert.Equal((0, (byte)0x03), (q.SequenceId, q.Payload[0])));

        Assert.True(connection.RollbackOnTimeout);
        Assert.Equal(4194304, connection.MaxAllowedPacket);
        Assert.False(connection.ActivateAllRolesOnLogin);
        Assert.Equal(77u, connection.ConnectionId);
        Assert.Equal("8.4.3", connection.ServerVersion);
        await connection.DisposeAsync();
    }

    // The user name puts the scramble behind the bytes the session setup writes over.
    [Fact]
    public async Task The_handshake_response_is_erased()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
            }
        );
        var writes = new List<ReadOnlyMemory<byte>>();
        MySqlSourceOptions options = Options(server.Port);
        options.UserId = new string('u', 2_000);
        options.WriteObserver = writes.Add;
        await using DatabaseConnection connection = await OpenAsync(options, timeout.Token);

        Assert.Equal(2, writes.Count);
        byte[] left = writes[0][writes[1].Length..].ToArray();
        Assert.NotEmpty(left);
        Assert.Equal(new byte[left.Length], left);
    }

    // The connection stays open while the buffer is read: closed, it would be back in the shared pool.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_handshake_response_of_a_failed_login_is_erased(bool sendFails)
    {
        ReadOnlyMemory<byte> sent = default;
        byte[] copy = [];
        MySqlSourceOptions options = Options(0);
        options.WriteObserver = bytes =>
        {
            if (!sent.IsEmpty)
                return;
            (sent, copy) = (bytes, bytes.ToArray());
            if (sendFails)
                throw new IOException("reset");
        };
        byte[] refusal = [0xFF, 0x15, 0x04, .. "#28000denied"u8];
        await using MySqlConnection connection = MySqlConnection.ForStream(
            new MySqlScriptedStream(
                MySqlScriptedStream.Join(
                    MySqlScriptedStream.Packet(0, MySqlScriptedSession.HandshakePayload()),
                    MySqlScriptedStream.Packet(2, refusal)
                )
            ),
            options
        );

        await Assert.ThrowsAnyAsync<Exception>(() => connection.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("user", Encoding.ASCII.GetString(copy), StringComparison.Ordinal);
        Assert.Equal(new byte[copy.Length], sent.ToArray());
    }

    [Fact]
    public async Task Session_setup_keeps_a_bounded_number_of_rows()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.SendHandshakeAsync(cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
                await session.SendPacketAsync(new byte[] { 0x01, 0x03 }, cancellation);
                await session.SendOkAsync(cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
                await session.SendOkAsync(cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
                await session.SendOkAsync(cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
                await session.SendTextResultSetAsync(
                    ["a", "b", "c"],
                    [.. Enumerable.Repeat(MySqlScriptedSession.DefaultSetupValues, 100)],
                    cancellationToken: cancellation
                );
                await session.ReadPacketAsync(cancellation);
            }
        );

        DatabaseException refused = await Assert.ThrowsAnyAsync<DatabaseException>(async () =>
            await OpenAsync(Options(server.Port), timeout.Token)
        );
        Assert.Contains("more than 16 rows", refused.ToString(), StringComparison.Ordinal);
    }

    private static MySqlSourceOptions Options(int server) =>
        new()
        {
            Server = "127.0.0.1",
            Port = server == 0 ? 3306 : server,
            UserId = "user",
            Password = Password,
            Database = "db",
            ApplicationName = "app",
            SslMode = MySqlSslMode.None,
            Pooling = false,
            ConnectTimeout = TimeSpan.FromSeconds(20),
        };

    private static async Task<DatabaseConnection> OpenAsync(MySqlSourceOptions options, CancellationToken cancellationToken)
    {
        await using var source = new MySqlSource(options);
        return await source.OpenConnectionAsync(cancellationToken);
    }

    // Logs in against a scripted server and returns the handshake response it received.
    private static async Task<HandshakeResponse> LoginAsync(MySqlSourceOptions options, CancellationToken cancellationToken)
    {
        byte[]? response = null;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) => response = await session.AcceptLoginAsync(cancellationToken: cancellation)
        );
        options.Port = server.Port;
        await (await OpenAsync(options, cancellationToken)).DisposeAsync();
        await server.WhenScriptsCompleteAsync().WaitAsync(cancellationToken);
        return HandshakeResponse.Parse(response!);
    }

    // HandshakeResponse41 with CLIENT_PLUGIN_AUTH_LENENC_CLIENT_DATA and CLIENT_CONNECT_ATTRS.
    private sealed record HandshakeResponse(
        byte[] Raw,
        uint Flags,
        byte Collation,
        string User,
        string? Database,
        string Plugin,
        Dictionary<string, string> Attributes
    )
    {
        public static HandshakeResponse Parse(byte[] raw)
        {
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(raw);
            int position = 32;
            string user = CString(raw, ref position);
            int authLength = (int)LengthEncoded(raw, ref position);
            position += authLength;
            string? database = (flags & CapabilityFlags.ConnectWithDb) != 0 ? CString(raw, ref position) : null;
            string plugin = CString(raw, ref position);
            long end = LengthEncoded(raw, ref position) + position;
            var attributes = new Dictionary<string, string>();
            while (position < end)
            {
                string key = Text(raw, ref position);
                attributes[key] = Text(raw, ref position);
            }

            Assert.Equal(raw.Length, position);
            return new HandshakeResponse(raw, flags, raw[8], user, database, plugin, attributes);
        }

        private static string CString(byte[] raw, ref int position)
        {
            int end = Array.IndexOf(raw, (byte)0, position);
            string text = Encoding.UTF8.GetString(raw, position, end - position);
            position = end + 1;
            return text;
        }

        private static long LengthEncoded(byte[] raw, ref int position)
        {
            byte first = raw[position++];
            Assert.True(first < 0xFB, "a test response holds only one-byte lengths");
            return first;
        }

        private static string Text(byte[] raw, ref int position)
        {
            int length = (int)LengthEncoded(raw, ref position);
            string text = Encoding.UTF8.GetString(raw, position, length);
            position += length;
            return text;
        }
    }
}
