using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class TlsTests
{
    [Fact]
    public async Task Required_without_server_ssl_names_sslmode_none()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.SendHandshakeAsync(
                    capabilities: MySqlScriptedSession.RequiredCapabilities,
                    cancellationToken: cancellation
                );
                await session.ReadPacketAsync(cancellation);
            }
        );
        MySqlSourceOptions options = Options(server.Port);

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenAsync(options, timeout.Token));

        Assert.Contains("SslMode=None", error.Message, StringComparison.Ordinal);
        Assert.Contains("SslMode=Required", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.Empty(Assert.Single(server.Sessions).Received);
    }

    [Fact]
    public async Task Preferred_falls_back_to_plaintext()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        byte[]? response = null;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.SendHandshakeAsync(
                    capabilities: MySqlScriptedSession.RequiredCapabilities,
                    cancellationToken: cancellation
                );
                response = await session.ReadPacketAsync(cancellation);
                await session.SendPacketAsync(new byte[] { 0x01, 0x03 }, cancellation);
                await session.SendOkAsync(cancellationToken: cancellation);
                await session.AnswerSessionSetupAsync(cancellationToken: cancellation);
            }
        );
        MySqlSourceOptions options = Options(server.Port);
        options.SslMode = MySqlSslMode.Preferred;

        await (await OpenAsync(options, timeout.Token)).DisposeAsync();

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.NotNull(response);
        Assert.True(response.Length > 32, "the first packet is the full handshake response, not the short SSLRequest");
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(response) & CapabilityFlags.Ssl);
    }

    [Fact]
    public async Task Ssl_request_is_the_response_head_with_client_ssl()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        byte[]? request = null;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.SendHandshakeAsync(cancellationToken: cancellation);
                request = await session.ReadPacketAsync(cancellation);
            }
        );
        MySqlSourceOptions options = Options(server.Port);
        options.TrustServerCertificate = true;

        // The scripted server closes instead of answering the TLS client hello.
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenAsync(options, timeout.Token));

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.NotNull(request);
        Assert.Equal(32, request.Length);
        Assert.Equal(1, Assert.Single(server.Sessions).Received[0].SequenceId);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(request);
        Assert.Equal(Handshake.ClientFlags(options) | CapabilityFlags.Ssl, flags);
        Assert.Equal(Handshake.Collation, request[8]);
        Assert.True(request.AsSpan(9).IndexOfAnyExcept((byte)0) < 0, "the filler is zero");
    }

    [Fact]
    public async Task Switching_streams_refuses_bytes_read_before_tls()
    {
        byte[] twoPackets = [1, 0, 0, 0, 0x0A, 1, 0, 0, 1, 0x00];
        using var reader = new PacketReader(new MemoryStream(twoPackets), new DatabaseLimits());
        await reader.ReadAsync(PacketKind.Handshake, CancellationToken.None);

        var error = Assert.Throws<DatabaseProtocolException>(() => reader.UseStream(new MemoryStream()));

        Assert.Contains("before TLS", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Switching_streams_reads_from_the_new_stream()
    {
        using var reader = new PacketReader(new MemoryStream([1, 0, 0, 0, 0x0A]), new DatabaseLimits());
        await reader.ReadAsync(PacketKind.Handshake, CancellationToken.None);

        reader.UseStream(new MemoryStream([1, 0, 0, 2, 0x07]));
        reader.SequenceId = 2;
        ReadOnlyMemory<byte> packet = await reader.ReadAsync(PacketKind.Handshake, CancellationToken.None);

        Assert.Equal(new byte[] { 0x07 }, packet.ToArray());
    }

    private static MySqlSourceOptions Options(int port) =>
        new()
        {
            Server = "127.0.0.1",
            Port = port,
            UserId = "user",
            Password = "S3cr3t-tls",
            Database = "db",
            Pooling = false,
            ConnectTimeout = TimeSpan.FromSeconds(20),
        };

    private static async Task<DatabaseConnection> OpenAsync(MySqlSourceOptions options, CancellationToken cancellationToken)
    {
        await using var source = new MySqlSource(options);
        return await source.OpenConnectionAsync(cancellationToken);
    }
}
