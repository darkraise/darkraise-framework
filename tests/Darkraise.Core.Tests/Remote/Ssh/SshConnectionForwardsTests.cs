using System.Net;
using System.Net.Sockets;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh;

// What a connection does with its forwards: it lists them, starts none by itself, and lets go of their ports before it says that
// it has ended.
// Some of them need a port again that a forward has just closed, so they run alone, as `ForwardPortTests` says.
[Collection(nameof(ForwardPortTests))]
public sealed class SshConnectionForwardsTests
{
    private const int Limit = 60_000;

    private static readonly SshForwardAddress Database = SshForwardAddress.Tcp("db.internal", 5432);
    private static readonly SshForwardRequest ToDatabase = SshForwardRequest.Local(SshForwardAddress.Loopback(0), Database);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task The_forwards_are_listed_until_they_are_disposed()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Assert.Empty(connection.Forwards);

        SshForward first = connection.AddForward(ToDatabase);
        SshForward second = connection.AddForward(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)));
        SshForward third = connection.AddForward(ToDatabase);

        SshForward[] all = [first, second, third];
        IReadOnlyList<SshForward> listed = connection.Forwards;
        Assert.True(all.SequenceEqual(listed));
        Assert.All(all, static forward => Assert.Equal(SshForwardState.Stopped, forward.State));
        Assert.Same(ToDatabase, first.Request);

        await second.DisposeAsync();
        all = [first, third];
        Assert.True(all.SequenceEqual(connection.Forwards));

        // The list is that of its moment.
        Assert.Equal(3, listed.Count);
    }

    [Fact(Timeout = Limit)]
    public async Task A_forward_leads_through_the_connection_that_it_was_added_to()
    {
        var led = new TaskCompletionSource<RemoteEndpoint?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    led.SetResult(session.Target);
                    byte[] request = new byte[4];
                    await session.Input.ReadExactlyAsync(request, Token);
                    Array.Reverse(request);
                    await session.Output.WriteAsync(request, Token);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshForward forward = connection.AddForward(ToDatabase);
        await forward.StartAsync(Token);

        using TcpClient client = await DialAsync(forward);
        NetworkStream stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 1, 2, 3, 4 }, Token);
        byte[] answer = new byte[4];
        await stream.ReadExactlyAsync(answer, Token);

        byte[] expected = [4, 3, 2, 1];
        Assert.Equal(expected, answer);
        Assert.Equal(new RemoteEndpoint("db.internal", 5432), await led.Task);
    }

    // The scripted server chooses the port 40,000 where it is asked for any.
    [Fact(Timeout = Limit)]
    public async Task A_forward_on_the_server_asks_the_server_of_the_connection()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshForward forward = connection.AddForward(
            SshForwardRequest.Remote(SshForwardAddress.Loopback(0), SshForwardAddress.Loopback(9))
        );

        await forward.StartAsync(Token);

        Assert.Equal(SshForwardAddress.Loopback(40_000), forward.BoundTo);
    }

    [Fact(Timeout = Limit)]
    public async Task The_next_connection_has_the_port_as_soon_as_the_first_is_disposed()
    {
        await using var peer = new SshServerPeer();
        await using var nextPeer = new SshServerPeer();
        SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshConnection next = await SshFace.ConnectAsync(nextPeer);
        SshForward forward = connection.AddForward(ToDatabase);
        await forward.StartAsync(Token);
        int port = forward.BoundTo!.Port;
        Assert.False(connection.HasEnded);

        await connection.DisposeAsync();

        Assert.True(connection.HasEnded);
        Assert.True(connection.Closed.IsCompletedSuccessfully);
        SshForward again = next.AddForward(SshForwardRequest.Local(SshForwardAddress.Loopback(port), Database));
        await again.StartAsync(Token);
        Assert.Equal(SshForwardAddress.Loopback(port), again.BoundTo);

        // The first forward has ended with its connection, and stays on its list.
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(forward, Assert.Single(connection.Forwards));
        RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() => forward.StartAsync(Token));
        Assert.False(error.IsTransient);
        Assert.Equal(connection.Endpoint, error.Endpoint);
    }

    // Whoever waits for the end may use the ports.
    [Fact(Timeout = Limit)]
    public async Task A_connection_that_is_lost_has_ended_when_its_forwards_have()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshForward forward = connection.AddForward(ToDatabase);
        SshForward idle = connection.AddForward(ToDatabase);
        await forward.StartAsync(Token);
        int port = forward.BoundTo!.Port;

        peer.Cut();
        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connection.Closed.WaitAsync(Token)
        );

        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(cause, forward.Failure);
        Assert.Null(forward.BoundTo);
        Assert.Equal(SshForwardState.Stopped, idle.State);
        using (var listener = new TcpListener(IPAddress.Loopback, port))
        {
            listener.Start();
        }

        // Nothing will ever be attached again, so a start does not wait for it.
        Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => forward.StartAsync(Token)));
        Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => idle.StartAsync(Token)));
    }

    [Fact(Timeout = Limit)]
    public async Task Nothing_is_added_to_a_connection_that_is_disposed()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Assert.Throws<ArgumentNullException>(() => connection.AddForward(null!));

        await connection.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => connection.AddForward(ToDatabase));
        Assert.Empty(connection.Forwards);
    }

    // Eight that dispose of it wait for the one end.
    [Fact(Timeout = Limit)]
    public async Task Every_call_that_disposes_of_the_connection_waits_for_its_forwards()
    {
        await using var peer = new SshServerPeer();
        SshConnection connection = await SshFace.ConnectAsync(peer);
        SshForward forward = connection.AddForward(ToDatabase);
        await forward.StartAsync(Token);

        SshForwardState[] states = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ =>
                    Task.Run(
                        async () =>
                        {
                            await connection.DisposeAsync();
                            return forward.State;
                        },
                        Token
                    )
                )
        );

        Assert.All(states, static state => Assert.Equal(SshForwardState.Failed, state));
    }

    // The set of a connection that is made again: this one uses it and is not the one that ends it.
    [Fact(Timeout = Limit)]
    public async Task Forwards_that_were_given_to_a_connection_outlive_it()
    {
        var forwards = new ForwardSet(logger: null, TimeProvider.System, static _ => TimeSpan.FromMilliseconds(1));
        SshForward forward = forwards.Add(ToDatabase);
        await using var peer = new SshServerPeer();
        SshConnection connection = await SshConnection.ConnectAsync(SshFace.OptionsFor(peer.Route), forwards, Token);
        Assert.Same(forward, Assert.Single(connection.Forwards));
        SshForward added = connection.AddForward(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)));
        await forward.StartAsync(Token);
        await connection.DisposeAsync();
        Assert.Equal(SshForwardState.Failed, forward.State);

        await using var nextPeer = new SshServerPeer();
        await using SshConnection next = await SshConnection.ConnectAsync(SshFace.OptionsFor(nextPeer.Route), forwards, Token);
        SshForward[] all = [forward, added];
        Assert.True(all.SequenceEqual(next.Forwards));

        // It was started and starts again by itself. This joins that start.
        await forward.StartAsync(Token);
        Assert.NotNull(forward.BoundTo);
        Assert.Equal(SshForwardState.Stopped, added.State);

        // The first connection has no more to say about it.
        await connection.DisposeAsync();
        Assert.Equal(SshForwardState.Listening, forward.State);
        await forward.DisposeAsync();
        await added.DisposeAsync();
    }

    [Fact(Timeout = Limit)]
    public async Task A_login_that_fails_leaves_the_given_forwards_alone()
    {
        var forwards = new ForwardSet(logger: null, TimeProvider.System, static _ => TimeSpan.FromMilliseconds(1));
        SshForward forward = forwards.Add(ToDatabase);
        await using (var refusing = new SshServerPeer())
        {
            SshConnectionOptions options = SshFace.OptionsFor(refusing.Route);
            options.Authentication = [new SshPasswordAuthentication(SshFace.WrongPassword)];
            await Assert.ThrowsAsync<SshAuthenticationException>(() => SshConnection.ConnectAsync(options, forwards, Token));
        }

        Assert.Equal(SshForwardState.Stopped, forward.State);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshConnection.ConnectAsync(SshFace.OptionsFor(peer.Route), forwards, Token);
        await forward.StartAsync(Token);
        Assert.Equal(SshForwardState.Listening, forward.State);
        await forward.DisposeAsync();
    }

    private static async Task<TcpClient> DialAsync(SshForward forward)
    {
        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, forward.BoundTo!.Port, Token);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
