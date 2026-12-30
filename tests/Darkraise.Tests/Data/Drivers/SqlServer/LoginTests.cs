using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Authentication;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class LoginTests
{
    private const string Password = "Pässwört_1";

    // "Pässwört_1" as UTF-16, each byte nibble-swapped and XORed with 0xA5 (MS-TDS 2.2.6.4).
    private static readonly byte[] ObfuscatedPassword =
    [
        0xA0,
        0xA5,
        0xEB,
        0xA5,
        0x92,
        0xA5,
        0x92,
        0xA5,
        0xD2,
        0xA5,
        0xCA,
        0xA5,
        0x82,
        0xA5,
        0xE2,
        0xA5,
        0x50,
        0xA5,
        0xB6,
        0xA5,
    ];

    [Fact]
    public async Task Login7_fields()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            (session, cancellation) => session.AcceptLoginAsync(cancellationToken: cancellation)
        );
        SqlServerSourceOptions options = Options(server.Port);
        options.Pooling = true;
        await using (var source = new SqlServerSource(options))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
            await connection.DisposeAsync();
        }

        await server.WhenScriptsCompleteAsync();
        ReadOnlySpan<byte> login = server.Sessions[0].Login.Span;
        Assert.Equal(login.Length, BinaryPrimitives.ReadInt32LittleEndian(login));
        Assert.Equal(0x74000004u, BinaryPrimitives.ReadUInt32LittleEndian(login[4..]));
        Assert.Equal(8000, BinaryPrimitives.ReadInt32LittleEndian(login[8..]));
        Assert.Equal(Login7.OdbcOn, login[25] & Login7.OdbcOn);
        Assert.Equal(0, login[25] & Login7.IntegratedSecurityOn);
        Assert.Equal("host-1", LoginString(login, 36));
        Assert.Equal("user", LoginString(login, 40));
        Assert.Equal(ObfuscatedPassword, LoginBytes(login, 44, 2).ToArray());
        Assert.Equal("Darkraise.Data", LoginString(login, 48));
        Assert.Equal("127.0.0.1", LoginString(login, 52));
        Assert.Equal("Darkraise.Data", LoginString(login, 60));
        Assert.Equal("us_english", LoginString(login, 64));
        Assert.Equal("darkraise", LoginString(login, 68));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(login[80..]));

        // ibExtension points at a DWORD holding the offset of the feature block: UTF8_SUPPORT alone.
        int extension = BinaryPrimitives.ReadUInt16LittleEndian(login[56..]);
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(login[58..]));
        int features = BinaryPrimitives.ReadInt32LittleEndian(login[extension..]);
        Assert.Equal<byte>([0x0A, 0, 0, 0, 0, 0xFF], login[features..].ToArray());
    }

    [Fact]
    public async Task Version_and_routing_refused()
    {
        DatabaseConnectionException tds73 = await RefusedLoginAsync(SqlServerScriptedSession.LoginAnswer(0x730B0003));
        Assert.Contains("0x730B0003", tds73.Message, StringComparison.Ordinal);

        DatabaseConnectionException major12 = await RefusedLoginAsync(SqlServerScriptedSession.LoginAnswer(major: 12));
        Assert.Contains("version 12", major12.Message, StringComparison.Ordinal);

        byte[] routing = [TokenType.EnvChange, 12, 0, EnvChangeType.Routing, 7, 0, 0, 0x99, 0x05, 1, 0, (byte)'h', 0, 0, 0];
        DatabaseConnectionException routed = await RefusedLoginAsync(
            new TdsTokenBuilder().LoginAck(0x74000004, 16).Raw(routing).Done(0, 0)
        );
        Assert.Contains("route", routed.Message, StringComparison.Ordinal);

        string? instance = null;
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                ScriptedMessage preLogin = await session.ReadMessageAsync(cancellation);
                instance = InstanceOption(preLogin.Payload.Span);
                await session.SendPreLoginAnswerAsync(
                    EncryptionOption.On,
                    acknowledgeInstance: false,
                    cancellationToken: cancellation
                );
            }
        );
        SqlServerSourceOptions named = Options(server.Port);
        named.DataSource = $"127.0.0.1\\inst,{server.Port}";
        var writes = new List<ReadOnlyMemory<byte>>();
        named.WriteObserver = bytes => writes.Add(bytes.ToArray());
        DatabaseConnectionException unacknowledged = await OpenFailsAsync(named);
        await server.WhenScriptsCompleteAsync();
        Assert.Equal("inst", instance);
        Assert.Contains("inst", unacknowledged.Message, StringComparison.Ordinal);
        Assert.Equal([PacketType.PreLogin], TdsWrites.Messages(writes).Select(m => m.Type));
    }

    [Fact]
    public async Task Session_check()
    {
        string? sql = null;
        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.AcceptLoginAsync(
                        SqlServerScriptedSession.DefaultOptions | 16384,
                        cancellationToken: cancellation
                    );
                    ScriptedMessage check = session.Received[^1];
                    Assert.Equal(PacketType.SqlBatch, check.Type);
                    sql = Encoding.Unicode.GetString(check.Payload.Span[22..]);
                }
            )
        )
        {
            DatabaseConnection connection = await OpenAsync(Options(server.Port));
            await connection.DisposeAsync();
            await server.WhenScriptsCompleteAsync();
        }

        Assert.Equal("SELECT @@OPTIONS", sql);

        DatabaseConnectionException implicitTransactions = await RefusedOptionsAsync(SqlServerScriptedSession.DefaultOptions | 2);
        Assert.Contains("user options", implicitTransactions.Message, StringComparison.Ordinal);
        Assert.Contains("IMPLICIT_TRANSACTIONS", implicitTransactions.Message, StringComparison.Ordinal);

        DatabaseConnectionException noCount = await RefusedOptionsAsync(SqlServerScriptedSession.DefaultOptions | 512);
        Assert.Contains("user options", noCount.Message, StringComparison.Ordinal);
        Assert.Contains("NOCOUNT", noCount.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Session_check_row_without_a_column_fails()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(SqlServerScriptedSession.LoginAnswer(), cancellation);
                session.PacketSize = 8000;
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().ColMetadata().Row().Done(0x0010, 1), cancellation);
            }
        );

        DatabaseException failure = await Assert.ThrowsAnyAsync<DatabaseException>(async () =>
            await OpenAsync(Options(server.Port))
        );
        Assert.Contains("@@OPTIONS", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Connect_timeout_across_addresses()
    {
        // Bound and never listening: a freed port could be given to another test's server.
        using Socket first = Bound();
        using Socket second = Bound();
        int closed = PortOf(first);
        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                (session, cancellation) => session.AcceptLoginAsync(cancellationToken: cancellation)
            )
        )
        {
            SqlServerSourceOptions options = Options(server.Port);
            options.ConnectTimeout = TimeSpan.FromSeconds(60);
            options.ResolverForTest = (_, _) =>
                ValueTask.FromResult<IPEndPoint[]>([new(IPAddress.Loopback, closed), new(IPAddress.Loopback, server.Port)]);
            DatabaseConnection connection = await OpenAsync(options);
            await connection.DisposeAsync();
            await server.WhenScriptsCompleteAsync();
        }

        SqlServerSourceOptions refused = Options(closed);
        refused.ConnectTimeout = TimeSpan.FromSeconds(60);
        refused.ResolverForTest = (_, _) =>
            ValueTask.FromResult<IPEndPoint[]>([new(IPAddress.Loopback, closed), new(IPAddress.Loopback, PortOf(second))]);
        DatabaseConnectionException bothRefused = await OpenFailsAsync(refused);
        Assert.True(bothRefused.IsTransient);

        await using SqlServerScriptedServer silent = await SqlServerScriptedServer.StartAsync(
            (_, _) => Task.CompletedTask,
            new SqlServerScriptedServerOptions { NeverRead = true }
        );
        SqlServerSourceOptions slow = Options(silent.Port);
        slow.ConnectTimeout = TimeSpan.FromSeconds(1);
        var watch = Stopwatch.StartNew();
        await OpenFailsAsync(slow);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"the open failed after {watch.Elapsed}");
    }

    // LOGIN7 addresses its strings with 16-bit offsets: a longer record is refused before it is sent.
    [Fact]
    public async Task Oversized_login_record()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
            }
        );
        SqlServerSourceOptions options = Options(server.Port);
        options.ApplicationName = new string('a', 40_000);
        var writes = new List<ReadOnlyMemory<byte>>();
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());
        DatabaseConnectionException refused = await OpenFailsAsync(options);
        await server.WhenScriptsCompleteAsync();
        Assert.Contains("64 KiB", refused.Message, StringComparison.Ordinal);
        Assert.False(refused.IsTransient);
        Assert.DoesNotContain(TdsWrites.Messages(writes), m => m.Type == PacketType.Login7);
    }

    // Both messages take several packets. The session check that follows a login writes over the buffer's start.
    [Theory]
    [InlineData(PacketType.Login7, false)]
    [InlineData(PacketType.Login7, true)]
    [InlineData(PacketType.Sspi, false)]
    [InlineData(PacketType.Sspi, true)]
    public async Task A_sent_credential_is_erased(byte type, bool sendFails)
    {
        bool integrated = type == PacketType.Sspi;
        var sent = new List<ReadOnlyMemory<byte>>();
        var answer = new LongAnswers();
        int overwritten = 0;
        var options = new SqlServerSourceOptions
        {
            DataSource = "h",
            UserId = integrated ? null : "user",
            Password = integrated ? null : Password,
            IntegratedSecurity = integrated,
            ApplicationName = new string('a', 5_000),
            WriteObserver = bytes =>
            {
                overwritten = bytes.Length;
                if (bytes.Span[0] != type)
                {
                    return;
                }

                DatabaseBuffers.RequestedForTests = null;
                sent.Add(bytes);
                if (sendFails)
                {
                    overwritten = 0;
                    throw new IOException("reset");
                }
            },
        };
        byte[] server = SqlServerScriptedStream.Join(
            integrated ? new TdsTokenBuilder().Sspi([1, 2, 3]).ToPackets() : [],
            SqlServerScriptedSession.LoginAnswer().ToPackets(),
            new TdsTokenBuilder()
                .ColMetadata(new ColumnSpec("", TdsTokenBuilder.Types.IntN, 4))
                .Row(SqlServerScriptedSession.DefaultOptions)
                .Done(0x0010, 1)
                .ToPackets()
        );
        await using SqlServerConnection connection = SqlServerConnection.ForStream(new SqlServerScriptedStream(server), options);

        Task login = connection.LoginForTestAsync(integrated ? answer : null, TestContext.Current.CancellationToken).AsTask();
        if (sendFails)
        {
            await Assert.ThrowsAsync<DatabaseConnectionException>(() => login);
        }
        else
        {
            await login;
        }

        byte[] left = [.. sent.SelectMany(packet => packet.ToArray()).Skip(overwritten)];
        Assert.NotEmpty(left);
        Assert.Equal(new byte[left.Length], left);
        if (integrated)
        {
            // The answer outgrows the buffer LOGIN7 left, which takes the whole of it at once.
            Assert.Single(answer.Requests);
        }
    }

    // LOGIN7 takes its whole size before the first secret byte, so no copy stays in an outgrown buffer.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_credential_message_takes_its_buffer_once(bool integrated)
    {
        var requests = new List<long>();
        using var writer = new TdsPacketWriter(4_096);
        writer.Begin(PacketType.Login7);
        DatabaseBuffers.RequestedForTests = requests.Add;
        try
        {
            var request = new Login7Request(
                Login7.TdsVersion74,
                8_000,
                "host",
                "user",
                Password,
                new string('a', 10_000),
                "server",
                "",
                "",
                integrated
            );
            Login7.Write(writer, request, integrated ? new byte[30_000] : []);
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }

        Assert.True(writer.Complete().Length <= Assert.Single(requests));
    }

    private static SqlServerSourceOptions Options(int port) =>
        new()
        {
            DataSource = $"127.0.0.1,{port}",
            UserId = "user",
            Password = Password,
            InitialCatalog = "darkraise",
            CurrentLanguage = "us_english",
            WorkstationId = "host-1",
            RootCertificate = SqlServerScriptedServer.RootPath,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            // These tests inspect the connection itself, which only an unpooled source hands out.
            Pooling = false,
        };

    private static async Task<DatabaseConnection> OpenAsync(SqlServerSourceOptions options)
    {
        await using var source = new SqlServerSource(options);
        return await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
    }

    private static Task<DatabaseConnectionException> OpenFailsAsync(SqlServerSourceOptions options) =>
        Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenAsync(options));

    // A server that accepts pre-login and TLS, reads LOGIN7 and answers it with the given tokens; asserts that the
    // client sent nothing after LOGIN7.
    private static async Task<DatabaseConnectionException> RefusedLoginAsync(TdsTokenBuilder answer)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(answer, cancellation);
            }
        );
        SqlServerSourceOptions options = Options(server.Port);
        var writes = new List<ReadOnlyMemory<byte>>();
        options.WriteObserver = bytes => writes.Add(bytes.ToArray());
        DatabaseConnectionException refused = await OpenFailsAsync(options);
        await server.WhenScriptsCompleteAsync();
        Assert.Equal([PacketType.PreLogin, PacketType.Login7], TdsWrites.Messages(writes).Select(m => m.Type));
        return refused;
    }

    private static async Task<DatabaseConnectionException> RefusedOptionsAsync(int options)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            (session, cancellation) => session.AcceptLoginAsync(options, cancellationToken: cancellation)
        );
        DatabaseConnectionException refused = await OpenFailsAsync(Options(server.Port));
        await server.WhenScriptsCompleteAsync();
        return refused;
    }

    private static Socket Bound()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return socket;
    }

    private static int PortOf(Socket socket) => ((IPEndPoint)socket.LocalEndPoint!).Port;

    private static ReadOnlySpan<byte> LoginBytes(ReadOnlySpan<byte> login, int entry, int unit) =>
        login.Slice(
            BinaryPrimitives.ReadUInt16LittleEndian(login[entry..]),
            BinaryPrimitives.ReadUInt16LittleEndian(login[(entry + 2)..]) * unit
        );

    private static string LoginString(ReadOnlySpan<byte> login, int entry) =>
        Encoding.Unicode.GetString(LoginBytes(login, entry, 2));

    // The INSTOPT value of a pre-login request, without its terminating NUL.
    private static string? InstanceOption(ReadOnlySpan<byte> payload)
    {
        for (int position = 0; payload[position] != PreLoginMessage.Terminator; position += 5)
        {
            if (payload[position] == PreLoginMessage.InstanceOption)
            {
                int offset = BinaryPrimitives.ReadUInt16BigEndian(payload[(position + 1)..]);
                int length = BinaryPrimitives.ReadUInt16BigEndian(payload[(position + 3)..]);
                return Encoding.UTF8.GetString(payload.Slice(offset, length)).TrimEnd('\0');
            }
        }

        return null;
    }

    // A short first token, then an answer of several packets; keeps the buffer requests made after the answer.
    private sealed class LongAnswers : IIntegratedAuthenticator
    {
        private bool _started;

        public List<long> Requests { get; } = [];

        public ReadOnlyMemory<byte> Next(ReadOnlySpan<byte> serverToken, out NegotiateAuthenticationStatusCode status)
        {
            status = _started ? NegotiateAuthenticationStatusCode.Completed : NegotiateAuthenticationStatusCode.ContinueNeeded;
            byte[] token = new byte[_started ? 60_000 : 4];
            Array.Fill(token, (byte)0x5A);
            DatabaseBuffers.RequestedForTests = _started ? Requests.Add : null;
            _started = true;
            return token;
        }

        public void Dispose() { }
    }
}
