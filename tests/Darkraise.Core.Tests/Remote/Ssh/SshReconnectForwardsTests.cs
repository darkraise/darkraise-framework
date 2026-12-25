using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh;

// The forwards of a connection that is made again. They outlive the connections under them: what was started listens again on the
// next one, and what cannot is tried again as long as there is a connection.
// Some of them need a port again that a forward has just closed, so they run alone, as `ForwardPortTests` says.
[Collection(nameof(ForwardPortTests))]
public sealed class SshReconnectForwardsTests
{
    private const int Limit = 60_000;
    private const string ListenOnPort = "tcpip-forward";
    private const string ListenOnSocket = "streamlocal-forward@openssh.com";

    // How far the clock goes at once where nobody says what to wait for.
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(500);

    // Nobody connects through the forwards that lead here.
    private static readonly SshForwardAddress Nowhere = SshForwardAddress.Tcp("127.0.0.1", 9);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task What_was_started_listens_again_on_the_next_connection()
    {
        var clock = new ManualClock();
        var servers = new ListeningServers(clock, static asked => asked.Port == 0 ? 41_000 + asked.Number : asked.Port);
        await using var host = new ReconnectHost(servers.Next);
        await using SshReconnectingConnection connection = await ConnectAsync(host, clock);
        var events = new ReconnectEvents(connection);
        SshForward forward = connection.AddForward(SshForwardRequest.Remote(SshForwardAddress.Loopback(0), Nowhere));
        SshForward stopped = connection.AddForward(SshForwardRequest.Remote(SshForwardAddress.Loopback(0), Nowhere));
        SshForward idle = connection.AddForward(SshForwardRequest.Local(SshForwardAddress.Loopback(0), Nowhere));
        var states = new ForwardStates(forward);
        await forward.StartAsync(Token);
        await stopped.StartAsync(Token);
        await stopped.StopAsync(Token);
        Assert.Equal(SshForwardAddress.Loopback(41_001), forward.BoundTo);
        await states.UntilAsync(SshForwardState.Listening);

        // By the time the wait begins the forward is through with the lost connection.
        SshReconnectEventArgs waiting = await host.LoseAsync(events);
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(waiting.Failure, forward.Failure);
        Assert.Null(forward.BoundTo);
        await states.UntilAsync(SshForwardState.Failed);

        clock.Advance(waiting.Delay);
        SshForwardStateEventArgs again = await states.UntilAsync(SshForwardState.Listening);
        Assert.Equal(SshForwardAddress.Loopback(41_001), again.BoundTo);
        Assert.Equal(SshForwardState.Listening, forward.State);
        Assert.Null(forward.Failure);

        // The one that was stopped and the one that never started are there, and nobody has started them.
        SshConnection current = await connection.WaitForConnectionAsync(Token);
        await host.Server.CatchUpAsync();
        Asked only = Assert.Single(servers.AskedOf(2));
        Assert.Equal("localhost", only.Address);
        Assert.Equal(41_001, only.Port);
        Assert.Equal(SshForwardState.Stopped, stopped.State);
        Assert.Equal(SshForwardState.Stopped, idle.State);
        SshForward[] all = [forward, stopped, idle];
        Assert.True(all.SequenceEqual(connection.Forwards));
        Assert.True(all.SequenceEqual(current.Forwards));

        await stopped.DisposeAsync();
        all = [forward, idle];
        Assert.True(all.SequenceEqual(connection.Forwards));
        Assert.True(all.SequenceEqual(current.Forwards));
    }

    // Whoever has asked for any port has told others which one it became. So that one is asked for first, and it is the last one
    // that counts.
    [Fact(Timeout = Limit)]
    public async Task A_port_that_was_chosen_is_asked_for_first_and_then_another()
    {
        var clock = new ManualClock();
        var servers = new ListeningServers(
            clock,
            static asked =>
                asked switch
                {
                    { Server: 2, Port: 0 } => 42_000,
                    { Server: 2 } => null,
                    { Port: 0 } => 41_000,
                    _ => asked.Port,
                }
        );
        await using var host = new ReconnectHost(servers.Next);
        await using SshReconnectingConnection connection = await ConnectAsync(host, clock);
        var events = new ReconnectEvents(connection);
        SshForward forward = connection.AddForward(SshForwardRequest.Remote(SshForwardAddress.Any(0), Nowhere));
        var states = new ForwardStates(forward);
        await forward.StartAsync(Token);
        await states.UntilAsync(SshForwardState.Listening);

        await host.ComeBackAsync(connection, events, clock);
        Task<SshForwardStateEventArgs> listening = states.UntilAsync(SshForwardState.Listening);
        await clock.AdvanceUntilAsync(listening, Step);
        Assert.Equal(SshForwardAddress.Any(42_000), (await listening).BoundTo);
        Assert.Equal(41_000, servers.AskedOf(2)[0].Port);

        await host.ComeBackAsync(connection, events, clock);
        listening = states.UntilAsync(SshForwardState.Listening);
        await clock.AdvanceUntilAsync(listening, Step);
        Assert.Equal(SshForwardAddress.Any(42_000), (await listening).BoundTo);
        Assert.Equal(42_000, servers.AskedOf(3)[0].Port);
    }

