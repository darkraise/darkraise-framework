using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Channels;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// Forwards that listen on the server (RFC 4254 section 7.1, and section 2.4 of OpenSSH's PROTOCOL). The server opens the channels,
// so what it opens is checked, and what it still opens for a forward that has stopped leads nowhere.
public sealed class RemoteForwardTests : IDisposable
{
    private const int Limit = ForwardFace.Limit;
    private const string TcpIp = "forwarded-tcpip";
    private const string StreamLocal = "forwarded-streamlocal@openssh.com";

    // A target that nobody connects to in the test.
    private static readonly SshForwardAddress Nowhere = SshForwardAddress.Loopback(9);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("drf-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Delete(recursive: true);

    // "localhost" asks for the loopback of both families, the empty text for every address.
    [Theory(Timeout = Limit)]
    [InlineData("localhost", "localhost")]
    [InlineData("*", "")]
    [InlineData("0.0.0.0", "0.0.0.0")]
    [InlineData("fd00::1", "fd00::1")]
    [InlineData("app.internal", "app.internal")]
    public async Task The_server_is_asked_for_the_address_and_later_to_let_go_of_it(string host, string asked)
    {
        await using var face = new ForwardFace();
        SshForwardAddress listen = host switch
        {
            "localhost" => SshForwardAddress.Loopback(8080),
            "*" => SshForwardAddress.Any(8080),
            _ => SshForwardAddress.Tcp(host, 8080),
        };
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(listen, Nowhere));
        Task starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync($"GLOBAL tcpip-forward True {ForwardFace.Fields(asked, 8080)}");
        Assert.Equal(SshForwardState.Starting, forward.State);

        // Only an answer to port 0 has a port in it. What a server puts there all the same means nothing.
        face.Grant(4711);
        await starting;
        Assert.Equal(listen, forward.BoundTo);

        Task stopping = forward.StopAsync(Token);
        await face.Server.ExpectAsync($"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields(asked, 8080)}");
        Assert.False(stopping.IsCompleted);
        face.Grant();
        await stopping;
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.Empty(face.LinesOf(LogLevel.Warning));
    }

    [Fact(Timeout = Limit)]
    public async Task A_socket_is_asked_for_by_its_path()
    {
        await using var face = new ForwardFace();
        SshForwardAddress listen = SshForwardAddress.UnixSocket("/run/user/1000/äpp.sock");
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(listen, Nowhere));
        Task starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync(
            $"GLOBAL streamlocal-forward@openssh.com True {ForwardFace.Fields("/run/user/1000/äpp.sock")}"
        );
        face.Grant();
        await starting;
        Assert.Equal(listen, forward.BoundTo);

