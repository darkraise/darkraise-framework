using System.Net;
using System.Net.Sockets;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What the forwards do while connections come and go under them. That a connection attaches and detaches them at the right time
// is for its own tests to show.
public sealed class ForwardSetTests
{
    private const int Limit = ForwardFace.Limit;

    private static readonly SshForwardAddress Nowhere = SshForwardAddress.Loopback(9);
    private static readonly SshForwardRequest Here = SshForwardRequest.Local(SshForwardAddress.Loopback(0), Nowhere);
    private static readonly SshForwardRequest There = SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), Nowhere);

    private static readonly string Ask = $"GLOBAL tcpip-forward True {ForwardFace.Fields("localhost", 8080)}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Whoever hears of the loss may listen there himself, and no program is left hanging.
    [Fact(Timeout = Limit)]
    public async Task A_port_is_free_as_soon_as_the_connection_is_lost()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(Here);
        int port = forward.BoundTo!.Port;
        using Socket passedOn = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(passedOn, "localhost", 9));
        using Socket waiting = await ForwardFace.DialAsync(forward);
        await face.Server.ReceiveAsync();

        face.Lose();

        using (ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port))) { }
        await ForwardFace.ExpectResetAsync(passedOn);
        await ForwardFace.ExpectResetAsync(waiting);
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
        await events.ExpectAsync("Failed");
        SshForwardFailedEventArgs failed = await events.FailureAsync();
        Assert.Null(failed.Connection);
        Assert.Same(cause, failed.Failure);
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
        await events.ExpectAsync("Failed");
        await events.FailureAsync();
        using Socket thief = ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port));

        await face.ComeBackAsync();

        Assert.StartsWith("Listening localhost:", await events.NextAsync(), StringComparison.Ordinal);
        Assert.NotEqual(port, forward.BoundTo!.Port);
    }

    // The server still has the port for the connection that was lost, until it notices.
    [Fact(Timeout = Limit)]
    public async Task What_fails_on_the_next_connection_is_tried_again_and_told_once()
    {
        var tries = new List<int>();
        await using var face = new ForwardFace(retryDelay: number =>
        {
            tries.Add(number);
            return TimeSpan.FromSeconds(10 * number);
        });
        SshForward forward = face.Forwards.Add(There);
        var events = new ForwardEvents(forward);
        await face.StartRemoteAsync(forward);
        await events.ExpectAsync("Starting", "Listening localhost:8080");
        face.Lose();
        await events.ExpectAsync("Failed");
        await events.FailureAsync();

        await face.ComeBackAsync();
        for (int number = 1; number <= 3; number++)
        {
            await face.Server.ExpectAsync(Ask);
            Assert.Equal(SshForwardState.Failed, forward.State);
            face.Server.Send(SshMessage.RequestFailure);
            await ForwardFace.UntilAsync(() => face.Clock.Armed == 1);
            if (number == 1)
            {
                SshForwardException failure = Assert.IsType<SshForwardException>((await events.FailureAsync()).Failure);
                Assert.Equal(SshForwardError.RefusedByServer, failure.Reason);
                Assert.Same(failure, forward.Failure);
            }

            face.Clock.Advance(TimeSpan.FromSeconds(10 * number) - TimeSpan.FromTicks(1));
            Assert.Equal(1, face.Clock.Armed);
            face.Clock.Advance(TimeSpan.FromTicks(1));
        }

        await face.Server.ExpectAsync(Ask);
        face.Grant();
        await events.ExpectAsync("Listening localhost:8080");
        Assert.True(events.IsEmpty);
        int[] expected = [1, 2, 3];
        Assert.Equal(expected, tries);

        // The loss of the connection, and the first try on the next. The others are only in the way of whoever reads the log.
        Assert.Equal(2, face.LinesOf(LogLevel.Warning).Length);

        // The next loss is another matter: it is told, and counted from the start.
        face.Lose();
        await events.ExpectAsync("Failed");
        await events.FailureAsync();
        await face.ComeBackAsync();
        await face.Server.ExpectAsync(Ask);
        face.Server.Send(SshMessage.RequestFailure);
        await events.FailureAsync();
        expected = [1, 2, 3, 1];
        Assert.Equal(expected, tries);
    }

    // The same port while the server gives it, because others have been told of it.
    [Fact(Timeout = Limit)]
    public async Task A_port_that_the_server_chose_is_asked_for_again_before_any_other()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.Loopback(0), Nowhere));
        var events = new ForwardEvents(forward);
        await face.StartRemoteAsync(forward, port: 45_000);
        await events.ExpectAsync("Starting", "Listening localhost:45000");
        face.Lose();
        await events.ExpectAsync("Failed");
        await events.FailureAsync();

        await face.ComeBackAsync();
        await face.Server.ExpectAsync($"GLOBAL tcpip-forward True {ForwardFace.Fields("localhost", 45_000)}");
        face.Server.Send(SshMessage.RequestFailure);
        await face.Server.ExpectAsync($"GLOBAL tcpip-forward True {ForwardFace.Fields("localhost", 0)}");
        face.Grant(45_001);

        // That the first was refused is nobody's concern.
        await events.ExpectAsync("Listening localhost:45001");
        Assert.True(events.IsEmpty);

        face.Lose();
        await events.ExpectAsync("Failed");
        await events.FailureAsync();
        await face.ComeBackAsync();
        await face.Server.ExpectAsync($"GLOBAL tcpip-forward True {ForwardFace.Fields("localhost", 45_001)}");
        face.Grant();
        await events.ExpectAsync("Listening localhost:45001");
    }

    // The server gives a port free once it notices the loss, but the file of a socket stays until somebody deletes it.
    [Fact(Timeout = Limit)]
    public async Task A_socket_on_the_server_is_asked_for_once()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.UnixSocket("/run/app.sock"), Nowhere));
        string ask = $"GLOBAL streamlocal-forward@openssh.com True {ForwardFace.Fields("/run/app.sock")}";
        var events = new ForwardEvents(forward);
        await face.StartRemoteAsync(forward);
        await events.ExpectAsync("Starting", "Listening /run/app.sock");
        face.Lose();
        await events.ExpectAsync("Failed");
        await events.FailureAsync();

        await face.ComeBackAsync();
        await face.Server.ExpectAsync(ask);
        face.Server.Send(SshMessage.RequestFailure);
        SshForwardException failure = Assert.IsType<SshForwardException>((await events.FailureAsync()).Failure);
        Assert.Equal(SshForwardError.RefusedByServer, failure.Reason);
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Equal(0, face.Clock.Armed);

        // It is asked for again by whoever has deleted the file, and on the next connection.
        Task starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync(ask);
        face.Server.Send(SshMessage.RequestFailure);
        await Assert.ThrowsAsync<SshForwardException>(() => starting);
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.Equal(0, face.Clock.Armed);
        face.Lose();
        await face.ComeBackAsync();
        await face.Server.ExpectAsync(ask);
        face.Grant();
        await ForwardFace.UntilAsync(() => forward.State == SshForwardState.Listening);
    }

    // Without a connection that is made again nobody has asked for tries.
    [Fact(Timeout = Limit)]
    public async Task A_first_start_that_fails_is_not_tried_again()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward forward = face.Forwards.Add(There);
        Task starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync(Ask);
        face.Server.Send(SshMessage.RequestFailure);
        await Assert.ThrowsAsync<SshForwardException>(() => starting);

        Assert.Equal(0, face.Clock.Armed);
        face.Lose();
        await face.ComeBackAsync();
        Assert.Equal(SshForwardState.Failed, forward.State);

        // Whoever starts it now is the first to ask this server.
        starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync(Ask);
        face.Grant();
        await starting;
    }

    [Fact(Timeout = Limit)]
    public async Task A_stop_and_the_next_loss_end_the_tries()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward forward = await face.StartRemoteAsync(There);
        face.Lose();
        await face.ComeBackAsync();
        await face.Server.ExpectAsync(Ask);
        face.Server.Send(SshMessage.RequestFailure);
        await ForwardFace.UntilAsync(() => face.Clock.Armed == 1);

        RemoteConnectionException cause = face.Lose();
        Assert.Equal(0, face.Clock.Armed);
        Assert.Same(cause, forward.Failure);
        await face.ComeBackAsync();
        await face.Server.ExpectAsync(Ask);
        face.Server.Send(SshMessage.RequestFailure);
        await ForwardFace.UntilAsync(() => face.Clock.Armed == 1);

        await forward.StopAsync(Token);
        Assert.Equal(0, face.Clock.Armed);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        face.Lose();
        Assert.Equal(SshForwardState.Stopped, forward.State);
        await face.ComeBackAsync();
        Assert.Equal(SshForwardState.Stopped, forward.State);
    }

    // Whoever does not want to wait for the next try starts the forward. If that fails he hears it, and the tries go on.
    [Fact(Timeout = Limit)]
    public async Task A_start_between_two_tries_is_one_of_them()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward forward = await face.StartRemoteAsync(There);
        face.Lose();
        await face.ComeBackAsync();
        await face.Server.ExpectAsync(Ask);
        face.Server.Send(SshMessage.RequestFailure);
        await ForwardFace.UntilAsync(() => face.Clock.Armed == 1);

        Task starting = forward.StartAsync(Token);
        Assert.Equal(SshForwardState.Starting, forward.State);
        Assert.Equal(0, face.Clock.Armed);
        await face.Server.ExpectAsync(Ask);
        face.Server.Send(SshMessage.RequestFailure);
        await Assert.ThrowsAsync<SshForwardException>(() => starting);
        Assert.Equal(SshForwardState.Failed, forward.State);

        await face.Clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(1));
        await face.Server.ExpectAsync(Ask);
        using var leaving = new CancellationTokenSource();
        starting = forward.StartAsync(leaving.Token);
        Assert.Equal(SshForwardState.Starting, forward.State);

        // It leaves, and the try was there before it came.
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        Assert.Equal(SshForwardState.Failed, forward.State);
        Assert.NotNull(forward.Failure);
        face.Grant();
        await ForwardFace.UntilAsync(() => forward.State == SshForwardState.Listening);
    }

    // Nobody but the caller wanted this try. Were it to go on without him, the server would listen for a forward that has just
    // been given up.
    [Fact(Timeout = Limit)]
    public async Task A_start_that_is_given_up_stops_a_forward_that_is_not_tried_again()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward forward = face.Forwards.Add(SshForwardRequest.Remote(SshForwardAddress.UnixSocket("/run/app.sock"), Nowhere));
        string path = ForwardFace.Fields("/run/app.sock");
        string ask = $"GLOBAL streamlocal-forward@openssh.com True {path}";
        var events = new ForwardEvents(forward);
        await face.StartRemoteAsync(forward);
        await events.ExpectAsync("Starting", "Listening /run/app.sock");
        face.Lose();
        await events.ExpectAsync("Failed");
        await events.FailureAsync();

        // Without a connection it is the next one that he waits for, and that one is asked whether he does or not.
        using var leaving = new CancellationTokenSource();
        Task starting = forward.StartAsync(leaving.Token);
        await events.ExpectAsync("Starting");
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        await events.ExpectAsync("Failed");
        await face.ComeBackAsync();
        await face.Server.ExpectAsync(ask);
        face.Server.Send(SshMessage.RequestFailure);
        await events.FailureAsync();

        using var leavingAgain = new CancellationTokenSource();
        starting = forward.StartAsync(leavingAgain.Token);
        await face.Server.ExpectAsync(ask);
        await leavingAgain.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        await events.ExpectAsync("Starting", "Stopped");
        Assert.Equal(SshForwardState.Stopped, forward.State);
        face.Grant();
        await face.Server.ExpectAsync($"GLOBAL cancel-streamlocal-forward@openssh.com True {path}");
        face.Server.Send(SshMessage.RequestSuccess);
        await forward.StopAsync(Token);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.True(events.IsEmpty);
    }

    [Fact(Timeout = Limit)]
    public async Task A_start_waits_for_the_next_connection()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward cutOff = face.Forwards.Add(There);
        Task first = cutOff.StartAsync(Token);
        await face.Server.ExpectAsync(Ask);
        face.Lose();
        SshForward late = face.Forwards.Add(Here);
        Task second = late.StartAsync(Token);
        Assert.Equal(SshForwardState.Starting, cutOff.State);
        Assert.Equal(SshForwardState.Starting, late.State);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);

        await face.ComeBackAsync();

        await second;
        await face.Server.ExpectAsync(Ask);
        face.Grant();
        await first;
        Assert.Equal(SshForwardAddress.Loopback(8080), cutOff.BoundTo);
    }

    // The exception is one object, and every throw of it that was a new one would add to its stack trace: an application that asks
    // again and again, and logs the answer, would log more each time.
    [Fact(Timeout = Limit)]
    public async Task After_the_end_every_start_throws_the_cause()
    {
        await using var face = new ForwardFace(retryDelay: static _ => TimeSpan.FromSeconds(1));
        SshForward waiting = face.Forwards.Add(There);
        SshForward idle = face.Forwards.Add(Here);
        face.Lose();
        Task start = waiting.StartAsync(Token);
        var cause = new RemoteConnectionException("There is no way back.", isTransient: false);

        face.Forwards.End(cause);

        Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => start));
        Assert.Equal(SshForwardState.Failed, waiting.State);
        Assert.Same(cause, waiting.Failure);
        Assert.Equal(SshForwardState.Stopped, idle.State);
        int length = 0;
        for (int i = 0; i < 3; i++)
        {
            RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() => idle.StartAsync(Token));
            Assert.Same(cause, error);
            int next = error.StackTrace!.Length;
            Assert.True(i == 0 || next == length, $"The trace has grown from {length} to {next} characters.");
            length = next;
        }

        Assert.Equal(SshForwardState.Failed, idle.State);
        await idle.StopAsync(Token);
        Assert.Equal(SshForwardState.Stopped, idle.State);
    }

    // An application that has disposed of its connection is told that, and Failure holds nothing but failures of the module.
    [Fact(Timeout = Limit)]
    public async Task An_end_that_is_no_failure_of_the_module_is_wrapped_for_the_property()
    {
        await using var face = new ForwardFace();
        face.Lose();
        SshForward forward = face.Forwards.Add(Here);
        var cause = new ObjectDisposedException("the connection");

        face.Forwards.End(cause);

        Assert.Same(cause, await Assert.ThrowsAsync<ObjectDisposedException>(() => forward.StartAsync(Token)));
        RemoteConnectionException failure = Assert.IsType<RemoteConnectionException>(forward.Failure);
        Assert.Same(cause, failure.InnerException);
        Assert.False(failure.IsTransient);
    }
}
