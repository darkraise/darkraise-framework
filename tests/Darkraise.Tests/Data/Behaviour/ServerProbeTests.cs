using System.Net;
using System.Net.Sockets;
using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class ServerProbeTests
{
    // The limit of a probe that has to end by itself.
    private static readonly TimeSpan Unreached = TimeSpan.FromSeconds(30);

    private static readonly byte[] SslRequest = [0x00, 0x00, 0x00, 0x08, 0x04, 0xD2, 0x16, 0x2F];
    private static readonly byte[] MySqlHandshake = MySqlPacket([0x0A, .. "8.4.7"u8, 0x00, .. new byte[20]]);
    private static readonly byte[] PreloginResponse = TdsPacket(
        0x04,
        [0x00, 0x00, 0x06, 0x00, 0x06, 0xFF, 0x10, 0x00, 0x10, 0xEB, 0x00, 0x00]
    );

    private static byte[] MySqlPacket(byte[] payload) =>
        [(byte)payload.Length, (byte)(payload.Length >> 8), (byte)(payload.Length >> 16), 0x00, .. payload];

    private static byte[] TdsPacket(byte type, byte[] payload)
    {
        int length = 8 + payload.Length;
        return [type, 0x01, (byte)(length >> 8), (byte)length, 0x00, 0x00, 0x01, 0x00, .. payload];
    }

    private static DatabaseServer Server(string provider, int port) =>
        new($"{provider}-test", provider, "1", "127.0.0.1", port, "darkraise", "Darkraise_test_1", "darkraise_test");

    [Fact]
    public void Postgres_accepts_only_S_or_N()
    {
        ServerProbe.ParsePostgres("S"u8);
        ServerProbe.ParsePostgres("N"u8);

        foreach (byte[] answer in new byte[][] { [], "E"u8.ToArray(), "SN"u8.ToArray() })
            Assert.Throws<FormatException>(() => ServerProbe.ParsePostgres(answer));
    }

    [Fact]
    public void MySql_reads_the_version_of_a_protocol_10_handshake()
    {
        Assert.Equal("8.4.7", ServerProbe.ParseMySql(MySqlHandshake));

        byte[][] malformed =
        [
            MySqlPacket([0xFF, 0x10, 0x04, .. "Too many connections"u8]),
            MySqlPacket([0x09, .. "8.4.7"u8, 0x00, .. new byte[20]]),
            MySqlPacket([0x0A, .. "8.4.7"u8]),
            MySqlHandshake[..10],
        ];
        foreach (byte[] packet in malformed)
            Assert.Throws<FormatException>(() => ServerProbe.ParseMySql(packet));
    }

    [Fact]
    public void SqlServer_reads_the_version_option_of_a_prelogin_response()
    {
        Assert.Equal("16.0", ServerProbe.ParseSqlServer(PreloginResponse));

        byte[][] malformed =
        [
            [0x12, .. PreloginResponse[1..]],
            TdsPacket(0x04, [0x01, 0x00, 0x06, 0x00, 0x01, 0xFF, 0x02]),
            TdsPacket(0x04, [0x00, 0x00, 0x40, 0x00, 0x06, 0xFF, 0x10, 0x00, 0x10, 0xEB, 0x00, 0x00]),
            TdsPacket(0x04, [0x00, 0x00, 0x05, 0x00, 0x06, 0x10, 0x00, 0x10, 0xEB, 0x00, 0x00]),
        ];
        foreach (byte[] packet in malformed)
            Assert.Throws<FormatException>(() => ServerProbe.ParseSqlServer(packet));
    }

    [Theory]
    [InlineData("postgres", "18", "18.1 (Debian 18.1-1)", true)]
    [InlineData("mysql", "8.4", "8.4.7", true)]
    [InlineData("sqlserver", "2025", "17.0", true)]
    [InlineData("sqlserver", "2022", "16.0", true)]
    [InlineData("sqlserver", "2019", "15.0", true)]
    [InlineData("postgres", "18", "17.6", false)]
    [InlineData("postgres", "18", "180", false)]
    [InlineData("mysql", "8.4", "8.40.1", false)]
    [InlineData("mysql", "8.4", "8.0.44", false)]
    [InlineData("sqlserver", "2022", "15.0", false)]
    [InlineData("sqlserver", "2030", "16.0", false)]
    public void Versions_match_by_the_provider_rule(string provider, string label, string reported, bool matches) =>
        Assert.Equal(matches, ServerProbe.VersionMatches(provider, label, reported));

    [Theory]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    public async Task A_peer_that_is_not_the_server_fails_within_the_limit(string provider)
    {
        (string Name, Func<NetworkStream, Task>? Peer)[] peers =
        [
            ("closed port", null),
            ("closes at once", _ => Task.CompletedTask),
            ("sends nothing", _ => Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken)),
            (
                "answers as a web server",
                async stream =>
                {
                    await stream.WriteAsync("HTTP/1.1 400 Bad"u8.ToArray());
                    await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
                }
            ),
        ];
        foreach ((string name, Func<NetworkStream, Task>? peer) in peers)
        {
            bool silent = name == "sends nothing";
            TimeSpan limit = silent ? TimeSpan.FromMilliseconds(500) : Unreached;

            BehaviourFailedException failure = await WithPeerAsync(
                peer,
                port =>
                    Assert.ThrowsAsync<BehaviourFailedException>(() =>
                        ServerProbe.OpenAsync(Server(provider, port), limit, CancellationToken.None)
                    )
            );

            Assert.StartsWith($"{provider}-test: ", failure.Message, StringComparison.Ordinal);
            Assert.True(
                silent == failure.Message.Contains("no answer within", StringComparison.Ordinal),
                $"{name}: {failure.Message}"
            );
        }
    }

    [Fact]
    public async Task A_listening_server_reports_its_version()
    {
        byte[] postgresRequest = new byte[8];
        string? postgres = await WithPeerAsync(
            async stream =>
            {
                await stream.ReadExactlyAsync(postgresRequest);
                await stream.WriteAsync("N"u8.ToArray());
            },
            port => ServerProbe.OpenAsync(Server("postgres", port), CancellationToken.None)
        );
        Assert.Null(postgres);
        Assert.Equal(SslRequest, postgresRequest);

        string? mySql = await WithPeerAsync(
            stream => stream.WriteAsync(MySqlHandshake).AsTask(),
            port => ServerProbe.OpenAsync(Server("mysql", port), CancellationToken.None)
        );
        Assert.Equal("8.4.7", mySql);

        byte[] preloginHeader = new byte[8];
        string? sqlServer = await WithPeerAsync(
            async stream =>
            {
                await stream.ReadExactlyAsync(preloginHeader);
                await stream.ReadExactlyAsync(new byte[(preloginHeader[2] << 8 | preloginHeader[3]) - 8]);
                await stream.WriteAsync(PreloginResponse);
            },
            port => ServerProbe.OpenAsync(Server("sqlserver", port), CancellationToken.None)
        );
        Assert.Equal("16.0", sqlServer);
        Assert.Equal([0x12, 0x01], preloginHeader[..2]);

        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        await WithPeerAsync(
            stream => stream.WriteAsync(MySqlHandshake).AsTask(),
            port =>
                Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    ServerProbe.OpenAsync(Server("mysql", port), cancelled.Token)
                )
        );
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    public async Task A_wrong_peer_is_named_by_what_it_sent(string provider)
    {
        Func<int, Task<BehaviourFailedException>> Probe(TimeSpan limit) =>
            port =>
                Assert.ThrowsAsync<BehaviourFailedException>(() =>
                    ServerProbe.OpenAsync(Server(provider, port), limit, CancellationToken.None)
                );

        BehaviourFailedException webServer = await WithPeerAsync(
            async stream =>
            {
                await stream.WriteAsync("HTTP/1.1 400 Bad"u8.ToArray());
                await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
            },
            Probe(Unreached)
        );
        Assert.Contains("received 48545450", webServer.Message, StringComparison.Ordinal);

        BehaviourFailedException silent = await WithPeerAsync(
            _ => Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken),
            Probe(TimeSpan.FromMilliseconds(500))
        );
        Assert.Equal($"{provider}-test: no answer within 500 ms", silent.Message);
    }

    [Fact]
    public async Task A_mysql_peer_that_is_not_a_handshake_is_named_by_what_it_sent()
    {
        static Func<int, Task<BehaviourFailedException>> Probe(TimeSpan limit) =>
            port =>
                Assert.ThrowsAsync<BehaviourFailedException>(() =>
                    ServerProbe.OpenAsync(Server("mysql", port), limit, CancellationToken.None)
                );
        byte[] error = MySqlPacket([0xFF, 0x10, 0x04, .. "Too many connections"u8]);

        BehaviourFailedException refused = await WithPeerAsync(stream => stream.WriteAsync(error).AsTask(), Probe(Unreached));
        Assert.Contains("not a MySQL protocol 10 handshake", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"received {Convert.ToHexString(error[..16])}", refused.Message, StringComparison.Ordinal);

        // The limit has to expire, but only after the four bytes have arrived.
        BehaviourFailedException stalled = await WithPeerAsync(
            async stream =>
            {
                await stream.WriteAsync(MySqlHandshake.AsMemory(0, 4));
                await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
            },
            Probe(TimeSpan.FromSeconds(3))
        );
        Assert.Equal(
            $"mysql-test: no answer within 3000 ms; received {Convert.ToHexString(MySqlHandshake[..4])}",
            stalled.Message
        );
    }

    [Fact]
    public async Task An_answer_that_arrives_in_two_parts_is_read_whole()
    {
        static Func<NetworkStream, Task> InTwoParts(byte[] answer, int first) =>
            async stream =>
            {
                await stream.WriteAsync(answer.AsMemory(0, first));
                await stream.FlushAsync();
                await Task.Delay(100);
                await stream.WriteAsync(answer.AsMemory(first));
            };

        string? mySql = await WithPeerAsync(
            InTwoParts(MySqlHandshake, 3),
            port => ServerProbe.OpenAsync(Server("mysql", port), CancellationToken.None)
        );
        Assert.Equal("8.4.7", mySql);

        string? sqlServer = await WithPeerAsync(
            async stream =>
            {
                await stream.ReadExactlyAsync(new byte[26]);
                await InTwoParts(PreloginResponse, 5)(stream);
            },
            port => ServerProbe.OpenAsync(Server("sqlserver", port), CancellationToken.None)
        );
        Assert.Equal("16.0", sqlServer);
    }

    [Fact]
    public async Task Cancelling_while_the_probe_waits_is_the_callers_cancellation()
    {
        using CancellationTokenSource caller = new();
        caller.CancelAfter(TimeSpan.FromMilliseconds(100));

        await WithPeerAsync(
            _ => Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken),
            port =>
                Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    ServerProbe.OpenAsync(Server("mysql", port), TimeSpan.FromSeconds(5), caller.Token)
                )
        );
    }

    // Runs the probe against a loopback listener that serves one connection with `peer`; a null peer is a port that
    // was listening a moment ago and is closed now.
    private static async Task<T> WithPeerAsync<T>(Func<NetworkStream, Task>? peer, Func<int, Task<T>> probe)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        if (peer is null)
        {
            listener.Stop();
            return await probe(port);
        }

        using CancellationTokenSource stop = new();
        Task serving = Task.Run(async () =>
        {
            try
            {
                using TcpClient client = await listener.AcceptTcpClientAsync(stop.Token);
                await peer(client.GetStream()).WaitAsync(stop.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException) { }
        });
        try
        {
            return await probe(port);
        }
        finally
        {
            await stop.CancelAsync();
            await serving;
        }
    }
}