        Task stopping = forward.StopAsync(Token);
        await face.Server.ExpectAsync(
            $"GLOBAL cancel-streamlocal-forward@openssh.com True {ForwardFace.Fields("/run/user/1000/äpp.sock")}"
        );
        face.Grant();
        await stopping;
    }

    [Fact(Timeout = Limit)]
    public async Task The_port_that_the_server_chose_is_the_one_to_give_back()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Any(0), Nowhere));
        Task starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync($"GLOBAL tcpip-forward True {ForwardFace.Fields("", 0)}");
        face.Grant(45_000);
        await starting;
        Assert.Equal(SshForwardAddress.Any(45_000), forward.BoundTo);

        Task stopping = forward.StopAsync(Token);
        await face.Server.ExpectAsync($"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields("", 45_000)}");
        face.Grant();
        await stopping;

        // Whoever starts it again may get another one.
        starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync($"GLOBAL tcpip-forward True {ForwardFace.Fields("", 0)}");
        face.Grant(45_001);
        await starting;
        Assert.Equal(SshForwardAddress.Any(45_001), forward.BoundTo);
    }

    [Fact(Timeout = Limit)]
    public async Task A_server_that_refuses_fails_the_start()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Loopback(80), Nowhere));
        Task starting = forward.StartAsync(Token);
        await face.Server.ReceiveAsync();

        face.Server.Send(SshMessage.RequestFailure);

        SshForwardException error = await Assert.ThrowsAsync<SshForwardException>(() => starting);
        Assert.Equal(SshForwardError.RefusedByServer, error.Reason);
        Assert.Equal(face.Server.Link.Endpoint, error.Endpoint);
        Assert.Contains("localhost:80", error.Message, StringComparison.Ordinal);
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(error, forward.Failure);

        // Nothing was granted, so there is nothing to give back.
        await forward.StopAsync(Token);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.Null(forward.Failure);
    }

    [Fact(Timeout = Limit)]
    public async Task A_program_on_the_server_talks_to_a_target_of_this_machine()
    {
        await using var face = new ForwardFace();
        using Socket listener = ForwardFace.Listen();
        SshForward forward = await face.StartRemoteAsync(
            SshForwardRequest.Remote(SshForwardAddress.Any(0), ForwardFace.TargetOf(listener)),
            port: 45_000
        );

        // The address is the server's to say: OpenSSH's repeats what it was asked for, others name where the program came in.
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 77, 1000, 100, "10.0.0.7", 45_000, "203.0.113.9\u001b[2J", 51_234);
        using Socket target = await listener.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 77 0 {ForwardFace.Window}");
        SshForwardConnection connection = Assert.Single(forward.Connections);
        Assert.StartsWith("203.0.113.9", connection.Originator, StringComparison.Ordinal);
        Assert.EndsWith(":51234", connection.Originator, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", connection.Originator, StringComparison.Ordinal);
        Assert.Same(forward.Request.Target, connection.Target);

        face.Server.Send(SshMessage.ChannelData, 0, "GET /"u8.ToArray());
        Assert.Equal("GET /", Encoding.ASCII.GetString(await ForwardFace.ReadAsync(target, 5)));
        await ForwardFace.SayAsync(target, "200"u8.ToArray());
        await face.Server.ExpectAsync("DATA 77 200");
        target.Shutdown(SocketShutdown.Send);
        await face.Server.ExpectAsync("EOF 77");
        face.Server.Send(SshMessage.ChannelEof, 0);
        Assert.Empty(await ForwardFace.ReadToEndAsync(target));
        await face.Server.ExpectAsync("CLOSE 77");

        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
        Assert.Equal((3L, 5L), (forward.BytesSent, forward.BytesReceived));
    }

    [Fact(Timeout = Limit)]
    public async Task Both_ends_can_be_sockets()
    {
        RequireUnixSockets();
        string path = Path.Combine(_folder.FullName, "s");
        await using var face = new ForwardFace();
        using Socket listener = ForwardFace.Listen(new UnixDomainSocketEndPoint(path));
        SshForward forward = await face.StartRemoteAsync(
            SshForwardRequest.Remote(SshForwardAddress.UnixSocket("/run/app.sock"), SshForwardAddress.UnixSocket(path))
        );

        // The path has to be that of the forward to the letter.
        face.Server.Send(SshMessage.ChannelOpen, StreamLocal, 76, 1000, 100, "/run/app.sock2", "");
        await face.Server.ExpectAsync("REFUSE 76 1 'No forward listens there.' ''");
        face.Server.Send(SshMessage.ChannelOpen, StreamLocal, 77, 1000, 100, "/run/app.sock", "");
        using Socket target = await listener.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 77 0 {ForwardFace.Window}");
        Assert.Equal("", Assert.Single(forward.Connections).Originator);
        face.Server.Send(SshMessage.ChannelData, 0, "hello"u8.ToArray());
        face.Server.Send(SshMessage.ChannelClose, 0);
        Assert.Equal("hello", Encoding.ASCII.GetString(await ForwardFace.ReadToEndAsync(target)));
    }

    // A server that means harm opens channels to see what this machine lets it reach. It can go on for ever, and the log is not to
    // fill up with it.
    [Fact(Timeout = Limit)]
    public async Task A_channel_that_no_forward_has_asked_for_is_refused()
    {
        await using var face = new ForwardFace();
        using Socket listener = ForwardFace.Listen();
        SshForwardAddress target = ForwardFace.TargetOf(listener);
        SshForward local = await face.StartAsync(SshForwardRequest.Local(SshForwardAddress.Loopback(0), target));
        SshForward remote = await face.StartRemoteAsync(SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), target));

        // That a forward listens on this machine does not open its port to the server.
        int[] ports = [8081, local.BoundTo!.Port, target.Port];
        foreach (int port in ports)
        {
            face.Server.Send(SshMessage.ChannelOpen, TcpIp, 5, 1000, 100, "localhost", port, "10.0.0.1", 1);
            await face.Server.ExpectAsync("REFUSE 5 1 'No forward listens there.' ''");
        }

        face.Server.Send(SshMessage.ChannelOpen, StreamLocal, 6, 1000, 100, "/run/\u001b[2J.sock", "");
        await face.Server.ExpectAsync("REFUSE 6 1 'No forward listens there.' ''");

        Assert.False(listener.Poll(0, SelectMode.SelectRead));
        Assert.Empty(remote.Connections);
        string[] warnings = face.LinesOf(LogLevel.Warning);
        Assert.Equal(2, warnings.Length);
        Assert.Contains($"{TcpIp} for port 8081", warnings[0], StringComparison.Ordinal);
        Assert.Contains($"{StreamLocal} for the socket /run/", warnings[1], StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", warnings[1], StringComparison.Ordinal);
        Assert.Equal(
            2,
            face.LinesOf(LogLevel.Debug).Count(static line => line.Contains("no forward listens", StringComparison.Ordinal))
        );
    }

    // Two addresses of the server may lead to two targets, on the same port.
    [Fact(Timeout = Limit)]
    public async Task Of_two_forwards_on_a_port_the_address_decides()
    {
        await using var face = new ForwardFace();
        using Socket first = ForwardFace.Listen();
        using Socket second = ForwardFace.Listen();
        await face.StartRemoteAsync(SshForwardRequest.Remote(SshForwardAddress.Tcp("10.0.0.1", 80), ForwardFace.TargetOf(first)));
        await face.StartRemoteAsync(SshForwardRequest.Remote(SshForwardAddress.Any(80), ForwardFace.TargetOf(second)));

        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 70, 1000, 100, "", 80, "10.0.0.9", 1);
        using Socket toSecond = await second.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 70 0 {ForwardFace.Window}");
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 71, 1000, 100, "10.0.0.1", 80, "10.0.0.9", 1);
        using Socket toFirst = await first.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 71 1 {ForwardFace.Window}");
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 72, 1000, 100, "10.0.0.2", 80, "10.0.0.9", 1);
        await face.Server.ExpectAsync("REFUSE 72 1 'No forward listens there.' ''");
    }

    // The server is told, so that it ends the connection of its program at once.
    [Fact(Timeout = Limit)]
    public async Task A_target_that_cannot_be_reached_costs_that_connection_alone()
    {
        RequireUnixSockets();
        string path = Path.Combine(_folder.FullName, "s");
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(
            SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), SshForwardAddress.UnixSocket(path))
        );
        var events = new ForwardEvents(forward);
        await face.StartRemoteAsync(forward);
        await events.ExpectAsync("Starting", "Listening localhost:8080");

        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 77, 1000, 100, "localhost", 8080, "10.0.0.9", 51_234);

        await face.Server.ExpectAsync("REFUSE 77 2 'The target of the forward cannot be reached.' ''");
        SshForwardConnectionFailedEventArgs failed = await events.FailureAsync();
        RemoteConnectionException failure = Assert.IsType<RemoteConnectionException>(failed.Failure);
        Assert.Equal(RemotePhase.Connecting, failure.Phase);
        Assert.Contains(RemoteText.Escape(path), failure.Message, StringComparison.Ordinal);
        Assert.Equal("10.0.0.9:51234", failed.Connection.Originator);

        using Socket listener = ForwardFace.Listen(new UnixDomainSocketEndPoint(path));
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 78, 1000, 100, "localhost", 8080, "10.0.0.9", 51_235);
        using Socket target = await listener.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 78 0 {ForwardFace.Window}");
    }

    // The port is taken, so that nobody else gets it meanwhile, but whoever has it does not listen. The address 0.0.0.0 is this
    // machine on Unix, and on Windows nothing that can be connected to, which it says at once. For 127.0.0.1 it would try again
    // for two seconds.
    [Fact(Timeout = Limit)]
    public async Task A_target_that_nobody_listens_on_is_refused_as_well()
    {
        await using var face = new ForwardFace();
        using var idle = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        idle.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        SshForwardAddress target = SshForwardAddress.Tcp("0.0.0.0", ForwardFace.PortOf(idle));
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), target));
        var events = new ForwardEvents(forward);
        await face.StartRemoteAsync(forward);
        await events.ExpectAsync("Starting", "Listening localhost:8080");

        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 77, 1000, 100, "localhost", 8080, "10.0.0.9", 51_234);

        await face.Server.ExpectAsync("REFUSE 77 2 'The target of the forward cannot be reached.' ''");
        SshForwardConnectionFailedEventArgs failed = await events.FailureAsync();
        RemoteConnectionException failure = Assert.IsType<RemoteConnectionException>(failed.Failure);
        Assert.Equal(RemotePhase.Connecting, failure.Phase);
        Assert.Equal(new RemoteEndpoint("0.0.0.0", target.Port), failure.Endpoint);
        Assert.Equal("10.0.0.9:51234", failed.Connection.Originator);
        Assert.Equal(SshForwardState.Listening, forward.State);
    }

    // Neither yes nor no comes from the target. The program on the server hears of it after 30 seconds of the connection's clock.
    [Fact(Timeout = Limit)]
    public async Task A_target_that_does_not_answer_is_given_up()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), "No target stays silent here.");
        await using var face = new ForwardFace();
        using var silent = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        silent.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        Socket? queued = null;
        if (OperatingSystem.IsLinux())
        {
            // The one program in its queue is all that it takes, and Linux leaves the next one without an answer. Windows needs no
            // listener for that: it tries for two seconds before it says that nobody listens.
            silent.Listen(0);
            queued = await ForwardFace.DialAsync(silent.LocalEndPoint!);
        }

        using (queued)
        {
            SshForwardAddress target = ForwardFace.TargetOf(silent);
            SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), target));
            var events = new ForwardEvents(forward);
            await face.StartRemoteAsync(forward);
            await events.ExpectAsync("Starting", "Listening localhost:8080");
            face.Server.Send(SshMessage.ChannelOpen, TcpIp, 77, 1000, 100, "localhost", 8080, "10.0.0.9", 51_234);

            await face.Clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(29));
            Assert.Single(forward.Connections);
            face.Clock.Advance(TimeSpan.FromSeconds(1));

            await face.Server.ExpectAsync("REFUSE 77 2 'The target of the forward cannot be reached.' ''");
            SshForwardConnectionFailedEventArgs failed = await events.FailureAsync();
            RemoteConnectionException failure = Assert.IsType<RemoteConnectionException>(failed.Failure);
            Assert.Contains("did not answer within 30 s", failure.Message, StringComparison.Ordinal);
            Assert.Equal(new RemoteEndpoint("127.0.0.1", target.Port), failure.Endpoint);
            Assert.Equal(RemotePhase.Connecting, failure.Phase);
            Assert.True(failure.IsTransient);
            Assert.Equal(SshForwardState.Listening, forward.State);
        }
    }

    // A connection that failed counts until the application has heard of it. Otherwise a server that opens one after the other
    // would pile them up in front of a handler that is slower.
    [Fact(Timeout = Limit)]
    public async Task No_more_connections_than_the_limit_are_taken_at_a_time()
    {
        RequireUnixSockets();
        await using var face = new ForwardFace(new RemoteLimits { MaxChannels = 1 });
        SshForward forward = await face.StartRemoteAsync(
            SshForwardRequest.Remote(
                SshForwardAddress.Loopback(8080),
                SshForwardAddress.UnixSocket(Path.Combine(_folder.FullName, "none"))
            )
        );
        using var isHeard = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        forward.ConnectionFailed += (_, _) =>
        {
            isHeard.Set();
            goOn.Wait(Token);
        };
        object[] open = [TcpIp, 77, 1000, 100, "localhost", 8080, "10.0.0.9", 1];
        const string Failure = "REFUSE 77 2 'The target of the forward cannot be reached.' ''";
        face.Server.Send(SshMessage.ChannelOpen, open);
        await face.Server.ExpectAsync(Failure);
        isHeard.Wait(Token);

        face.Server.Send(SshMessage.ChannelOpen, open);
        await face.Server.ExpectAsync("REFUSE 77 4 'The forward has as many connections as it takes.' ''");

        goOn.Set();
        string line;
        do
        {
            face.Server.Send(SshMessage.ChannelOpen, open);
            line = ChannelServer.Describe(await face.Server.ReceiveAsync());
        } while (line.StartsWith("REFUSE 77 4 ", StringComparison.Ordinal));

        Assert.Equal(Failure, line);
    }

    // It may have opened them before it heard of the stop.
    [Fact(Timeout = Limit)]
    public async Task What_the_server_still_opens_for_a_stopped_forward_is_refused()
    {
        await using var face = new ForwardFace();
        using Socket listener = ForwardFace.Listen();
        SshForward forward = await face.StartRemoteAsync(
            SshForwardRequest.Remote(SshForwardAddress.Any(0), ForwardFace.TargetOf(listener)),
            port: 45_000
        );
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 70, 1000, 100, "", 45_000, "10.0.0.9", 1);
        using Socket target = await listener.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 70 0 {ForwardFace.Window}");

        Task stopping = forward.StopAsync(Token);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.Null(forward.BoundTo);

        // The live one is cut at once, and does not wait for the server's answer.
        string[] sent =
        [
            ChannelServer.Describe(await face.Server.ReceiveAsync()),
            ChannelServer.Describe(await face.Server.ReceiveAsync()),
        ];
        Assert.Contains("CLOSE 70", sent);
        Assert.Contains($"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields("", 45_000)}", sent);
        await ForwardFace.ExpectResetAsync(target);

        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 71, 1000, 100, "", 45_000, "10.0.0.9", 1);
        await face.Server.ExpectAsync("REFUSE 71 1 'No forward listens there.' ''");
        Assert.False(stopping.IsCompleted);
        face.Grant();
        await stopping;

        // Nor does it end with the answer, for some servers go on listening whatever they say.
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 72, 1000, 100, "", 45_000, "10.0.0.9", 1);
        await face.Server.ExpectAsync("REFUSE 72 1 'No forward listens there.' ''");
        Assert.False(listener.Poll(0, SelectMode.SelectRead));
        Assert.Empty(face.LinesOf(LogLevel.Warning));
    }

    // The one that stopped was open to the network, and the other is for the server's own programs.
    [Fact(Timeout = Limit)]
    public async Task What_comes_for_a_stopped_forward_never_reaches_the_target_of_another_on_its_port()
    {
        await using var face = new ForwardFace();
        using Socket listener = ForwardFace.Listen();
        SshForward open = await face.StartRemoteAsync(SshForwardRequest.Remote(SshForwardAddress.Any(80), Nowhere));
        await face.StartRemoteAsync(SshForwardRequest.Remote(SshForwardAddress.Loopback(80), ForwardFace.TargetOf(listener)));
        Task stopping = open.StopAsync(Token);
        await face.Server.ExpectAsync($"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields("", 80)}");
        face.Server.Send(SshMessage.RequestFailure);
        await stopping;

        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 70, 1000, 100, "", 80, "10.0.0.9", 1);
        await face.Server.ExpectAsync("REFUSE 70 1 'No forward listens there.' ''");
        Assert.False(listener.Poll(0, SelectMode.SelectRead));

        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 71, 1000, 100, "localhost", 80, "127.0.0.1", 1);
        using Socket first = await listener.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 71 0 {ForwardFace.Window}");

        // Some servers name the address on which the program came in, whatever they were asked for.
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 72, 1000, 100, "127.0.0.1", 80, "127.0.0.1", 1);
        using Socket second = await listener.AcceptAsync(Token);
        await face.Server.ExpectAsync($"CONFIRM 72 1 {ForwardFace.Window}");
    }

    // Many a server takes no cancel. The forward has stopped as far as this side can tell, and somebody should know the rest.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_keeps_the_port_is_a_warning_and_no_error(bool answers)
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartRemoteAsync(SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), Nowhere));
        Task stopping = forward.StopAsync(Token);
        await face.Server.ExpectAsync($"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields("localhost", 8080)}");
        if (answers)
        {
            face.Server.Send(SshMessage.RequestFailure);
        }
        else
        {
            face.Clock.Advance(TimeSpan.FromSeconds(9));
            Assert.False(stopping.IsCompleted);
            Assert.Empty(face.LinesOf(LogLevel.Warning));
            face.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        await stopping;

        Assert.Equal(SshForwardState.Stopped, forward.State);
        string warning = Assert.Single(face.LinesOf(LogLevel.Warning));
        Assert.Contains("may still listen on localhost:8080", warning, StringComparison.Ordinal);
        Assert.Contains(answers ? "refuses" : "does not answer", warning, StringComparison.Ordinal);
    }

    // Nobody waits for the port any more when the server says which one it is, and it would stay open for good.
    [Fact(Timeout = Limit)]
    public async Task A_port_that_is_granted_after_the_start_was_cancelled_is_given_back()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Loopback(0), Nowhere));
        using var giveUp = new CancellationTokenSource();
        Task starting = forward.StartAsync(giveUp.Token);
        await face.Server.ExpectAsync($"GLOBAL tcpip-forward True {ForwardFace.Fields("localhost", 0)}");

        await giveUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        face.Grant(45_000);

        await face.Server.ExpectAsync($"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields("localhost", 45_000)}");
        face.Server.Send(SshMessage.ChannelOpen, TcpIp, 71, 1000, 100, "localhost", 45_000, "10.0.0.9", 1);
        await face.Server.ExpectAsync("REFUSE 71 1 'No forward listens there.' ''");
        face.Grant();
        await forward.StopAsync(Token);
        Assert.Empty(face.LinesOf(LogLevel.Warning));
    }

    // The same with a server that answers when nobody waits even for that any more.
    [Fact(Timeout = Limit)]
    public async Task A_port_that_is_granted_long_after_the_stop_is_given_back()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Loopback(0), Nowhere));
        Task starting = forward.StartAsync(Token);
        await face.Server.ReceiveAsync();
        Task stopping = forward.StopAsync(Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        await face.Clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(10));
        await stopping;
        Assert.Contains("does not answer", Assert.Single(face.LinesOf(LogLevel.Warning)), StringComparison.Ordinal);

        face.Grant(45_000);

        await face.Server.ExpectAsync($"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields("localhost", 45_000)}");
    }

    // The connection ends with that, and the forward with the connection.
    [Theory(Timeout = Limit)]
    [InlineData(0)]
    [InlineData(65_536)]
    public async Task A_port_that_is_none_is_a_breach(int port)
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Loopback(0), Nowhere));
        Task starting = forward.StartAsync(Token);
        await face.Server.ReceiveAsync();

        face.Grant(port);

        RemoteProtocolException breach = await face.Server.BreachAsync();
        Assert.False(starting.IsCompleted);
        face.Forwards.Detach(breach);
        face.Forwards.End(breach);
        Assert.Same(breach, await Assert.ThrowsAsync<RemoteProtocolException>(() => starting));
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(breach, forward.Failure);
    }

    private static void RequireUnixSockets() =>
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
}
