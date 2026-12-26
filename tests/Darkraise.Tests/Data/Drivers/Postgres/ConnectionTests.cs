using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ConnectionTests
{
    private const string Password = "S3cr3t-connect";

    [Fact]
    public async Task Startup_sends_protocol_3_0_and_the_session_settings()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.SendAuthenticationOkAsync(cancellation);
                await session.SendAsync(
                    (byte)'S',
                    Backend.Join(Backend.CString("server_version"), Backend.CString("18.1")),
                    cancellation
                );
                await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(42), [1, 2, 3, 4]), cancellation);
                await session.SendReadyForQueryAsync((byte)'I', cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );
        PostgresSourceOptions options = Options(server.Port);
        options.ApplicationName = "app";
        options.SearchPath = "s";

        await using (var source = new PostgresSource(options))
        {
            var connection = (PostgresConnection)await source.OpenConnectionAsync(timeout.Token);
            Assert.Equal(42, connection.ProcessId);
            Assert.Equal([1, 2, 3, 4], connection.SecretKey);
            Assert.Equal((byte)'I', connection.TransactionStatus);
            Assert.Equal("18.1", connection.ServerParameters["server_version"]);
            await connection.DisposeAsync();
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        IReadOnlyList<ReceivedMessage> received = Assert.Single(server.Sessions).Received;
        Assert.Equal(0, received[0].Type);
        Assert.Equal(196608, BinaryPrimitives.ReadInt32BigEndian(received[0].Body));
        Assert.Equal(
            [
                ("user", "user"),
                ("database", "db"),
                ("client_encoding", "UTF8"),
                ("DateStyle", "ISO, MDY"),
                ("application_name", "app"),
                ("search_path", "s"),
            ],
            StartupPairs(received[0].Body)
        );
        Assert.Equal((byte)'X', received[^1].Type);
    }

    [Theory]
    [InlineData("28P01", false, false)]
    [InlineData("53300", false, true)]
    [InlineData("57P01", false, true)]
    [InlineData("57P03", false, true)]
    [InlineData("3D000", true, false)]
    public async Task A_server_error_before_ready_is_a_connection_exception(string code, bool afterOk, bool transient)
    {
        Exception? error = await OpenAgainstAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                if (afterOk)
                {
                    await session.SendAuthenticationOkAsync(cancellation);
                }

                await session.SendErrorAsync(
                    new Dictionary<char, string>
                    {
                        ['S'] = "FATAL",
                        ['V'] = "FATAL",
                        ['C'] = code,
                        ['M'] = $"text of {Password}",
                    },
                    cancellation
                );
                await session.CloseAsync();
            }
        );

        var connection = Assert.IsType<DatabaseConnectionException>(error);
        Assert.Equal(transient, connection.IsTransient);
        Assert.False(connection.OutcomeUnknown);
        var inner = Assert.IsType<DatabaseServerException>(connection.InnerException);
        Assert.Equal(code, inner.SqlState);
        Assert.DoesNotContain(Password, connection.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NegotiateProtocolVersion_is_a_protocol_error(bool afterOk)
    {
        Exception? error = await OpenAgainstAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                if (afterOk)
                {
                    await session.SendAuthenticationOkAsync(cancellation);
                }

                await session.SendAsync(
                    (byte)'v',
                    Backend.Join(Backend.Int32(0), Backend.Int32(1), Backend.CString("_pq_.unknown")),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
            }
        );

        var protocol = Assert.IsType<DatabaseProtocolException>(error);
        Assert.Contains("NegotiateProtocolVersion", protocol.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("_pq_.unknown", protocol.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_large_message_before_the_first_ready_is_refused(bool afterOk)
    {
        string large = new('x', 65 * 1024);
        Exception? error = await OpenAgainstAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                if (afterOk)
                {
                    await session.SendAuthenticationOkAsync(cancellation);
                    await UnlessResetAsync(() =>
                        session.SendAsync((byte)'S', Backend.Join(Backend.CString("p"), Backend.CString(large)), cancellation)
                    );
                }
                else
                {
                    await UnlessResetAsync(() =>
                        session.SendErrorAsync(
                            new Dictionary<char, string>
                            {
                                ['S'] = "FATAL",
                                ['V'] = "FATAL",
                                ['C'] = "28P01",
                                ['M'] = large,
                            },
                            cancellation
                        )
                    );
                }
            }
        );

        var protocol = Assert.IsType<DatabaseProtocolException>(error);
        Assert.Contains(
            $"MaxStartupMessageBytes (a fixed protocol bound before the first ReadyForQuery) is {MessageReader.MaxStartupMessageBytes};",
            protocol.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(afterOk ? "in ParameterStatus" : "in ErrorResponse", protocol.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(DatabaseLimits), protocol.Message, StringComparison.Ordinal);
    }

    // 32 names of 3 bytes with values of 8,189 bytes retain exactly MaxServerParameterBytes (262,144).
    [Theory]
    [InlineData(32, 0, false, true)]
    [InlineData(32, 1, false, false)]
    [InlineData(40, 0, true, true)]
    public async Task Retained_server_parameters_are_bounded_in_bytes(int count, int lastExtra, bool repeated, bool opens)
    {
        string value = new('v', 8189);
        Exception? error = await OpenAgainstAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await UnlessResetAsync(async () =>
                {
                    await session.SendAuthenticationOkAsync(cancellation);
                    for (int i = 0; i < count; i++)
                    {
                        await session.SendAsync(
                            (byte)'S',
                            Backend.Join(
                                Backend.CString(repeated ? "p00" : $"p{i:D2}"),
                                Backend.CString(i == count - 1 ? value + new string('v', lastExtra) : value)
                            ),
                            cancellation
                        );
                    }

                    await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(7), [9, 9, 9, 9]), cancellation);
                    await session.SendReadyForQueryAsync((byte)'I', cancellation);
                    await session.ReadMessageAsync(cancellation);
                });
            }
        );

        if (opens)
        {
            Assert.Null(error);
            return;
        }

        var protocol = Assert.IsType<DatabaseProtocolException>(error);
        Assert.Contains(
            $"more than {PostgresConnection.MaxServerParameterBytes} bytes of parameter names and values",
            protocol.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(value, protocol.Message, StringComparison.Ordinal);
    }

    // The driver refuses a message at its header and closes the socket, which can reset the script's later sends and reads.
    private static async Task UnlessResetAsync(Func<Task> exchange)
    {
        try
        {
            await exchange();
        }
        catch (IOException) { }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_resolved_address_is_tried_in_order(bool ipv6First)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(ReadyScript);
        // With IPv4 first, a listener on [::1] at the same port counts any connection that skipped the IPv4 address.
        TcpListener? ipv6 = null;
        int ipv6Accepts = 0;
        Task? accepting = null;
        if (!ipv6First)
        {
            Assert.SkipUnless(Socket.OSSupportsIPv6, "this host has no IPv6");
            try
            {
                ipv6 = new TcpListener(IPAddress.IPv6Loopback, server.Port);
                ipv6.Start();
            }
            catch (SocketException e)
            {
                Assert.Skip($"[::1]:{server.Port} cannot be bound: {e.SocketErrorCode}");
            }

            accepting = AcceptAndCountAsync(ipv6, () => Interlocked.Increment(ref ipv6Accepts));
        }

        try
        {
            var resolved = new List<string>();
            IPAddress[] addresses = ipv6First
                ? [IPAddress.IPv6Loopback, IPAddress.Loopback]
                : [IPAddress.Loopback, IPAddress.IPv6Loopback];
            await using var source = new PostgresSource(Options(server.Port, host: "db.invalid"))
            {
                Resolver = (host, _) =>
                {
                    resolved.Add(host);
                    return Task.FromResult(addresses);
                },
            };

            var connection = (PostgresConnection)await source.OpenConnectionAsync(timeout.Token);
            EndPoint? remote = connection.RemoteEndPoint;
            await connection.DisposeAsync();

            await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
            Assert.Equal(["db.invalid"], resolved);
            Assert.Single(server.Sessions);
            Assert.Equal(IPAddress.Loopback, Assert.IsType<IPEndPoint>(remote).Address);
            Assert.Equal(0, Volatile.Read(ref ipv6Accepts));
        }
        finally
        {
            ipv6?.Stop();
            if (accepting is not null)
            {
                await accepting;
            }
        }
    }

    private static async Task AcceptAndCountAsync(TcpListener listener, Action accepted)
    {
        try
        {
            while (true)
            {
                using TcpClient client = await listener.AcceptTcpClientAsync();
                accepted();
            }
        }
        catch (Exception e) when (e is SocketException or InvalidOperationException)
        {
            // The listener was stopped: disposed during an accept, or not listening any more between two of them.
        }
    }

    // Well under the 15 s default Timeout, so the 200 ms Timeout is what ended the open, with room for a host loaded by
    // the full suite, where 2 s was exceeded.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Dns_failure_and_connect_timeout_are_transient()
    {
        await using (
            var source = new PostgresSource(Options(5432, host: "db.invalid"))
            {
                Resolver = (_, _) => throw new SocketException((int)SocketError.HostNotFound),
            }
        )
        {
            var clock = Stopwatch.StartNew();
            var dns = await Assert.ThrowsAsync<DatabaseConnectionException>(() => source.OpenConnectionAsync().AsTask());
            Assert.True(clock.Elapsed < Bound, clock.Elapsed.ToString());
            Assert.True(dns.IsTransient);
            Assert.Contains("db.invalid", dns.Message, StringComparison.Ordinal);
        }

        await using ScriptedServer silent = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );
        PostgresSourceOptions options = Options(silent.Port);
        options.Timeout = TimeSpan.FromMilliseconds(200);
        await using (var source = new PostgresSource(options))
        {
            var clock = Stopwatch.StartNew();
            var timedOut = await Assert.ThrowsAsync<DatabaseConnectionException>(() => source.OpenConnectionAsync().AsTask());
            Assert.True(clock.Elapsed < Bound, clock.Elapsed.ToString());
            Assert.True(timedOut.IsTransient);
            Assert.False(timedOut.OutcomeUnknown);
            Assert.Contains("Timeout", timedOut.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_refused_connect_is_transient()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        await using var source = new PostgresSource(Options(port));
        var refused = await Assert.ThrowsAsync<DatabaseConnectionException>(() => source.OpenConnectionAsync().AsTask());

        Assert.True(refused.IsTransient);
        Assert.Contains($"127.0.0.1:{port}", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, refused.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_open_is_not_wrapped()
    {
        await using ScriptedServer silent = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await using var source = new PostgresSource(Options(silent.Port));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.OpenConnectionAsync(cancel.Token).AsTask());
    }

    private static async Task ReadyScript(ScriptedSession session, CancellationToken cancellation)
    {
        await session.ReadStartupAsync(cancellation);
        await session.SendAuthenticationOkAsync(cancellation);
        await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(7), [9, 9, 9, 9]), cancellation);
        await session.SendReadyForQueryAsync((byte)'I', cancellation);
        await session.ReadMessageAsync(cancellation);
    }

    private static async Task<Exception?> OpenAgainstAsync(Func<ScriptedSession, CancellationToken, Task> script)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(script);
        Exception? error = null;
        await using (var source = new PostgresSource(Options(server.Port)))
        {
            try
            {
                DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
                await connection.DisposeAsync();
            }
            catch (Exception e)
            {
                error = e;
            }
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        return error;
    }

    private static PostgresSourceOptions Options(int port, string host = "127.0.0.1") =>
        new()
        {
            Host = host,
            Port = port,
            Database = "db",
            Username = "user",
            Password = Password,
            SslMode = PostgresSslMode.Disable,
            // These tests inspect the connection itself, which only an unpooled source hands out.
            Pooling = false,
        };

    private static List<(string, string)> StartupPairs(byte[] body)
    {
        var pairs = new List<(string, string)>();
        int position = 4;
        while (body[position] != 0)
        {
            string key = CString(body, ref position);
            pairs.Add((key, CString(body, ref position)));
        }

        Assert.Equal(body.Length - 1, position);
        return pairs;
    }

    private static string CString(byte[] body, ref int position)
    {
        int end = Array.IndexOf(body, (byte)0, position);
        string text = Encoding.UTF8.GetString(body, position, end - position);
        position = end + 1;
        return text;
    }
}
