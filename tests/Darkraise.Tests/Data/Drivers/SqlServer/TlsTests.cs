using System.Buffers.Binary;
using System.Security.Authentication;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class TlsTests
{
    private const ushort Tls12 = 0x0303;
    private const ushort Tls13 = 0x0304;

    // .NET's TLS stack on macOS may not offer TLS 1.3, so there the Strict cases accept 1.2.
    private static readonly bool Tls13Available = !OperatingSystem.IsMacOS();

    private static readonly SslProtocols StrictNegotiates = Tls13Available ? SslProtocols.Tls13 : SslProtocols.Tls12;

    [Theory]
    [InlineData((byte)EncryptionOption.Off)]
    [InlineData((byte)EncryptionOption.NotSupported)]
    public async Task Mandatory_refuses_plaintext_answers(byte encryption)
    {
        var answer = (EncryptionOption)encryption;
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(answer, cancellationToken: cancellation);
            }
        );
        var writes = new List<ReadOnlyMemory<byte>>();
        SqlServerSourceOptions options = Options(server.Port, SqlServerEncrypt.Mandatory);
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());

        DatabaseConnectionException refused = await OpenFailsAsync(options);
        await server.WhenScriptsCompleteAsync();
        Assert.Contains("Encrypt", refused.Message, StringComparison.Ordinal);
        Assert.False(refused.IsTransient);
        Assert.Equal([PacketType.PreLogin], TdsWrites.Messages(writes).Select(m => m.Type));
        Assert.Equal((byte)EncryptionOption.On, EncryptionOffer(server.Sessions[0].Received[0].Payload.Span));
    }

    [Fact]
    public async Task Optional_login_only()
    {
        // ENCRYPT_OFF: LOGIN7 is read through TLS, then the session check's SQL batch straight off the socket.
        ScriptedMessage? batch = null;
        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendPreLoginAnswerAsync(EncryptionOption.Off, cancellationToken: cancellation);
                    await session.StartTlsAsync(cancellation);
                    await session.ReadMessageAsync(cancellation);
                    session.StopTls();
                    await session.SendAsync(SqlServerScriptedSession.LoginAnswer(), cancellation);
                    session.PacketSize = 8000;
                    batch = await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(SessionCheckAnswer(), cancellation);
                }
            )
        )
        {
            await using (DatabaseConnection connection = await OpenAsync(Options(server.Port, SqlServerEncrypt.Optional)))
            {
                Assert.False(((SqlServerConnection)connection).EncryptsSession);
            }

            await server.WhenScriptsCompleteAsync();
            IReadOnlyList<ScriptedMessage> received = server.Sessions[0].Received;
            Assert.Equal((byte)EncryptionOption.Off, EncryptionOffer(received[0].Payload.Span));
            Assert.Equal(PacketType.Login7, received[1].Type);
            Assert.Equal(PacketType.SqlBatch, batch!.Value.Type);
            Assert.Contains("SELECT @@OPTIONS", Encoding.Unicode.GetString(batch.Value.Payload.Span), StringComparison.Ordinal);
        }

        // ENCRYPT_NOT_SUP: no login is ever sent.
        await using (
            SqlServerScriptedServer refusing = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendPreLoginAnswerAsync(EncryptionOption.NotSupported, cancellationToken: cancellation);
                }
            )
        )
        {
            var writes = new List<ReadOnlyMemory<byte>>();
            SqlServerSourceOptions options = Options(refusing.Port, SqlServerEncrypt.Optional);
            options.WriteObserver = bytes => writes.Add(bytes.ToArray());
            DatabaseConnectionException refused = await OpenFailsAsync(options);
            await refusing.WhenScriptsCompleteAsync();
            Assert.Contains("Encrypt", refused.Message, StringComparison.Ordinal);
            Assert.Equal([PacketType.PreLogin], TdsWrites.Messages(writes).Select(m => m.Type));
        }

        // ENCRYPT_ON: every message after pre-login, the session check included, is read through TLS.
        await using (
            SqlServerScriptedServer encrypting = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                    await session.StartTlsAsync(cancellation);
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(SqlServerScriptedSession.LoginAnswer(), cancellation);
                    await session.AnswerSessionCheckAsync(cancellationToken: cancellation);
                }
            )
        )
        {
            await using DatabaseConnection connection = await OpenAsync(Options(encrypting.Port, SqlServerEncrypt.Optional));
            Assert.True(((SqlServerConnection)connection).EncryptsSession);
            await encrypting.WhenScriptsCompleteAsync();
            Assert.Equal(3, encrypting.Sessions[0].Received.Count);
        }
    }

    [Theory]
    [InlineData(SqlServerEncrypt.Mandatory)]
    [InlineData(SqlServerEncrypt.Optional)]
    [InlineData(SqlServerEncrypt.Strict)]
    public async Task Bad_encryption_byte(SqlServerEncrypt mode)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (mode == SqlServerEncrypt.Strict)
                {
                    await session.StartStrictTlsAsync(cancellation);
                }

                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync((EncryptionOption)7, cancellationToken: cancellation);
            }
        );
        var writes = new List<ReadOnlyMemory<byte>>();
        SqlServerSourceOptions options = Options(server.Port, mode);
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());

        DatabaseConnectionException refused = await OpenFailsAsync(options);
        await server.WhenScriptsCompleteAsync();
        Assert.Contains("encryption byte is 7", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PacketType.Login7, TdsWrites.Messages(writes).Select(m => m.Type));
    }

    [Theory]
    [InlineData((byte)EncryptionOption.Off)]
    [InlineData((byte)EncryptionOption.On)]
    [InlineData((byte)EncryptionOption.NotSupported)]
    [InlineData((byte)EncryptionOption.Required)]
    public async Task Strict_ignores_answer_and_offers_alpn(byte encryption)
    {
        var answer = (EncryptionOption)encryption;
        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                (session, cancellation) => session.AcceptStrictLoginAsync(answer, cancellationToken: cancellation)
            )
        )
        {
            await using (DatabaseConnection connection = await OpenAsync(Options(server.Port, SqlServerEncrypt.Strict)))
            {
                SqlServerConnection session = (SqlServerConnection)connection;
                Assert.True(session.EncryptsSession);
                Assert.Equal(0x08000000u, session.LoginAck.TdsVersion);
            }

            await server.WhenScriptsCompleteAsync();
            SqlServerScriptedSession scripted = server.Sessions[0];
            Assert.Equal(SqlServerScriptedSession.Tds80, scripted.ApplicationProtocol);
            Assert.Equal(StrictNegotiates, scripted.TlsProtocol);
            Assert.Equal(PacketType.PreLogin, scripted.Received[0].Type);
            Assert.Equal((byte)EncryptionOption.Off, EncryptionOffer(scripted.Received[0].Payload.Span));
            Assert.Equal(0x08000000u, BinaryPrimitives.ReadUInt32LittleEndian(scripted.Login.Span[4..]));
        }

        // A LOGINACK naming TDS 7.4 answers a login that asked for 8.0.
        await using SqlServerScriptedServer older = await SqlServerScriptedServer.StartAsync(
            (session, cancellation) =>
                session.AcceptStrictLoginAsync(answer, tdsVersion: Login7.TdsVersion74, cancellationToken: cancellation)
        );
        DatabaseConnectionException refused = await OpenFailsAsync(Options(older.Port, SqlServerEncrypt.Strict));
        Assert.Contains("0x74000004", refused.Message, StringComparison.Ordinal);
        Assert.Contains("TDS 8.0", refused.Message, StringComparison.Ordinal);
    }

    // A server without TDS 8.0 closes the socket during the handshake, as a broken network does: under Strict it is not
    // retried, under the 7.4 framing it is.
    [Theory]
    [InlineData(SqlServerEncrypt.Strict, false)]
    [InlineData(SqlServerEncrypt.Mandatory, true)]
    public async Task A_connection_closed_during_the_handshake(SqlServerEncrypt mode, bool transient)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (mode == SqlServerEncrypt.Strict)
                {
                    await session.ReadTlsRecordAsync(cancellation);
                }
                else
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                }

                await session.CloseAsync();
            }
        );

        DatabaseConnectionException closed = await OpenFailsAsync(Options(server.Port, mode));

        Assert.Contains("broke during the TLS handshake", closed.Message, StringComparison.Ordinal);
        Assert.Equal(transient, closed.IsTransient);
        Assert.Equal(!transient, closed.Message.Contains("Encrypt=Strict", StringComparison.Ordinal));
    }

    // The constructor refuses the options, so nothing is ever opened.
    [Fact]
    public void Trust_combinations_throw()
    {
        SqlServerSourceOptions strict = Options(1433, SqlServerEncrypt.Strict);
        strict.TrustServerCertificate = true;
        Assert.Throws<ArgumentException>(() => new SqlServerSource(strict));
        Assert.Throws<ArgumentException>(() =>
            new SqlServerSource("Data Source=127.0.0.1,1433;User ID=user;Password=x;Encrypt=Strict;TrustServerCertificate=true")
        );

        SqlServerSourceOptions pinned = Options(1433, SqlServerEncrypt.Mandatory);
        pinned.ServerCertificate = SqlServerScriptedServer.RootPath;
        pinned.TrustServerCertificate = true;
        ArgumentException refused = Assert.Throws<ArgumentException>(() => new SqlServerSource(pinned));
        Assert.Contains("Server Certificate", refused.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() =>
            new SqlServerSource(
                "Data Source=127.0.0.1,1433;User ID=user;Password=x;Server Certificate=pin.crt;TrustServerCertificate=true"
            )
        );
    }

    [Fact]
    public async Task Tls_versions()
    {
        ClientHello framed = await FramedClientHelloAsync(seam: null);
        Assert.Equal(Tls12, framed.LegacyVersion);
        Assert.DoesNotContain(Tls13, framed.SupportedVersions);
        Assert.Empty(framed.ApplicationProtocols);

        // The test seam widens the 7.4 offer: the parser above sees a 1.3 offer when one is made.
        ClientHello widened = await FramedClientHelloAsync(SslProtocols.Tls12 | SslProtocols.Tls13);
        if (Tls13Available)
        {
            Assert.Contains(Tls13, widened.SupportedVersions);
        }
        else
        {
            Assert.Equal(Tls12, widened.LegacyVersion);
        }

        ClientHello strict = await StrictClientHelloAsync();
        if (Tls13Available)
        {
            Assert.Contains(Tls12, strict.SupportedVersions);
            Assert.Contains(Tls13, strict.SupportedVersions);
        }
        else
        {
            Assert.Equal(Tls12, strict.LegacyVersion);
        }

        Assert.Equal(["tds/8.0"], strict.ApplicationProtocols);
    }

    private static async Task<ClientHello> FramedClientHelloAsync(SslProtocols? seam)
    {
        byte[]? hello = null;
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                hello = (await session.ReadMessageAsync(cancellation)).Payload.ToArray();
                await session.CloseAsync();
            }
        );
        SqlServerSourceOptions options = Options(server.Port, SqlServerEncrypt.Mandatory);
        options.TlsProtocolsForTest = seam;
        await OpenFailsAsync(options);
        await server.WhenScriptsCompleteAsync();
        return ClientHello.Parse(hello!);
    }

    private static async Task<ClientHello> StrictClientHelloAsync()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        byte[]? hello = null;
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                hello = await session.ReadTlsRecordAsync(cancellation);
                await session.CloseAsync();
            }
        );
        SqlServerSourceOptions options = Options(server.Port, SqlServerEncrypt.Strict);
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());
        await OpenFailsAsync(options);
        await server.WhenScriptsCompleteAsync();
        // Nothing TDS precedes the handshake under Strict: the first bytes on the socket are the TLS record.
        Assert.Empty(writes);
        return ClientHello.Parse(hello!);
    }

    private static TdsTokenBuilder SessionCheckAnswer() =>
        new TdsTokenBuilder()
            .ColMetadata(new ColumnSpec("", TdsTokenBuilder.Types.IntN, 4))
            .Row(SqlServerScriptedSession.DefaultOptions)
            .Done(0x0010, 1);

    // The ENCRYPTION byte of a pre-login request.
    private static byte EncryptionOffer(ReadOnlySpan<byte> payload)
    {
        for (int position = 0; payload[position] != PreLoginMessage.Terminator; position += 5)
        {
            if (payload[position] == PreLoginMessage.EncryptionOptionToken)
            {
                return payload[BinaryPrimitives.ReadUInt16BigEndian(payload[(position + 1)..])];
            }
        }

        throw new InvalidOperationException("The pre-login request has no ENCRYPTION option.");
    }

    private static SqlServerSourceOptions Options(int port, SqlServerEncrypt encrypt) =>
        new()
        {
            DataSource = $"127.0.0.1,{port}",
            UserId = "user",
            Password = "secret",
            Encrypt = encrypt,
            RootCertificate = SqlServerScriptedServer.RootPath,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            Pooling = false,
        };

    private static async Task<DatabaseConnection> OpenAsync(SqlServerSourceOptions options)
    {
        await using var source = new SqlServerSource(options);
        return await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<DatabaseConnectionException> OpenFailsAsync(SqlServerSourceOptions options) =>
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
        {
            await using DatabaseConnection connection = await OpenAsync(options);
        });

    // The fields of a TLS ClientHello record these tests read (RFC 8446 §4.1.2).
    private sealed record ClientHello(ushort LegacyVersion, ushort[] SupportedVersions, string[] ApplicationProtocols)
    {
        public static ClientHello Parse(byte[] record)
        {
            Assert.Equal(0x16, record[0]);
            ReadOnlySpan<byte> hello = record.AsSpan(5);
            Assert.Equal(0x01, hello[0]);
            ushort legacy = BinaryPrimitives.ReadUInt16BigEndian(hello[4..]);
            int position = 4 + 2 + 32;
            position += 1 + hello[position];
            position += 2 + BinaryPrimitives.ReadUInt16BigEndian(hello[position..]);
            position += 1 + hello[position];
            int end = position + 2 + BinaryPrimitives.ReadUInt16BigEndian(hello[position..]);
            position += 2;
            ushort[] versions = [];
            string[] protocols = [];
            while (position < end)
            {
                ushort type = BinaryPrimitives.ReadUInt16BigEndian(hello[position..]);
                int length = BinaryPrimitives.ReadUInt16BigEndian(hello[(position + 2)..]);
                ReadOnlySpan<byte> data = hello.Slice(position + 4, length);
                if (type == 0x002B)
                {
                    versions = new ushort[data[0] / 2];
                    for (int i = 0; i < versions.Length; i++)
                    {
                        versions[i] = BinaryPrimitives.ReadUInt16BigEndian(data[(1 + 2 * i)..]);
                    }
                }
                else if (type == 0x0010)
                {
                    var names = new List<string>();
                    for (int at = 2; at < data.Length; at += 1 + data[at])
                    {
                        names.Add(Encoding.ASCII.GetString(data.Slice(at + 1, data[at])));
                    }

                    protocols = [.. names];
                }

                position += 4 + length;
            }

            return new ClientHello(legacy, versions, protocols);
        }
    }
}
