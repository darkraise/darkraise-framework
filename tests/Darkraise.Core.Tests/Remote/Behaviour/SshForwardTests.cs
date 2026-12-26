using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Behaviour;

// Ports that listen here and on the server. What a forward leads to on the server is the server's own port, so that nothing else
// has to run there.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshForwardTests
{
    private const int ServerPort = 22;

    // Nobody listens there on any of the hosts.
    private const int ClosedPort = 1;

    // Codes of a SOCKS5 reply (RFC 1928 section 6): the connection is open, and the host cannot be reached.
    private const int Open = 0;
    private const int Unreachable = 4;

    private const int Length = 1024 * 1024;

    // The targets of a SOCKS5 request: the type of the address, and the address.
    private static readonly byte[] ByAddress = [1, 127, 0, 0, 1];
    private static readonly byte[] ByName = [3, 9, .. "localhost"u8];

    private static readonly SshForwardAddress AnyPort = SshForwardAddress.Loopback(0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The server connects to its target by itself, and looks a name up as it knows it.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_program_here_reaches_what_the_server_reaches(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        string[] hosts = ["127.0.0.1", "localhost"];
        foreach (string host in hosts)
        {
            SshForward forward = connection.AddForward(SshForwardRequest.Local(AnyPort, SshForwardAddress.Tcp(host, ServerPort)));
            await forward.StartAsync(Token);

            using Socket program = await ForwardFace.DialAsync(forward);
            await ExpectServerAsync(program, connection);
        }
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_program_that_speaks_SOCKS_names_its_target_itself(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        SshForward forward = connection.AddForward(SshForwardRequest.Dynamic(AnyPort));
        await forward.StartAsync(Token);
        byte[][] targets = [ByAddress, ByName];
        foreach (byte[] target in targets)
        {
            using Socket program = await ForwardFace.DialAsync(forward);
            Assert.Equal(Open, await AskForAsync(program, target, ServerPort));
            await ExpectServerAsync(program, connection);
        }
    }

    // A program that speaks no SOCKS can be told only by a reset.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_port_that_nobody_listens_on_is_reported_and_the_forward_goes_on(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        SshForwardAddress closed = SshForwardAddress.Tcp("127.0.0.1", ClosedPort);
        SshForward plain = connection.AddForward(SshForwardRequest.Local(AnyPort, closed));
        var plainEvents = new ForwardEvents(plain);
        await plain.StartAsync(Token);
        await plainEvents.ExpectAsync("Starting", $"Listening {plain.BoundTo}");
        SshForward socks = connection.AddForward(SshForwardRequest.Dynamic(AnyPort));
        var socksEvents = new ForwardEvents(socks);
        await socks.StartAsync(Token);
        await socksEvents.ExpectAsync("Starting", $"Listening {socks.BoundTo}");

        using Socket first = await ForwardFace.DialAsync(plain);
        await ForwardFace.ExpectResetAsync(first);
        ExpectRefusal(await plainEvents.FailureAsync(), closed);
        using Socket second = await ForwardFace.DialAsync(plain);
        await ForwardFace.ExpectResetAsync(second);
        ExpectRefusal(await plainEvents.FailureAsync(), closed);

        using Socket third = await ForwardFace.DialAsync(socks);
        Assert.Equal(Unreachable, await AskForAsync(third, ByAddress, ClosedPort));
        ExpectRefusal(await socksEvents.FailureAsync(), closed);
        using Socket fourth = await ForwardFace.DialAsync(socks);
        Assert.Equal(Open, await AskForAsync(fourth, ByAddress, ServerPort));
        await ExpectServerAsync(fourth, connection);

        Assert.Equal(SshForwardState.Listening, plain.State);
        Assert.Equal(SshForwardState.Listening, socks.State);
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_port_of_the_server_leads_here(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        using Socket listener = ForwardFace.Listen();
        SshForward forward = connection.AddForward(SshForwardRequest.Remote(AnyPort, ForwardFace.TargetOf(listener)));
        await forward.StartAsync(Token);
        int port = forward.BoundTo!.Port;
        Assert.NotEqual(0, port);

        await ExpectBothWaysAsync(connection, SshForwardAddress.Tcp("127.0.0.1", port), listener);
    }

    // A server that has stopped listening may leave the file, and Dropbear does not even stop before the connection ends. The
    // file belongs to the user in either case.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_socket_of_the_server_leads_here(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        string path = $"/tmp/darkraise-{Guid.NewGuid():N}";
        SshForwardAddress socket = SshForwardAddress.UnixSocket(path);
        using Socket listener = ForwardFace.Listen();
        SshForward forward = connection.AddForward(SshForwardRequest.Remote(socket, ForwardFace.TargetOf(listener)));
        await forward.StartAsync(Token);
        Assert.Equal(socket, forward.BoundTo);

        await ExpectBothWaysAsync(connection, socket, listener);

        await forward.StopAsync(Token);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        await connection.AskAsync($"rm -f {path}");
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_forward_that_was_stopped_leaves_its_port(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        using Socket listener = ForwardFace.Listen();
        SshForward here = connection.AddForward(SshForwardRequest.Local(AnyPort, SshForwardAddress.Tcp("127.0.0.1", ServerPort)));
        await here.StartAsync(Token);
        SshForward there = connection.AddForward(SshForwardRequest.Remote(AnyPort, ForwardFace.TargetOf(listener)));
        await there.StartAsync(Token);
        int portHere = here.BoundTo!.Port;
        int portThere = there.BoundTo!.Port;

        await here.StopAsync(Token);
        await there.StopAsync(Token);

        using Socket next = ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, portHere));
        SshForward again = connection.AddForward(
            SshForwardRequest.Remote(SshForwardAddress.Loopback(portThere), ForwardFace.TargetOf(listener))
        );
        await again.StartAsync(Token);
        Assert.Equal(portThere, again.BoundTo!.Port);
    }

    // The server introduces itself to whoever connects, as it has done here.
    private static async Task ExpectServerAsync(Socket program, SshConnection connection)
    {
        byte[] line = Encoding.UTF8.GetBytes($"{connection.Info.ServerIdentification}\r\n");
        Assert.Equal(line, await ForwardFace.ReadAsync(program, line.Length));
    }

    private static void ExpectRefusal(SshForwardConnectionFailedEventArgs failed, SshForwardAddress target)
    {
        Assert.Equal(target, failed.Connection.Target);
        Assert.Equal(SshChannelOpenFailure.ConnectFailed, Assert.IsType<SshChannelException>(failed.Failure).Reason);
    }

    // The program's side of a SOCKS5 connection without a login, up to the code of the reply.
    private static async Task<int> AskForAsync(Socket program, byte[] target, int port)
    {
        await ForwardFace.SayAsync(program, [5, 1, 0]);
        Assert.Equal(new byte[] { 5, 0 }, await ForwardFace.ReadAsync(program, 2));
        await ForwardFace.SayAsync(program, [5, 1, 0, .. target, (byte)(port >> 8), (byte)port]);
        byte[] reply = await ForwardFace.ReadAsync(program, 10);
        Assert.Equal(5, reply[0]);
        return reply[1];
    }

    // A program connects to an address of the server through a forward here, so every byte crosses the connection twice. The
    // listener's side answers only once it has heard the end of the other one, which therefore has to pass by itself.
    private static async Task ExpectBothWaysAsync(SshConnection connection, SshForwardAddress address, Socket listener)
    {
        SshForward way = connection.AddForward(SshForwardRequest.Local(AnyPort, address));
        await way.StartAsync(Token);
        using Socket program = await ForwardFace.DialAsync(way);
        using Socket target = await listener.AcceptAsync(Token);

        await ExpectOneWayAsync(program, target, seed: 1);
        await ExpectOneWayAsync(target, program, seed: 2);
    }

    private static async Task ExpectOneWayAsync(Socket from, Socket to, int seed)
    {
        byte[] sent = new byte[Length];
        new Random(seed).NextBytes(sent);
        Task sending = SendAsync();
        byte[] received = await ForwardFace.ReadToEndAsync(to);
        await sending;
        Assert.True(received.AsSpan().SequenceEqual(sent), $"{received.Length} bytes came of {sent.Length}, or others.");

        async Task SendAsync()
        {
            await ForwardFace.SayAsync(from, sent);
            from.Shutdown(SocketShutdown.Send);
        }
    }
}
