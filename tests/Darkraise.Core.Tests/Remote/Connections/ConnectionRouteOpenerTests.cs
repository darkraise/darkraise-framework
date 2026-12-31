using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// How a connect opens its route: within its deadline, whatever the route does.
public sealed class ConnectionRouteOpenerTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);
    private static readonly RemoteEndpoint Target = new("host.example", 23);
    private static readonly RemoteEndpoint Proxy = new("proxy.example", 1080);

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_route_gets_the_request_with_the_deadline_and_its_token()
    {
        using RemoteDeadline deadline = Start();
        var stream = new MemoryStream();
        CancellationToken given = default;
        var route = new RecordingRoute(
            (_, token) =>
            {
                given = token;
                return Task.FromResult<Stream>(stream);
            }
        );
        var request = new ConnectionRequest(Target)
        {
            Limits = new RemoteLimits { MaxProxyResponseLength = 1_000 },
            Logger = new RecordingLogger(),
            Time = _clock,
        };

        Assert.Same(stream, await ConnectionRouteOpener.OpenAsync(route, request, deadline));

        Assert.Equal(deadline.Token, given);
        Assert.Equal(Target, route.Request!.Target);
        Assert.Same(request.Limits, route.Request.Limits);
        Assert.Same(request.Logger, route.Request.Logger);
        Assert.Same(_clock, route.Request.Time);
        Assert.Same(deadline, route.Request.Deadline);
        Assert.True(stream.CanRead);
    }

    // The routes of this module tell the request of a phase, one of the application's own its progress alone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_phase_moves_the_deadline_on_and_is_reported_once(bool isOurs)
    {
        using RemoteDeadline deadline = Start();
        var progress = new RecordingProgress();
        var phases = new List<RemotePhase>();
        var route = new RecordingRoute(
            (request, _) =>
            {
                foreach (RemotePhase phase in new[] { RemotePhase.Resolving, RemotePhase.ProxyHandshake })
                {
                    if (isOurs)
                    {
                        request.Enter(phase, Proxy);
                    }
                    else
                    {
                        request.Progress!.Report(new RemoteProgress(phase, Proxy));
                    }

                    phases.Add(deadline.Phase);
                }

                return Task.FromResult<Stream>(new MemoryStream());
            }
        );

        await ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target) { Progress = progress }, deadline);

        Assert.Equal([RemotePhase.Resolving, RemotePhase.ProxyHandshake], phases);
        Assert.Equal(
            [new RemoteProgress(RemotePhase.Resolving, Proxy), new RemoteProgress(RemotePhase.ProxyHandshake, Proxy)],
            progress.Steps
        );
    }

    // An application's own route may look at no token. The connect ends in time all the same, and nothing of what the route comes
    // to afterwards reaches anybody: its report is dropped and its stream is closed.
    [Fact(Timeout = 30_000)]
    public async Task A_route_that_ignores_its_token_holds_nothing_up()
    {
        using RemoteDeadline deadline = Start();
        var progress = new RecordingProgress();
        var route = new HeldRoute();
        Task<Stream> opening = ConnectionRouteOpener.OpenAsync(
            route,
            new ConnectionRequest(Target) { Progress = progress },
            deadline
        );
        ConnectionRequest request = await route.Asked.WaitAsync(Token);
        request.Progress!.Report(new RemoteProgress(RemotePhase.ProxyHandshake, Proxy));

        _clock.Advance(Limit - Tick);
        Assert.False(opening.IsCompleted);
        _clock.Advance(Tick);

        RemoteTimeoutException timeout = await Assert.ThrowsAsync<RemoteTimeoutException>(() => opening.WaitAsync(Token));
        Assert.Equal(RemotePhase.ProxyHandshake, timeout.Phase);
        Assert.Equal(Proxy, timeout.Endpoint);

        request.Progress.Report(new RemoteProgress(RemotePhase.Connecting, Target));
        Assert.Equal([new RemoteProgress(RemotePhase.ProxyHandshake, Proxy)], progress.Steps);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        route.Open(new ClosingStream(closed.SetResult));
        await closed.Task.WaitAsync(Token);
    }

    // One that connects through a library without tasks blocks its thread, which is not the one that the application connects
    // from.
    [Fact(Timeout = 30_000)]
    public async Task A_route_that_blocks_its_thread_holds_nobody_up()
    {
        using RemoteDeadline deadline = Start();
        using var release = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new RecordingRoute(
            (_, _) =>
            {
                asked.SetResult();
                release.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
                return Task.FromResult<Stream>(new ClosingStream(closed.SetResult));
            }
        );
        Task<Stream> opening = ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline);
        await asked.Task.WaitAsync(Token);

        _clock.Advance(Limit);

        await Assert.ThrowsAsync<RemoteTimeoutException>(() => opening.WaitAsync(Token));
        release.Set();
        await closed.Task.WaitAsync(Token);
    }

    // The transport of a connection moves the same deadline on once the stream is there.
    [Fact]
    public async Task A_report_that_comes_behind_the_stream_changes_nothing()
    {
        using RemoteDeadline deadline = Start();
        var progress = new RecordingProgress();
        var route = new RecordingRoute((_, _) => Task.FromResult<Stream>(new MemoryStream()));
        await ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target) { Progress = progress }, deadline);
        deadline.Enter(RemotePhase.KeyExchange, Target);

        route.Request!.Progress!.Report(new RemoteProgress(RemotePhase.Connecting, Target));

        Assert.Empty(progress.Steps);
        Assert.Equal(RemotePhase.KeyExchange, deadline.Phase);
    }

    [Fact(Timeout = 30_000)]
    public async Task The_callers_cancellation_carries_the_callers_token()
    {
        using var caller = new CancellationTokenSource();
        using RemoteDeadline deadline = Start(caller.Token);
        var route = new HeldRoute();
        Task<Stream> opening = ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline);
        await route.Asked.WaitAsync(Token);
        Assert.False(opening.IsCompleted);

        await caller.CancelAsync();

        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            opening.WaitAsync(Token)
        );
        Assert.Equal(caller.Token, cancelled.CancellationToken);
    }

    [Fact]
    public async Task A_caller_who_has_cancelled_already_asks_no_route()
    {
        var cancelled = new CancellationToken(canceled: true);
        using RemoteDeadline deadline = Start(cancelled);
        var route = new RecordingRoute((_, _) => Task.FromResult<Stream>(new MemoryStream()));

        OperationCanceledException thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline)
        );

        Assert.Equal(cancelled, thrown.CancellationToken);

        // It would be asked on the thread pool.
        for (int turn = 0; turn < 100; turn++)
        {
            await Task.Yield();
        }

        Assert.Null(route.Request);
    }

    // The time runs out while the route is at work, and the stream it brings is too late.
    [Fact(Timeout = 30_000)]
    public async Task A_stream_that_comes_as_the_time_runs_out_is_closed()
    {
        using RemoteDeadline deadline = Start();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new RecordingRoute(
            (_, _) =>
            {
                _clock.Advance(Limit);
                return Task.FromResult<Stream>(new ClosingStream(closed.SetResult));
            }
        );

        await Assert.ThrowsAsync<RemoteTimeoutException>(() =>
            ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline)
        );

        await closed.Task.WaitAsync(Token);
    }

    // It may be there because the time is up, from a route that ends its own work on its token and gives what it has. It is
    // closed, and not on the way out of the connect, because closing may take its time.
    [Fact(Timeout = 30_000)]
    public async Task A_stream_that_its_routes_token_brings_is_closed_apart_from_the_connect()
    {
        using RemoteDeadline deadline = Start();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Whoever waits for this one goes on inside SetResult.
        var opened = new TaskCompletionSource<Stream>();
        using var isGiven = new ThreadLocal<bool>();
        var route = new RecordingRoute(
            (_, _) =>
            {
                asked.SetResult();
                return opened.Task;
            }
        );
        Task<Stream> opening = ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline);
        await asked.Task.WaitAsync(Token);
        // The last registration runs first, so the stream is there before the opener hears of the time.
        using CancellationTokenRegistration registration = deadline.Token.Register(() =>
        {
            isGiven.Value = true;
            opened.SetResult(new ClosingStream(() => closed.SetResult(isGiven.Value)));
            isGiven.Value = false;
        });

        _clock.Advance(Limit);

        await Assert.ThrowsAsync<RemoteTimeoutException>(() => opening.WaitAsync(Token));
        Assert.False(await closed.Task.WaitAsync(Token));
    }

    // Such as what its socket throws once it is closed, or, from a route of this module, the timeout itself. The caller gets one
    // timeout, and not one inside another.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whatever_a_route_throws_once_the_time_is_up_is_the_timeout(bool isOurs)
    {
        using RemoteDeadline deadline = Start();
        var asked = new TaskCompletionSource<ConnectionRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Whoever waits for this one goes on inside SetException.
        var opened = new TaskCompletionSource<Stream>();
        var route = new RecordingRoute(
            (request, _) =>
            {
                asked.SetResult(request);
                return opened.Task;
            }
        );
        Task<Stream> opening = ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline);
        ConnectionRequest given = await asked.Task.WaitAsync(Token);
        // The last registration runs first, so the route has failed before the opener hears of the time.
        CancellationToken token = deadline.Token;
        using CancellationTokenRegistration registration = token.Register(() =>
            opened.SetException(
                isOurs ? given.Cancelled(new OperationCanceledException(token), token) : new IOException("The socket was closed.")
            )
        );

        _clock.Advance(Limit);

        RemoteTimeoutException timeout = await Assert.ThrowsAsync<RemoteTimeoutException>(() => opening.WaitAsync(Token));

        Assert.Equal(RemotePhase.Connecting, timeout.Phase);
        Assert.Equal(Target, timeout.Endpoint);
        Assert.IsType<OperationCanceledException>(timeout.InnerException);
    }

    // A callback that the route ran, for the login at a proxy say, may fail or give up for a reason of its own.
    [Fact]
    public async Task What_a_route_or_its_callback_throws_in_time_passes_unchanged()
    {
        Exception[] failures =
        [
            new InvalidOperationException("The password store is locked."),
            new OperationCanceledException("The user has closed the prompt."),
            new RemoteConnectionException("The proxy refused.", isTransient: false, Proxy),
        ];
        foreach (Exception failure in failures)
        {
            using RemoteDeadline deadline = Start();

            // Before it has given a task, and in the task.
            ConnectionRoute[] routes =
            [
                new ThrowingRoute(failure),
                new RecordingRoute((_, _) => Task.FromException<Stream>(failure)),
            ];
            foreach (ConnectionRoute route in routes)
            {
                Exception? thrown = await Record.ExceptionAsync(() =>
                    ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline)
                );
                Assert.Same(failure, thrown);
            }
        }
    }

    [Fact]
    public async Task A_route_that_gives_no_stream_is_a_mistake_of_the_application()
    {
        using RemoteDeadline deadline = Start();
        var route = new RecordingRoute((_, _) => Task.FromResult<Stream>(null!));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline)
        );
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_route_throws_when_nobody_waits_for_it_is_observed() =>
        await LateFailure.IsObservedAsync(async failure =>
        {
            using RemoteDeadline deadline = Start();
            var route = new HeldRoute();
            Task<Stream> opening = ConnectionRouteOpener.OpenAsync(route, new ConnectionRequest(Target), deadline);
            await route.Asked.WaitAsync(Token);
            _clock.Advance(Limit);
            await Assert.ThrowsAsync<RemoteTimeoutException>(() => opening.WaitAsync(Token));
            route.Fail(failure);
        });

    private RemoteDeadline Start(CancellationToken caller = default) =>
        new(Limit, RemotePhase.Connecting, Target, _clock, caller);

    private sealed class ThrowingRoute(Exception failure) : ConnectionRoute
    {
        public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default) =>
            throw failure;
    }

    // Tells of the asynchronous way to close it, which a stream that brings a connection of its own along needs.
    private sealed class ClosingStream(Action closed) : MemoryStream
    {
        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            closed();
        }
    }
}

// A route that looks at no token, says when it was asked, and ends when the test wants it to.
internal sealed class HeldRoute : ConnectionRoute
{
    private readonly TaskCompletionSource<ConnectionRequest> _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Stream> _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // What it was asked for. A test waits for this before it moves the clock: who is late already asks no route.
    public Task<ConnectionRequest> Asked => _asked.Task;

    public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        _asked.SetResult(request);
        return _opened.Task;
    }

    public void Open(Stream stream) => _opened.SetResult(stream);

    public void Fail(Exception failure) => _opened.SetException(failure);
}
