using System.Net;
using System.Net.Sockets;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What needs a port again once a forward or the test has closed it. No other test runs meanwhile: the system could give one of
// them the port, and on Linux a program that one of them starts holds a copy of every open socket for a moment, which keeps the
// port taken although its socket is closed.
[CollectionDefinition(nameof(ForwardPortTests), DisableParallelization = true)]
[Collection(nameof(ForwardPortTests))]
public sealed class ForwardPortTests
{
    private const int Limit = ForwardFace.Limit;
    private const string Host = "db.internal";
    private const int Port = 5432;

    private static readonly SshForwardAddress Nowhere = SshForwardAddress.Loopback(9);
    private static readonly SshForwardRequest Here = SshForwardRequest.Local(SshForwardAddress.Loopback(0), Nowhere);

    private static readonly SshForwardAddress Database = SshForwardAddress.Tcp(Host, Port);
    private static readonly SshForwardRequest ToDatabase = SshForwardRequest.Local(SshForwardAddress.Loopback(0), Database);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Whoever hears of the loss may listen there himself, and no program is left hanging. It is the forward's end and not that of
    // the programs, so it is told once, however many of them there were.
    [Fact(Timeout = ForwardFace.Limit)]
    public async Task A_port_is_free_as_soon_as_the_connection_is_lost()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Here);
        int port = forward.BoundTo!.Port;
        using Socket passedOn = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(passedOn, "localhost", 9));
        using Socket waiting = await ForwardFace.DialAsync(forward);
        await face.Server.ReceiveAsync();

        RemoteConnectionException cause = face.Lose();

        using (ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port))) { }
        await ForwardFace.ExpectResetAsync(passedOn);
        await ForwardFace.ExpectResetAsync(waiting);
        Assert.Same(cause, await events.EndAsync());
        await ForwardFace.UntilAsync(() => forward.RunsForTests.Count == 0);
        Assert.Empty(forward.Connections);
        Assert.True(events.IsEmpty);
    }

    [Fact(Timeout = Limit)]
    public async Task A_lost_connection_fails_what_was_started_and_the_next_one_brings_it_back()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Here);
        SshForward idle = face.Forwards.Add(Here);
        SshForward stopped = await face.StartAsync(Here);
        await stopped.StopAsync(Token);
        SshForwardAddress boundTo = forward.BoundTo!;

        RemoteConnectionException cause = face.Lose();

        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(cause, forward.Failure);
        Assert.Null(forward.BoundTo);
        Assert.Equal(SshForwardState.Stopped, idle.State);
        Assert.Equal(SshForwardState.Stopped, stopped.State);
        Assert.Same(cause, await events.EndAsync());
        Assert.Single(face.LinesOf(LogLevel.Warning));

        // It is no start of anybody's, so the state goes from the one to the other. The port is the one it had.
        await face.ComeBackAsync();
        await events.ExpectAsync($"Listening {boundTo}");
        Assert.Equal(boundTo, forward.BoundTo);
        Assert.Null(forward.Failure);
        using Socket program = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(program, "localhost", 9));
        Assert.Equal(SshForwardState.Stopped, idle.State);
        Assert.Equal(SshForwardState.Stopped, stopped.State);
        Assert.True(events.IsEmpty);
    }

    // It fails once more if somebody has taken the port meanwhile, and then it takes another.
    [Fact(Timeout = Limit)]
    public async Task A_port_that_somebody_else_has_by_now_is_replaced_if_the_system_chose_it()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Here);
        int port = forward.BoundTo!.Port;
        face.Lose();
        await events.EndAsync();
        using Socket thief = ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port));

        await face.ComeBackAsync();

        Assert.StartsWith("Listening localhost:", await events.NextAsync(), StringComparison.Ordinal);
        Assert.NotEqual(port, forward.BoundTo!.Port);
    }

    // What the loop of a listener reports when its socket is of no use any more, long after the start. Nobody waits for it, so an
    // event says it, and the forward can be started again.
    [Fact(Timeout = Limit)]
    public async Task A_listener_that_breaks_later_fails_the_forward()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(ToDatabase);
        int port = forward.BoundTo!.Port;
        using Socket program = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));
        ForwardRun run = Assert.Single(forward.RunsForTests);
        var broken = new SshForwardException("The listener is broken.", SshForwardError.CannotListen, isTransient: false);

        forward.OnFailed(run, broken);

        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(broken, forward.Failure);
        Assert.Null(forward.BoundTo);
        Assert.Same(broken, await events.EndAsync());
        await ForwardFace.ExpectResetAsync(program);
        await face.Server.ExpectAsync("CLOSE 1000");
        using (ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port))) { }

        // The other loop of the same run may report it too, by then for nobody.
        await forward.StartAsync(Token);
        forward.OnFailed(run, broken);
        Assert.Equal(SshForwardState.Listening, forward.State);
        await events.ExpectAsync("Starting", $"Listening {forward.BoundTo}");
        Assert.True(events.IsEmpty);
    }

    [Fact(Timeout = Limit)]
    public async Task A_disposed_forward_is_off_the_list_and_starts_no_more()
    {
        await using var face = new ForwardFace();
        SshForward first = await face.StartAsync(Here);
        SshForward second = face.Forwards.Add(Here);
        int port = first.BoundTo!.Port;
        SshForward[] both = [first, second];
        Assert.True(both.SequenceEqual(face.Forwards.Snapshot()));

        await first.DisposeAsync();

        Assert.Equal(SshForwardState.Stopped, first.State);
        Assert.Same(second, Assert.Single(face.Forwards.Snapshot()));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => first.StartAsync(Token));
        await first.StopAsync(Token);
        await first.DisposeAsync();
        using Socket next = ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port));
    }

    // Whatever the order in which they come, what was disposed last has stopped, and its port is free.
    [Fact(Timeout = Limit)]
    public async Task Any_number_of_threads_may_start_and_stop_it()
    {
        await using var face = new ForwardFace();
        int port = ForwardFace.ChoosePort();
        SshForward forward = face.Forwards.Add(SshForwardRequest.Local(SshForwardAddress.Tcp("127.0.0.1", port), Nowhere));
        var events = new ForwardEvents(forward);

        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(number =>
                    Task.Run(
                        async () =>
                        {
                            for (int i = 0; i < 20; i++)
                            {
                                if ((number + i) % 2 == 0)
                                {
                                    // Another thread may stop it at any time.
                                    Exception? end = await Record.ExceptionAsync(() => forward.StartAsync(Token));
                                    Assert.True(end is null or OperationCanceledException, $"{end}");
                                }
                                else
                                {
                                    await forward.StopAsync(Token);
                                }
                            }
                        },
                        Token
                    )
                )
        );
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => forward.DisposeAsync().AsTask(), Token)));

        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.Empty(forward.Connections);
        using Socket heir = ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port));

        // Nothing was told twice in a row, and nothing listens that has not been starting.
        string state = "Stopped";
        do
        {
            string next = await events.NextAsync();
            string expected = state switch
            {
                "Stopped" => "Starting",
                "Starting" when next != "Stopped" => $"Listening 127.0.0.1:{port}",
                _ => "Stopped",
            };
            Assert.Equal(expected, next);
            state = next;
        } while (state != "Stopped" || !events.IsEmpty);
    }

    // Whoever called hears of it there, and the handlers hear the same reason. A port in use may be free a moment later, an address that this
    // machine does not have stays so.
    [Fact(Timeout = Limit)]
    public async Task A_forward_that_cannot_listen_says_why_and_can_be_started_again()
    {
        await using var face = new ForwardFace();
        using Socket holder = ForwardFace.Listen();
        SshForward forward = face.Forwards.Add(
            SshForwardRequest.Local(SshForwardAddress.Tcp("127.0.0.1", ForwardFace.PortOf(holder)), Database)
        );
        var events = new ForwardEvents(forward);

        SshForwardException inUse = await Assert.ThrowsAsync<SshForwardException>(() => forward.StartAsync(Token));

        Assert.Equal(SshForwardError.CannotListen, inUse.Reason);
        Assert.True(inUse.IsTransient);
        Assert.Null(inUse.Endpoint);
        Assert.Contains($"{forward.Request.Listen}: the port is in use", inUse.Message, StringComparison.Ordinal);
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Same(inUse, forward.Failure);
        Assert.Null(forward.BoundTo);

        holder.Dispose();
        await forward.StartAsync(Token);
        Assert.Null(forward.Failure);
        await events.ExpectAsync("Starting");
        Assert.Same(inUse, await events.EndAsync());
        await events.ExpectAsync("Starting", $"Listening {forward.Request.Listen}");
        Assert.True(events.IsEmpty);

        SshForward elsewhere = face.Forwards.Add(SshForwardRequest.Local(SshForwardAddress.Tcp("192.0.2.1", 0), Database));
        SshForwardException missing = await Assert.ThrowsAsync<SshForwardException>(() => elsewhere.StartAsync(Token));
        Assert.Equal(SshForwardError.CannotListen, missing.Reason);
        Assert.False(missing.IsTransient);
        Assert.Contains("AddressNotAvailable", missing.Message, StringComparison.Ordinal);
        await ForwardFace.UntilAsync(() => face.LinesOf(LogLevel.Warning).Length == 2);
    }

    // A program that tries the other family first would get to whoever has the port there.
    [Fact]
    public void A_port_that_is_in_use_on_one_address_is_used_on_none()
    {
        ForwardBinderTests.RequireIpv6();
        IPAddress[] both = [IPAddress.Loopback, IPAddress.IPv6Loopback];
        List<Socket> first = ForwardBinder.Listen(both, 0);
        using Socket held = first[1];
        int port = ForwardBinder.PortOf(first[0]);
        first[0].Dispose();

        SocketException error = Assert.Throws<SocketException>(() => ForwardBinder.Listen(both, port));

        Assert.Equal(SocketError.AddressAlreadyInUse, error.SocketErrorCode);
        using Socket only = Assert.Single(ForwardBinder.Listen([IPAddress.Loopback], port));
    }
}