    // The server has not noticed yet that the old connection is gone, and refuses the port that this one still holds. The user is
    // told once, not at each try.
    [Fact(Timeout = Limit)]
    public async Task A_forward_that_fails_after_a_reconnect_is_tried_again()
    {
        var clock = new ManualClock();
        var servers = new ListeningServers(clock, static asked => asked is { Server: 2, Number: < 3 } ? null : asked.Port);
        await using var host = new ReconnectHost(servers.Next);
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            host.OptionsOn(clock),
            new SshReconnectPolicy { FirstDelay = TimeSpan.FromSeconds(4) },
            Token
        );
        var events = new ReconnectEvents(connection);
        SshForward forward = connection.AddForward(SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), Nowhere));
        var states = new ForwardStates(forward);
        var refusals = new ForwardRefusals(forward);
        await forward.StartAsync(Token);
        await states.UntilAsync(SshForwardState.Listening);

        await host.ComeBackAsync(connection, events, clock);
        SshForwardFailedEventArgs refused = await refusals.NextAsync();
        Assert.Null(refused.Connection);
        Assert.Equal(SshForwardError.RefusedByServer, Assert.IsType<SshForwardException>(refused.Failure).Reason);

        // It counts as failed until it listens, so that nobody shows a forward as good that comes and goes.
        Task<SshForwardStateEventArgs> listening = states.UntilAsync(SshForwardState.Listening);
        while (!listening.IsCompleted)
        {
            SshForwardState state = forward.State;
            Assert.True(state == SshForwardState.Failed || servers.AskedOf(2).Length == 3, $"{state} after a try that failed.");
            clock.Advance(Step);
            await host.Server.CatchUpAsync();
        }

        Assert.Equal(SshForwardAddress.Loopback(8080), (await listening).BoundTo);
        Assert.Null(forward.Failure);

        // The waits are the policy's: at least half of 4 s, and at least half of 8 s.
        Asked[] tries = servers.AskedOf(2);
        Assert.Equal(3, tries.Length);
        Assert.All(tries, static asked => Assert.Equal(8080, asked.Port));
        Assert.True(tries[1].At - tries[0].At >= TimeSpan.FromSeconds(2), $"{tries[1].At - tries[0].At}");
        Assert.True(tries[2].At - tries[1].At >= TimeSpan.FromSeconds(4), $"{tries[2].At - tries[1].At}");
        Assert.Equal(0, refusals.Waiting);
        Assert.Equal(2, host.Connects);
    }

    // The file of a socket stays where it is until somebody deletes it, so another try would only be refused again. And whoever
    // stops a forward between two tries wants no third one.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_socket_is_asked_for_once_and_a_stopped_forward_no_more(bool isSocket)
    {
        var clock = new ManualClock();
        var servers = new ListeningServers(clock, static asked => asked.Server == 1 ? asked.Port : null);
        await using var host = new ReconnectHost(servers.Next);
        await using SshReconnectingConnection connection = await ConnectAsync(host, clock);
        var events = new ReconnectEvents(connection);
        SshForwardAddress listen = isSocket ? SshForwardAddress.UnixSocket("/run/app.sock") : SshForwardAddress.Loopback(8080);
        SshForward forward = connection.AddForward(SshForwardRequest.Remote(listen, Nowhere));
        var refusals = new ForwardRefusals(forward);
        await forward.StartAsync(Token);
        Assert.Equal(listen, forward.BoundTo);

        await host.ComeBackAsync(connection, events, clock);
        await refusals.NextAsync();
        if (!isSocket)
        {
            await forward.StopAsync(Token);
        }

        Assert.Equal(isSocket ? SshForwardState.Failed : SshForwardState.Stopped, forward.State);
        for (int i = 0; i < 10; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(1));
            await host.Server.CatchUpAsync();
        }

        Asked only = Assert.Single(servers.AskedOf(2));
        Assert.Equal(isSocket ? ListenOnSocket : ListenOnPort, only.Name);
        Assert.Equal(isSocket ? "/run/app.sock" : "localhost", only.Address);
        Assert.Equal(isSocket ? SshForwardState.Failed : SshForwardState.Stopped, forward.State);
    }

    // A start is not lost with the connection it was sent on, nor is one that came while there was none.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_start_without_a_connection_waits_for_the_next(bool isCutOff)
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost(static number => new SshServerPeerOptions
        {
            // The first server never says what has become of the request.
            Outgoing = payload => number == 1 && payload.Span[0] == SshMessage.RequestSuccess ? [] : [payload],
        });
        await using SshReconnectingConnection connection = await ConnectAsync(host, clock);
        var events = new ReconnectEvents(connection);
        SshForward forward = connection.AddForward(SshForwardRequest.Remote(SshForwardAddress.Loopback(0), Nowhere));
        Task starting;
        SshReconnectEventArgs waiting;
        if (isCutOff)
        {
            starting = forward.StartAsync(Token);
            await host.Server.ReceivedAsync(SshMessage.GlobalRequest, Token);
            waiting = await host.LoseAsync(events);
        }
        else
        {
            waiting = await host.LoseAsync(events);
            starting = forward.StartAsync(Token);
        }

        Assert.False(starting.IsCompleted);
        clock.Advance(waiting.Delay);
        await starting.WaitAsync(Token);
        Assert.Equal(SshForwardState.Listening, forward.State);
        Assert.Equal(SshForwardAddress.Loopback(40_000), forward.BoundTo);
        Assert.Equal(2, host.Connects);
    }

    // There will be no next connection, and whoever waits for one hears why.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_start_that_waits_hears_of_the_end(bool isFailure)
    {
        var clock = new ManualClock();
        var away = new RemoteConnectionException("The host is away.", isTransient: true);
        await using var host = new ReconnectHost
        {
            Arriving = (number, _) => number == 1 ? Task.CompletedTask : Task.FromException(away),
        };
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            host.OptionsOn(clock),
            new SshReconnectPolicy { MaxAttempts = 1 },
            Token
        );
        var events = new ReconnectEvents(connection);
        SshForward forward = connection.AddForward(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)));
        SshReconnectEventArgs waiting = await host.LoseAsync(events);
        Task starting = forward.StartAsync(Token);
        if (isFailure)
        {
            clock.Advance(waiting.Delay);
        }
        else
        {
            await connection.DisposeAsync();
        }

        Exception? heard = await Record.ExceptionAsync(() => starting.WaitAsync(Token));
        Assert.Equal(isFailure ? typeof(RemoteConnectionException) : typeof(ObjectDisposedException), heard?.GetType());
        Assert.True(!isFailure || ReferenceEquals(away, heard));
        Exception? later = await Record.ExceptionAsync(() => forward.StartAsync(Token));
        Assert.Equal(heard?.GetType(), later?.GetType());
    }

    // The programs on this machine keep the port they know, and the counts go on.
    [Fact(Timeout = Limit)]
    public async Task A_program_here_finds_the_port_again()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        await using SshReconnectingConnection connection = await ConnectAsync(host, clock);
        var events = new ReconnectEvents(connection);
        SshForward forward = connection.AddForward(
            SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.Tcp("echo.internal", 7))
        );
        var states = new ForwardStates(forward);
        await forward.StartAsync(Token);
        int port = Assert.IsType<SshForwardAddress>(forward.BoundTo).Port;
        await states.UntilAsync(SshForwardState.Listening);
        Assert.Equal("one", await EchoAsync(port, "one"));

        await host.ComeBackAsync(connection, events, clock);
        Task<SshForwardStateEventArgs> listening = states.UntilAsync(SshForwardState.Listening);
        await clock.AdvanceUntilAsync(listening, Step);
        Assert.Equal(SshForwardAddress.Loopback(port), (await listening).BoundTo);
        Assert.Equal("three", await EchoAsync(port, "three"));

        // The stop waits for what is still under way on its connections.
        await forward.StopAsync(Token);
        Assert.Equal(8, forward.BytesSent);
        Assert.Equal(8, forward.BytesReceived);
    }

    // Another program that wants the port has it as soon as the call returns.
    [Fact(Timeout = Limit)]
    public async Task Disposing_it_frees_the_ports_of_its_forwards()
    {
        await using var host = new ReconnectHost();
        SshReconnectingConnection connection = await ConnectAsync(host, new ManualClock());
        SshForward forward = connection.AddForward(SshForwardRequest.Local(SshForwardAddress.Loopback(0), Nowhere));
        await forward.StartAsync(Token);
        int port = Assert.IsType<SshForwardAddress>(forward.BoundTo).Port;

        await connection.DisposeAsync();

        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        Assert.Equal(SshForwardState.Failed, forward.State);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => forward.StartAsync(Token));
    }

    private static Task<SshReconnectingConnection> ConnectAsync(ReconnectHost host, ManualClock clock) =>
        SshReconnectingConnection.ConnectAsync(host.OptionsOn(clock), cancellationToken: Token);

    // Says the text to whatever listens on a port of this machine, and returns all that it answers.
    private static async Task<string> EchoAsync(int port, string text)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, port, Token);
        NetworkStream stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(text), Token);
        client.Client.Shutdown(SocketShutdown.Send);
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return await reader.ReadToEndAsync(Token);
    }

    // A request to listen: which server had it and which one of that server's it was, both from 1; what it asked for, with the
    // path of a socket for the address and the port 0; and when it came.
    private sealed record Asked(int Server, int Number, string Name, string Address, int Port, TimeSpan At);

    // The servers that a connection meets one after the other. The answer to a request to listen is the port, or null for a
    // refusal. They grant whatever else they are asked, such as to listen no more.
    private sealed class ListeningServers(ManualClock clock, Func<Asked, int?> answer)
    {
        private readonly ConcurrentQueue<Asked> _asked = new();

        public SshServerPeerOptions Next(int server) => new() { GlobalRequest = (name, body) => Answer(server, name, body.Span) };

        public Asked[] AskedOf(int server) => [.. _asked.Where(asked => asked.Server == server)];

        private ReadOnlyMemory<byte>? Answer(int server, string name, ReadOnlySpan<byte> body)
        {
            if (name is not (ListenOnPort or ListenOnSocket))
            {
                return ReadOnlyMemory<byte>.Empty;
            }

            var reader = new WireReader(body, "the client's request");
            string address = reader.ReadText();
            int port = name == ListenOnPort ? (int)reader.ReadUInt32() : 0;
            reader.ExpectEnd();
            var asked = new Asked(server, AskedOf(server).Length + 1, name, address, port, clock.Elapsed);
            _asked.Enqueue(asked);
            if (answer(asked) is not { } granted)
            {
                return null;
            }

            // Only who asked for any port is told which one it is.
            if (name != ListenOnPort || port != 0)
            {
                return ReadOnlyMemory<byte>.Empty;
            }

            byte[] reply = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(reply, (uint)granted);
            return reply;
        }
    }

    // Hears the states of a forward and hands them out in order.
    private sealed class ForwardStates
    {
        private readonly Channel<SshForwardStateEventArgs> _changes = Channel.CreateUnbounded<SshForwardStateEventArgs>();

        public ForwardStates(SshForward forward) => forward.StateChanged += (_, change) => _changes.Writer.TryWrite(change);

        // The next change to this state, over those to others.
        public async Task<SshForwardStateEventArgs> UntilAsync(SshForwardState state)
        {
            SshForwardStateEventArgs change;
            do
            {
                change = await _changes.Reader.ReadAsync(Token);
            } while (change.State != state);

            return change;
        }
    }

    // Hears of the listeners that a forward did not get. The loss of a connection is not among them.
    private sealed class ForwardRefusals
    {
        private readonly Channel<SshForwardFailedEventArgs> _failures = Channel.CreateUnbounded<SshForwardFailedEventArgs>();

        public ForwardRefusals(SshForward forward) =>
            forward.Failed += (_, failed) =>
            {
                if (failed.Failure is SshForwardException)
                {
                    _failures.Writer.TryWrite(failed);
                }
            };

        public int Waiting => _failures.Reader.Count;

        public Task<SshForwardFailedEventArgs> NextAsync() => _failures.Reader.ReadAsync(Token).AsTask();
    }
}
