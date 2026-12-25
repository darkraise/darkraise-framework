using System.Net;
using System.Net.Sockets;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// Starting and stopping: who waits for what, what a token ends, and what the handlers are told. A forward on the server is the one
// that can be held in the middle of a start or a stop, for both wait for an answer that the test gives.
public sealed class SshForwardTests
{
    private const int Limit = ForwardFace.Limit;

    private static readonly SshForwardAddress Nowhere = SshForwardAddress.Loopback(9);
    private static readonly SshForwardRequest Here = SshForwardRequest.Local(SshForwardAddress.Loopback(0), Nowhere);
    private static readonly SshForwardRequest There = SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), Nowhere);

    private static readonly string Ask = $"GLOBAL tcpip-forward True {ForwardFace.Fields("localhost", 8080)}";
    private static readonly string TakeBack = $"GLOBAL cancel-tcpip-forward True {ForwardFace.Fields("localhost", 8080)}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task Each_state_is_told_in_order()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(Here);
        var events = new ForwardEvents(forward);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.Null(forward.BoundTo);
        Assert.Null(forward.Failure);
        Assert.Empty(forward.Connections);

        await forward.StartAsync(Token);
        SshForwardAddress? first = forward.BoundTo;
        Assert.Equal(SshForwardState.Listening, forward.State);

        // One that listens already has nothing to do, and one that has stopped neither.
        Assert.True(forward.StartAsync(Token).IsCompletedSuccessfully);
        await forward.StopAsync(Token);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.Null(forward.BoundTo);
        Assert.True(forward.StopAsync(Token).IsCompletedSuccessfully);
        await forward.StartAsync(Token);

        await events.ExpectAsync("Starting", $"Listening {first}", "Stopped", "Starting", $"Listening {forward.BoundTo}");
        Assert.True(events.IsEmpty);
    }

    [Fact(Timeout = Limit)]
    public async Task Whoever_starts_it_meanwhile_joins_the_start()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(There);
        Task first = forward.StartAsync(Token);
        await face.Server.ExpectAsync(Ask);
        using var leaving = new CancellationTokenSource();
        Task second = forward.StartAsync(leaving.Token);
        Task third = forward.StartAsync(Token);

        // A token ends the wait of its own call.
        await leaving.CancelAsync();
        OperationCanceledException left = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(leaving.Token, left.CancellationToken);
        Assert.False(first.IsCompleted);
        Assert.Equal(SshForwardState.Starting, forward.State);

        face.Grant();
        await first;
        await third;

        // One request was enough for all three.
        Task stopping = forward.StopAsync(Token);
        await face.Server.ExpectAsync(TakeBack);
        face.Grant();
        await stopping;
    }

    [Fact(Timeout = Limit)]
    public async Task A_start_that_nobody_waits_for_is_given_up()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(There);
        var events = new ForwardEvents(forward);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => forward.StartAsync(new CancellationToken(canceled: true)));
        Assert.Equal(SshForwardState.Stopped, forward.State);
        using var leaving = new CancellationTokenSource();
        Task[] starts = [forward.StartAsync(leaving.Token), forward.StartAsync(leaving.Token)];
        await face.Server.ExpectAsync(Ask);

        await leaving.CancelAsync();
        foreach (Task start in starts)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        }

        Assert.Equal(SshForwardState.Stopped, forward.State);
        await events.ExpectAsync("Starting", "Stopped");

        // What the server says to it now is not taken for a success.
        face.Grant();
        await face.Server.ExpectAsync(TakeBack);
        face.Grant();
        await forward.StopAsync(Token);
        Assert.True(events.IsEmpty);
    }

    [Fact(Timeout = Limit)]
    public async Task A_stop_ends_a_start_that_is_under_way()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(There);
        Task starting = forward.StartAsync(Token);
        await face.Server.ExpectAsync(Ask);

        Task stopping = forward.StopAsync(Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.False(stopping.IsCompleted);
        face.Server.Send(SshMessage.RequestFailure);
        await stopping;
    }

    // The server would refuse the port as long as it has it.
    [Fact(Timeout = Limit)]
    public async Task A_start_waits_for_the_stop_before_it()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartRemoteAsync(There);
        using var hasted = new CancellationTokenSource();
        Task hastedStop = forward.StopAsync(hasted.Token);
        await face.Server.ExpectAsync(TakeBack);

        // A token ends the wait and not the stop.
        await hasted.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hastedStop);
        Task stopping = forward.StopAsync(Token);
        Task starting = forward.StartAsync(Token);
        Assert.Equal(SshForwardState.Stopped, forward.State);
        Assert.False(stopping.IsCompleted);

        face.Grant();
        await stopping;
        await face.Server.ExpectAsync(Ask);
        Assert.Equal(SshForwardState.Starting, forward.State);
        face.Grant();
        await starting;
        Assert.Equal(SshForwardState.Listening, forward.State);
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

    // The application's code runs on the pool and may do what it likes there. The forward goes on, and so do the other handlers.
    [Fact(Timeout = Limit)]
    public async Task A_handler_that_throws_is_logged()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(Here);
        object? sender = null;
        forward.StateChanged += (from, _) =>
        {
            sender = from;
            throw new InvalidOperationException("The application's fault.");
        };
        var events = new ForwardEvents(forward);

        await forward.StartAsync(Token);

        await events.ExpectAsync("Starting", $"Listening {forward.BoundTo}");
        Assert.Same(forward, sender);
        string[] warnings = face.LinesOf(LogLevel.Warning);
        Assert.Equal(2, warnings.Length);
        Assert.All(warnings, static line => Assert.Contains("StateChanged", line, StringComparison.Ordinal));
        Assert.All(warnings, static line => Assert.Contains("The application's fault.", line, StringComparison.Ordinal));
        Assert.Equal(SshForwardState.Listening, forward.State);
    }

    // One at a time: a handler that takes long finds nothing done behind its back but what State says. It may use the forward and
    // wait for it.
    [Fact(Timeout = Limit)]
    public async Task A_handler_may_stop_the_forward_and_wait_for_that()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(Here);
        int running = 0;
        var states = new List<SshForwardState>();
        var hasStopped = new TaskCompletionSource<SshForwardState[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        forward.StateChanged += (_, change) =>
        {
            Assert.Equal(1, Interlocked.Increment(ref running));
            states.Add(change.State);
            if (change.State == SshForwardState.Listening)
            {
                forward.StopAsync(Token).Wait(Token);
                Assert.Equal(SshForwardState.Stopped, forward.State);
            }

            Interlocked.Decrement(ref running);
            if (change.State == SshForwardState.Stopped)
            {
                hasStopped.SetResult([.. states]);
            }
        };

        await forward.StartAsync(Token);

        SshForwardState[] expected = [SshForwardState.Starting, SshForwardState.Listening, SshForwardState.Stopped];
        Assert.Equal(expected, await hasStopped.Task);
        Assert.Empty(face.LinesOf(LogLevel.Warning));
    }
}
