using System.Net.Sockets;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Channels;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// A forward that is a SOCKS5 proxy (RFC 1928). The handshake has its own tests; these are about when a program gets its answer,
// which one, and what the application hears.
public sealed class DynamicForwardTests
{
    private const int Limit = ForwardFace.Limit;

    private static readonly SshForwardRequest Proxy = SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0));

    // No login is offered, and none is asked for.
    private static readonly byte[] Greeting = [5, 1, 0];
    private static readonly byte[] Welcome = [5, 0];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task A_program_is_answered_once_the_server_has_connected_to_its_target()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(Proxy);
        using Socket program = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(program, Greeting);
        Assert.Equal(Welcome, await ForwardFace.ReadAsync(program, 2));
        SshForwardConnection connection = Assert.Single(forward.Connections);
        Assert.Null(connection.Target);

        // It does not wait for the answer to its request before it speaks to the target.
        await ForwardFace.SayAsync(program, [.. ConnectTo("web.internal", 80), .. "GET /"u8]);
        byte[] open = await face.Server.ReceiveAsync();
        Assert.Equal(ForwardFace.OpenOf(program, "web.internal", 80), ChannelServer.Describe(open));
        Assert.Equal(SshForwardAddress.Tcp("web.internal", 80), connection.Target);
        Assert.Equal(0, program.Available);
        uint id = face.Server.Confirm(open);

        Assert.Equal(Reply(0), await ForwardFace.ReadAsync(program, 10));
        await face.Server.ExpectAsync("DATA 1000 GET /");
        face.Server.Send(SshMessage.ChannelData, id, "200"u8.ToArray());
        face.Server.Send(SshMessage.ChannelClose, id);
        Assert.Equal("200", Encoding.ASCII.GetString(await ForwardFace.ReadToEndAsync(program)));

        // The bytes of the handshake went to no server.
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
        Assert.Equal((5L, 3L), (forward.BytesSent, forward.BytesReceived));
    }

    // The code is all that the program learns, and it has to be read before the end. OpenSSH's proxy closes without one.
    [Theory(Timeout = Limit)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(3, 1)]
    [InlineData(4, 1)]
    [InlineData(99, 1)]
    public async Task A_refusal_is_passed_on_to_the_program_as_a_reply(int reason, int code)
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Proxy);
        using Socket program = await ForwardFace.DialAsync(forward);

        // What it sends too much makes no reset of the end.
        await ForwardFace.SayAsync(program, [.. Greeting, .. ConnectTo("web.internal", 80), .. "GET /"u8]);
        byte[] open = await face.Server.ReceiveAsync();
        face.Server.Send(SshMessage.ChannelOpenFailure, ChannelServer.IdOf(open), reason, "no", "");

        byte[] expected = [.. Welcome, .. Reply((byte)code)];
        Assert.Equal(expected, await ForwardFace.ReadToEndAsync(program));
        program.Dispose();
        SshForwardFailedEventArgs failed = await events.FailureAsync();
        Assert.IsType<SshChannelException>(failed.Failure);
        Assert.Equal(SshForwardAddress.Tcp("web.internal", 80), failed.Connection?.Target);

        await TalkAsync(face, forward);
    }

    // A host that no endpoint can name. The program is told, and so is the application; the next program is not concerned.
    [Fact(Timeout = Limit)]
    public async Task A_request_that_cannot_be_used_costs_that_program_alone()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Proxy);
        using Socket program = await ForwardFace.DialAsync(forward);

        await ForwardFace.SayAsync(program, [.. Greeting, .. ConnectTo("a,b", 80)]);

        byte[] expected = [.. Welcome, .. Reply(1)];
        Assert.Equal(expected, await ForwardFace.ReadToEndAsync(program));
        program.Dispose();
        SshForwardFailedEventArgs failed = await events.FailureAsync();
        Assert.Equal(SshForwardError.UnusableRequest, Assert.IsType<SshForwardException>(failed.Failure).Reason);
        Assert.NotNull(failed.Connection);
        Assert.Null(failed.Connection.Target);

        await TalkAsync(face, forward);
        Assert.Equal(SshForwardState.Listening, forward.State);
    }

    // Browsers open connections that they do not use, so neither of these is worth an event.
    [Fact(Timeout = Limit)]
    public async Task A_program_that_asks_for_nothing_is_nobodys_failure()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Proxy);
        using (Socket leaving = await ForwardFace.DialAsync(forward))
        {
            await ForwardFace.SayAsync(leaving, Greeting);
            Assert.Equal(Welcome, await ForwardFace.ReadAsync(leaving, 2));
        }

        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0 && face.Clock.Armed == 0);
        using Socket silent = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(silent, Greeting);
        Assert.Equal(Welcome, await ForwardFace.ReadAsync(silent, 2));
        face.Clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Single(forward.Connections);
        face.Clock.Advance(TimeSpan.FromSeconds(1));

        await ForwardFace.ExpectResetAsync(silent);
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
        await forward.StopAsync(Token);
        await events.ExpectAsync("Stopped");
        Assert.True(events.IsEmpty);
        Assert.Empty(face.LinesOf(LogLevel.Warning));
    }

    // The 30 seconds are for the program. How long the server takes is not its fault.
    [Fact(Timeout = Limit)]
    public async Task A_slow_server_is_waited_for()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(Proxy);
        using Socket program = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(program, [.. Greeting, .. ConnectTo("web.internal", 80)]);
        byte[] open = await face.Server.ReceiveAsync();

        face.Clock.Advance(TimeSpan.FromMinutes(1));
        face.Server.Confirm(open);

        byte[] expected = [.. Welcome, .. Reply(0)];
        Assert.Equal(expected, await ForwardFace.ReadAsync(program, 12));
    }

    // It has been refused and does not leave. Two seconds later it is made to.
    [Fact(Timeout = Limit)]
    public async Task A_refused_program_that_stays_is_not_waited_for()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Proxy);
        using Socket program = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(program, [.. Greeting, .. ConnectTo("a,b", 80)]);
        byte[] expected = [.. Welcome, .. Reply(1)];
        Assert.Equal(expected, await ForwardFace.ReadToEndAsync(program));
        Assert.Single(forward.Connections);

        await ForwardFace.UntilAsync(() =>
        {
            face.Clock.Advance(TimeSpan.FromMilliseconds(100));
            return forward.Connections.Count == 0;
        });

        await events.FailureAsync();
        Assert.True(face.Clock.Elapsed >= TimeSpan.FromSeconds(2), $"{face.Clock.Elapsed}");
    }

    [Fact(Timeout = Limit)]
    public async Task A_forward_that_is_stopped_leaves_no_program_in_its_handshake()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(Proxy);
        using Socket silent = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(silent, Greeting);
        await ForwardFace.ReadAsync(silent, 2);
        using Socket waiting = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(waiting, [.. Greeting, .. ConnectTo("web.internal", 80)]);
        await face.Server.ReceiveAsync();

        await forward.StopAsync(Token);

        Assert.Empty(forward.Connections);
        await ForwardFace.ExpectResetAsync(silent);
        await ForwardFace.ExpectResetAsync(waiting);
        await events.ExpectAsync("Stopped");
        Assert.True(events.IsEmpty);
    }

    // The next program gets through to its target.
    private static async Task TalkAsync(ForwardFace face, SshForward forward)
    {
        using Socket program = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(program, [.. Greeting, .. ConnectTo("web.internal", 80), .. "hello"u8]);
        await face.ConfirmAsync(ForwardFace.OpenOf(program, "web.internal", 80));
        await face.Server.ExpectAsync("DATA 1000 hello");
    }

    // A CONNECT to a name (section 4).
    private static byte[] ConnectTo(string host, ushort port) =>
        [5, 1, 0, 3, (byte)host.Length, .. Encoding.ASCII.GetBytes(host), (byte)(port >> 8), (byte)port];

    // The reply to it (section 6), which names the address 0.0.0.0 and the port 0.
    private static byte[] Reply(byte code) => [5, code, 0, 1, 0, 0, 0, 0, 0, 0];
}
