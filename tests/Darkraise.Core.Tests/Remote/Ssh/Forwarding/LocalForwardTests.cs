using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Channels;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// Forwards that listen on this machine (RFC 4254 section 7.2, and section 2.4 of OpenSSH's PROTOCOL), from a program's connection
// to what the server is sent, and back. How a connection ends matters most: a program that is given a part of the data and then an
// end in order takes it for all of it.
public sealed class LocalForwardTests : IDisposable
{
    private const int Limit = ForwardFace.Limit;
    private const string Host = "db.internal";
    private const int Port = 5432;

    private static readonly SshForwardAddress Database = SshForwardAddress.Tcp(Host, Port);
    private static readonly SshForwardRequest ToDatabase = SshForwardRequest.Local(SshForwardAddress.Loopback(0), Database);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("drf-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact(Timeout = Limit)]
    public async Task A_program_talks_to_the_target_until_both_are_done()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        using Socket program = await ForwardFace.DialAsync(forward);

        // It need not wait for the server to have connected.
        await ForwardFace.SayAsync(program, "query"u8.ToArray());
        uint id = await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));
        await face.Server.ExpectAsync("DATA 1000 query");
        SshForwardConnection connection = Assert.Single(forward.Connections);
        Assert.Equal(program.LocalEndPoint!.ToString(), connection.Originator);
        Assert.Same(Database, connection.Target);

        // The program is done, and the server is not.
        program.Shutdown(SocketShutdown.Send);
        await face.Server.ExpectAsync("EOF 1000");
        face.Server.Send(SshMessage.ChannelData, id, "answer"u8.ToArray());
        Assert.Equal("answer", Encoding.ASCII.GetString(await ForwardFace.ReadAsync(program, 6)));
        face.Server.Send(SshMessage.ChannelEof, id);

        Assert.Empty(await ForwardFace.ReadToEndAsync(program));
        await face.Server.ExpectAsync("CLOSE 1000");
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
        Assert.Equal((5L, 6L), (connection.BytesSent, connection.BytesReceived));
        Assert.Equal((5L, 6L), (forward.BytesSent, forward.BytesReceived));
    }

    // The other way round: the target says all it has to say, and goes on listening.
    [Fact(Timeout = Limit)]
    public async Task A_target_that_is_done_still_gets_what_the_program_sends()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        using Socket program = await ForwardFace.DialAsync(forward);
        uint id = await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));

        face.Server.Send(SshMessage.ChannelEof, id);
        Assert.Empty(await ForwardFace.ReadToEndAsync(program));
        await ForwardFace.SayAsync(program, "late"u8.ToArray());
        await face.Server.ExpectAsync("DATA 1000 late");
        program.Shutdown(SocketShutdown.Send);

        await face.Server.ExpectAsync("EOF 1000", "CLOSE 1000");
    }

    // The program never closes its side and does not have to: a server that has closed the channel takes nothing more.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_closes_gives_the_program_every_byte_and_an_end_in_order()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        using Socket program = await ForwardFace.DialAsync(forward);
        uint id = await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));
        await ForwardFace.SayAsync(program, "all"u8.ToArray());
        await face.Server.ExpectAsync("DATA 1000 all");

        // More than the sockets hold, so that most of it is still here when the server closes.
        byte[] data = new byte[1_500_000];
        new Random(1).NextBytes(data);
        foreach (byte[] part in data.Chunk(30_000))
        {
            face.Server.Send(SshMessage.ChannelData, id, part);
        }

        face.Server.Send(SshMessage.ChannelClose, id);

        byte[] received = await ForwardFace.ReadToEndAsync(program);
        Assert.True(data.AsSpan().SequenceEqual(received), $"{received.Length} bytes have arrived.");
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
        Assert.Equal(data.Length, forward.BytesReceived);
        Assert.Equal(SshForwardState.Listening, forward.State);
    }

    [Fact(Timeout = Limit)]
    public async Task A_link_that_is_cut_does_not_look_like_the_end_of_the_data()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        using Socket program = await ForwardFace.DialAsync(forward);
        uint id = await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));
        face.Server.Send(SshMessage.ChannelData, id, "half of the ans"u8.ToArray());
        await ForwardFace.ReadAsync(program, 15);

        face.Lose();

        await ForwardFace.ExpectResetAsync(program);
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
    }

    [Fact(Timeout = Limit)]
    public async Task A_forward_that_is_stopped_cuts_its_connections()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        using Socket program = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));

        await forward.StopAsync(Token);

        Assert.Empty(forward.Connections);
        await ForwardFace.ExpectResetAsync(program);
        await face.Server.ExpectAsync("CLOSE 1000");
    }

    // Its EOF would tell the target that this was all.
    [Fact(Timeout = Limit)]
    public async Task A_program_that_breaks_off_closes_the_channel_without_an_eof()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(ToDatabase);
        Socket program = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));
        await ForwardFace.SayAsync(program, "half"u8.ToArray());
        await face.Server.ExpectAsync("DATA 1000 half");

        ForwardSockets.Reset(program);

        await face.Server.ExpectAsync("CLOSE 1000");
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
        Assert.Contains(face.LinesOf(LogLevel.Debug), static line => line.Contains("ConnectionReset", StringComparison.Ordinal));

        // Its two ends know of it, so nobody else is told.
        await forward.StopAsync(Token);
        await events.ExpectAsync("Stopped");
        Assert.True(events.IsEmpty);
    }

    [Fact(Timeout = Limit)]
    public async Task A_target_that_the_server_cannot_reach_costs_that_connection_alone()
    {
        await using var face = new ForwardFace();
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(ToDatabase);
        using Socket program = await ForwardFace.DialAsync(forward);
        byte[] open = await face.Server.ReceiveAsync();

        face.Server.Send(SshMessage.ChannelOpenFailure, ChannelServer.IdOf(open), 2, "Connection \u001b[31mrefused", "");

        SshForwardFailedEventArgs failed = await events.FailureAsync();
        SshChannelException failure = Assert.IsType<SshChannelException>(failed.Failure);
        Assert.Equal(SshChannelOpenFailure.ConnectFailed, failure.Reason);
        Assert.Contains("a tunnel to db.internal:5432", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", failure.Message, StringComparison.Ordinal);
        Assert.Equal(program.LocalEndPoint!.ToString(), failed.Connection?.Originator);
        Assert.Same(Database, failed.Connection?.Target);
        await ForwardFace.ExpectResetAsync(program);

        // The next one fares better.
        Assert.Equal(SshForwardState.Listening, forward.State);
        Assert.Null(forward.Failure);
        using Socket next = await ForwardFace.DialAsync(forward);
        await ForwardFace.SayAsync(next, "again"u8.ToArray());
        await face.ConfirmAsync(ForwardFace.OpenOf(next, Host, Port));
        await face.Server.ExpectAsync("DATA 1000 again");
    }

    // A program that has left before the server answered leaves nothing behind.
    [Fact(Timeout = Limit)]
    public async Task A_program_that_does_not_wait_for_the_target_gets_its_channel_closed()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        Socket program = await ForwardFace.DialAsync(forward);
        byte[] open = await face.Server.ReceiveAsync();
        ForwardSockets.Reset(program);

        face.Server.Confirm(open);

        await face.Server.ExpectAsync("CLOSE 1000");
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
    }

    // OpenSSH has reserved the two fields behind the path.
    [Fact(Timeout = Limit)]
    public async Task A_target_can_be_a_socket_of_the_server()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(
            SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.UnixSocket("/run/döcker.sock"))
        );
        using Socket program = await ForwardFace.DialAsync(forward);

        await face.ConfirmAsync(
            $"OPEN direct-streamlocal@openssh.com 0 {ForwardFace.Window} {ForwardFace.Fields("/run/döcker.sock", "", 0)}"
        );
        await ForwardFace.SayAsync(program, "GET /"u8.ToArray());
        await face.Server.ExpectAsync("DATA 1000 GET /");
    }

    // A program on a socket has no address, and the message has two fields for one.
    [Fact(Timeout = Limit)]
    public async Task A_forward_can_listen_on_a_socket()
    {
        RequireUnixSockets();
        string path = Path.Combine(_folder.FullName, "s");
        await File.WriteAllTextAsync(path, "left behind", Token);
        await using var face = new ForwardFace();
        SshForwardAddress listen = SshForwardAddress.UnixSocket(path);
        SshForward refused = face.Forwards.Add(SshForwardRequest.Local(listen, Database));
        SshForwardException error = await Assert.ThrowsAsync<SshForwardException>(() => refused.StartAsync(Token));
        Assert.Equal(SshForwardError.CannotListen, error.Reason);
        Assert.False(error.IsTransient);
        Assert.Contains("a file is there already", error.Message, StringComparison.Ordinal);

        SshForward forward = await face.StartAsync(SshForwardRequest.Local(listen, Database) with { ReplaceSocketFile = true });
        Assert.Equal(listen, forward.BoundTo);
        using Socket program = await ForwardFace.DialAsync(new UnixDomainSocketEndPoint(path));
        uint id = await face.ConfirmAsync(
            $"OPEN direct-tcpip 0 {ForwardFace.Window} {ForwardFace.Fields(Host, Port, "127.0.0.1", 65_535)}"
        );
        Assert.Equal("", Assert.Single(forward.Connections).Originator);
        face.Server.Send(SshMessage.ChannelData, id, "hello"u8.ToArray());
        face.Server.Send(SshMessage.ChannelClose, id);
        Assert.Equal("hello", Encoding.ASCII.GetString(await ForwardFace.ReadToEndAsync(program)));

        await forward.StopAsync(Token);
        Assert.False(File.Exists(path));
    }

    [Fact(Timeout = Limit)]
    public async Task A_path_that_is_too_long_for_a_socket_fails_the_start()
    {
        RequireUnixSockets();
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(
            SshForwardRequest.Dynamic(SshForwardAddress.UnixSocket(Path.Combine(_folder.FullName, new string('a', 120))))
        );

        SshForwardException error = await Assert.ThrowsAsync<SshForwardException>(() => forward.StartAsync(Token));

        Assert.Equal(SshForwardError.CannotListen, error.Reason);
        Assert.Contains("too long", error.Message, StringComparison.Ordinal);
    }

    // Whoever called hears of it there, so no event says it again. A port in use may be free a moment later, an address that this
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
        await events.ExpectAsync("Starting", "Failed", "Starting", $"Listening {forward.Request.Listen}");

        SshForward elsewhere = face.Forwards.Add(SshForwardRequest.Local(SshForwardAddress.Tcp("192.0.2.1", 0), Database));
        SshForwardException missing = await Assert.ThrowsAsync<SshForwardException>(() => elsewhere.StartAsync(Token));
        Assert.Equal(SshForwardError.CannotListen, missing.Reason);
        Assert.False(missing.IsTransient);
        Assert.Contains("AddressNotAvailable", missing.Message, StringComparison.Ordinal);
        await ForwardFace.UntilAsync(() => face.LinesOf(LogLevel.Warning).Length == 2);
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
        await events.ExpectAsync("Failed");
        SshForwardFailedEventArgs failed = await events.FailureAsync();
        Assert.Same(broken, failed.Failure);
        Assert.Null(failed.Connection);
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

    // A program that looks up localhost may try either family first.
    [Fact(Timeout = Limit)]
    public async Task Loopback_is_both_families()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        Assert.NotEqual(0, forward.BoundTo!.Port);
        Assert.Equal(SshForwardAddress.Loopback(forward.BoundTo.Port), forward.BoundTo);
        using Socket first = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(first, Host, Port));

        Socket? second = null;
        try
        {
            second = await ForwardFace.DialAsync(new IPEndPoint(IPAddress.IPv6Loopback, forward.BoundTo.Port));
        }
        catch (SocketException) { }

        Assert.SkipUnless(second is not null, "This machine has no ::1.");
        using (second)
        {
            await face.ConfirmAsync(ForwardFace.OpenOf(second, Host, Port, id: 1));
            Assert.Equal(2, forward.Connections.Count);
        }
    }

    // For every address of the machine and not only for its own programs, on one port.
    [Fact(Timeout = Limit)]
    public async Task Any_is_every_address_of_both_families()
    {
        // Windows would ask its user whether the test may do that.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Nothing listens beyond the loopback addresses here.");
        await using var face = new ForwardFace();
        await using SshForward forward = await face.StartAsync(SshForwardRequest.Local(SshForwardAddress.Any(0), Database));
        Assert.Equal(SshForwardAddress.Any(forward.BoundTo!.Port), forward.BoundTo);

        using Socket program = await ForwardFace.DialAsync(forward);

        await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));
    }

    // The second program is connected as far as it can tell. A channel for it now would be one too many, and it would be refused.
    [Fact(Timeout = Limit)]
    public async Task No_more_connections_than_the_limit_are_taken_at_a_time()
    {
        await using var face = new ForwardFace(new RemoteLimits { MaxChannels = 1 });
        SshForward forward = await face.StartAsync(ToDatabase);
        using Socket first = await ForwardFace.DialAsync(forward);
        byte[] open = await face.Server.ReceiveAsync();
        Assert.Equal(ForwardFace.OpenOf(first, Host, Port), ChannelServer.Describe(open));
        using Socket second = await ForwardFace.DialAsync(forward);
        Assert.Single(forward.Connections);

        face.Server.Send(SshMessage.ChannelOpenFailure, ChannelServer.IdOf(open), 2, "", "");

        uint next = await ConfirmNextAsync(face, second);
        await ForwardFace.SayAsync(second, "at last"u8.ToArray());
        await face.Server.ExpectAsync($"DATA {ChannelServer.PeerId(next)} at last");
        Assert.Single(forward.Connections);
    }

    // Its relay is over and its place is free, but the channel of the first program counts until the server has closed it too. The
    // second program waits for that, as it would for any other channel to leave.
    [Fact(Timeout = Limit)]
    public async Task A_program_waits_while_there_is_no_room_for_its_channel()
    {
        await using var face = new ForwardFace(new RemoteLimits { MaxChannels = 1 });
        (SshForward forward, ForwardEvents events) = await face.WatchAsync(ToDatabase);
        using Socket first = await ForwardFace.DialAsync(forward);
        uint id = await face.ConfirmAsync(ForwardFace.OpenOf(first, Host, Port));
        first.Shutdown(SocketShutdown.Send);
        face.Server.Send(SshMessage.ChannelEof, id);
        Assert.Empty(await ForwardFace.ReadToEndAsync(first));
        await face.Server.ExpectAsync("EOF 1000", "CLOSE 1000");
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);

        using Socket second = await ForwardFace.DialAsync(forward);
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 1);
        Assert.Equal(1, face.Server.Client.Count);
        face.Server.Send(SshMessage.ChannelClose, id);

        uint next = await ConfirmNextAsync(face, second);
        await ForwardFace.SayAsync(second, "at last"u8.ToArray());
        await face.Server.ExpectAsync($"DATA {ChannelServer.PeerId(next)} at last");
        await forward.StopAsync(Token);
        await events.ExpectAsync("Stopped");
        Assert.True(events.IsEmpty);
    }

    // Who listens where, and what went through it, but nothing of what that was.
    [Fact(Timeout = Limit)]
    public async Task The_log_has_the_forward_at_information_and_its_connections_at_debug()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(ToDatabase);
        string boundTo = forward.BoundTo!.ToString();
        using Socket program = await ForwardFace.DialAsync(forward);
        uint id = await face.ConfirmAsync(ForwardFace.OpenOf(program, Host, Port));
        await ForwardFace.SayAsync(program, "secret"u8.ToArray());
        await face.Server.ExpectAsync("DATA 1000 secret");
        face.Server.Send(SshMessage.ChannelClose, id);
        await ForwardFace.UntilAsync(() => forward.Connections.Count == 0);
        await forward.StopAsync(Token);

        Assert.Equal(
            new[]
            {
                $"The local forward to db.internal:5432 listens on {boundTo}.",
                $"The local forward to db.internal:5432 has stopped. It listened on {boundTo}.",
            },
            face.LinesOf(LogLevel.Information).Where(static line => line.Contains("forward", StringComparison.Ordinal))
        );
        string from = program.LocalEndPoint!.ToString()!;
        string[] connection =
        [
            .. face.LinesOf(LogLevel.Debug)
                .Where(line => line.StartsWith($"The connection from {from}", StringComparison.Ordinal)),
        ];
        Assert.Equal(
            new[]
            {
                $"The connection from {from} has come through the local forward to db.internal:5432.",
                $"The connection from {from} to db.internal:5432 has ended after 6 bytes sent and 0 received.",
            },
            connection
        );
        Assert.Empty(face.LinesOf(LogLevel.Warning));
        Assert.DoesNotContain(face.Log.Lines, static line => line.Message.Contains("secret", StringComparison.Ordinal));
    }

    // The channel of a program that waited for another to leave, and its number. The place of a channel is free a moment before its
    // number is, so it may have the next one.
    private static async Task<uint> ConfirmNextAsync(ForwardFace face, Socket program)
    {
        byte[] open = await face.Server.ReceiveAsync();
        uint id = ChannelServer.IdOf(open);
        Assert.InRange(id, 0u, 1u);
        Assert.Equal(ForwardFace.OpenOf(program, Host, Port, id), ChannelServer.Describe(open));
        return face.Server.Confirm(open);
    }

    private static void RequireUnixSockets() =>
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
}
