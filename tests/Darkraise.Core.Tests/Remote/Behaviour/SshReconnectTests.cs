using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;
using Darkraise.Tests.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Behaviour;

// A connection that is made again when something on the way has cut it.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshReconnectTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The server's side of the lost connection may still have the port of the second forward when the next one asks for it, and
    // then the forward gets another one. So who comes that way goes to where it says that it listens.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task What_was_cut_comes_back_with_its_forwards(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using var relay = new LoopbackRelay(announced.Endpoint);
        using Socket listener = ForwardFace.Listen();
        SshConnectionOptions options = (announced with { Endpoint = relay.Endpoint }).ConnectOptions();
        var policy = new SshReconnectPolicy
        {
            FirstDelay = TimeSpan.FromMilliseconds(100),
            LongestDelay = TimeSpan.FromSeconds(2),
        };
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(options, policy, Token);
        var events = new ReconnectEvents(connection);
        SshForward here = connection.AddForward(
            SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.Tcp("127.0.0.1", 22))
        );
        SshForward there = connection.AddForward(
            SshForwardRequest.Remote(SshForwardAddress.Loopback(0), ForwardFace.TargetOf(listener))
        );
        await here.StartAsync(Token);
        await there.StartAsync(Token);
        SshConnection first = await connection.WaitForConnectionAsync(Token);
        using Socket program = await ExpectForwardsAsync(first, here, there, listener);

        relay.Cut();

        SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
        Assert.True(Assert.IsType<RemoteConnectionException>(waiting.Failure).IsTransient);
        await ForwardFace.ExpectResetAsync(program);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
        SshConnection second = await connection.WaitForConnectionAsync(Token);
        Assert.NotSame(first, second);
        Assert.Equal(announced.User, await second.AskAsync("whoami"));
        await ForwardFace.UntilAsync(() => here.State == SshForwardState.Listening && there.State == SshForwardState.Listening);
        using Socket next = await ExpectForwardsAsync(second, here, there, listener);
    }

    // Both forwards pass something on: the one here the server's own greeting, and the one on the server what a program there
    // says. Returns the program that has read the greeting, still connected.
    private static async Task<Socket> ExpectForwardsAsync(
        SshConnection connection,
        SshForward here,
        SshForward there,
        Socket listener
    )
    {
        await using Stream caller = await connection.OpenTcpAsync(new RemoteEndpoint("127.0.0.1", there.BoundTo!.Port), Token);
        using Socket called = await listener.AcceptAsync(Token);
        await caller.WriteAsync("hello"u8.ToArray(), Token);
        Assert.Equal("hello"u8.ToArray(), await ForwardFace.ReadAsync(called, 5));

        byte[] greeting = Encoding.UTF8.GetBytes($"{connection.Info.ServerIdentification}\r\n");
        Socket program = await ForwardFace.DialAsync(here);
        try
        {
            Assert.Equal(greeting, await ForwardFace.ReadAsync(program, greeting.Length));
            return program;
        }
        catch
        {
            program.Dispose();
            throw;
        }
    }
}
