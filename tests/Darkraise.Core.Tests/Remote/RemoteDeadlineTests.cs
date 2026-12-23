using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class RemoteDeadlineTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);
    private static readonly RemoteEndpoint Endpoint = new("example.org", 22);
    private static readonly RemoteEndpoint Proxy = new("proxy.example", 1080);

    private readonly ManualClock _clock = new();

    [Fact]
    public void The_limit_cancels_the_token_and_is_reported_with_the_phase_and_the_host_of_that_moment()
    {
        using RemoteDeadline deadline = Start(Limit);

        _clock.Advance(Limit - Tick);
        Assert.False(deadline.Token.IsCancellationRequested);
        Assert.False(deadline.IsExpired);
        deadline.Enter(RemotePhase.ProxyHandshake, Proxy);
        _clock.Advance(Tick);

        Assert.True(deadline.Token.IsCancellationRequested);
        Assert.True(deadline.IsExpired);
        deadline.Enter(RemotePhase.HostKeyVerification, Endpoint);
        var cancelled = new OperationCanceledException(deadline.Token);
        var timeout = Assert.IsType<RemoteTimeoutException>(deadline.Translate(cancelled));
        Assert.Equal(RemotePhase.ProxyHandshake, deadline.Phase);
        Assert.Equal(RemotePhase.ProxyHandshake, timeout.Phase);
        Assert.Equal(Proxy, timeout.Endpoint);
        Assert.Contains("ProxyHandshake", timeout.Message, StringComparison.Ordinal);
        Assert.Contains("proxy.example:1080", timeout.Message, StringComparison.Ordinal);
        Assert.Contains("30 s", timeout.Message, StringComparison.Ordinal);
        Assert.Same(cancelled, timeout.InnerException);
    }

    [Fact]
    public void The_callers_cancellation_comes_out_with_the_callers_token()
    {
        using var caller = new CancellationTokenSource();
        using RemoteDeadline deadline = Start(Limit, caller.Token);

        caller.Cancel();

        Assert.True(deadline.Token.IsCancellationRequested);
        Assert.False(deadline.IsExpired);
        Assert.Equal(0, _clock.Armed);
        var cancelled = Assert.IsType<OperationCanceledException>(
            deadline.Translate(new OperationCanceledException(deadline.Token))
        );
        Assert.Equal(caller.Token, cancelled.CancellationToken);
    }

    [Fact]
    public void The_first_of_the_two_is_the_one_reported()
    {
        using var late = new CancellationTokenSource();
        using RemoteDeadline expired = Start(Limit, late.Token);
        _clock.Advance(Limit);
        late.Cancel();
        Assert.True(expired.IsExpired);
        Assert.IsType<RemoteTimeoutException>(expired.Translate(new OperationCanceledException(expired.Token)));

        using var early = new CancellationTokenSource();
        using RemoteDeadline cancelled = Start(Limit, early.Token);
        early.Cancel();
        _clock.Advance(Limit);
        Assert.False(cancelled.IsExpired);
        Assert.IsType<OperationCanceledException>(cancelled.Translate(new OperationCanceledException(cancelled.Token)));
    }

    [Fact]
    public void A_caller_who_has_cancelled_already_gets_a_cancelled_token()
    {
        using RemoteDeadline deadline = Start(Limit, new CancellationToken(canceled: true));

        Assert.True(deadline.Token.IsCancellationRequested);
        Assert.False(deadline.IsExpired);
        Assert.Equal(0, _clock.Armed);
    }

    // A person may take longer over a password than the whole connect has.
    [Fact]
    public void The_clock_stands_while_a_callback_runs()
    {
        using RemoteDeadline deadline = Start(Limit);
        foreach (int seconds in new[] { 10, 15 })
        {
            _clock.Advance(TimeSpan.FromSeconds(seconds));
            deadline.Pause();
            _clock.Advance(TimeSpan.FromHours(1));
            Assert.False(deadline.Token.IsCancellationRequested);
            deadline.Resume();
        }

        _clock.Advance(TimeSpan.FromSeconds(5) - Tick);
        Assert.False(deadline.Token.IsCancellationRequested);
        _clock.Advance(Tick);
        Assert.True(deadline.IsExpired);
    }

    [Fact]
    public void The_caller_cancels_during_a_pause_too()
    {
        using var caller = new CancellationTokenSource();
        using RemoteDeadline deadline = Start(Limit, caller.Token);
        deadline.Pause();

        caller.Cancel();
        Assert.True(deadline.Token.IsCancellationRequested);

        deadline.Resume();
        _clock.Advance(Limit);
        Assert.False(deadline.IsExpired);
    }

    // The timer had fallen due when the pause began, and its callback comes while a person is being asked.
    [Fact]
    public void A_callback_of_the_timer_that_comes_late_ends_nothing_during_a_pause()
    {
        var clock = new ManualClock { DefersCallbacks = true };
        using var deadline = new RemoteDeadline(Limit, RemotePhase.Connecting, Endpoint, clock, CancellationToken.None);
        clock.Advance(Limit + TimeSpan.FromSeconds(1));
        deadline.Pause();

        clock.RunDeferred();
        Assert.False(deadline.Token.IsCancellationRequested);

        deadline.Resume();
        clock.Advance(TimeSpan.Zero);
        clock.RunDeferred();
        Assert.True(deadline.IsExpired);
    }

    // The timers of a system count in steps of their own and may call back before its clock says so.
    [Fact]
    public void A_callback_of_the_timer_that_comes_early_sets_it_again()
    {
        using RemoteDeadline deadline = Start(Limit);
        _clock.Advance(TimeSpan.FromSeconds(10));

        deadline.OnTimer();

        Assert.False(deadline.Token.IsCancellationRequested);
        _clock.Advance(TimeSpan.FromSeconds(20) - Tick);
        Assert.False(deadline.Token.IsCancellationRequested);
        _clock.Advance(Tick);
        Assert.True(deadline.IsExpired);
    }

    [Fact]
    public void Without_a_limit_the_caller_alone_cancels()
    {
        using var caller = new CancellationTokenSource();
        using RemoteDeadline deadline = Start(Timeout.InfiniteTimeSpan, caller.Token);
        Assert.Equal(0, _clock.Armed);

        deadline.Pause();
        deadline.Resume();
        _clock.Advance(TimeSpan.FromDays(100));
        Assert.False(deadline.Token.IsCancellationRequested);

        caller.Cancel();
        Assert.True(deadline.Token.IsCancellationRequested);
        Assert.False(deadline.IsExpired);
    }

    // A connect that failed while its callback was still being asked is over before the callback's flow resumes the clock.
    [Fact]
    public void Nothing_cancels_the_token_of_a_disposed_deadline()
    {
        var clock = new ManualClock { DefersCallbacks = true };
        using var caller = new CancellationTokenSource();
        var paused = new RemoteDeadline(Limit, RemotePhase.Connecting, Endpoint, clock, caller.Token);
        var due = new RemoteDeadline(Limit, RemotePhase.Connecting, Endpoint, clock, caller.Token);
        CancellationToken[] tokens = [paused.Token, due.Token];
        paused.Pause();
        clock.Advance(Limit);

        paused.Dispose();
        due.Dispose();
        paused.Resume();
        Assert.Equal(0, clock.Armed);
        clock.RunDeferred();
        caller.Cancel();

        Assert.All(tokens, token => Assert.False(token.IsCancellationRequested));
        Assert.False(due.IsExpired);
        due.Dispose();
    }

    [Fact]
    public void A_pause_is_never_nested()
    {
        using RemoteDeadline deadline = Start(Limit);

        Assert.Throws<InvalidOperationException>(deadline.Resume);
        deadline.Pause();
        Assert.Throws<InvalidOperationException>(deadline.Pause);
        deadline.Resume();
    }

    // On the clock of a system the callback has a thread of the pool, where an exception ends the process.
    [Fact]
    public void What_a_registration_throws_does_not_reach_the_timer()
    {
        using RemoteDeadline deadline = Start(Limit);
        bool reached = false;
        using CancellationTokenRegistration first = deadline.Token.Register(() => reached = true);
        using CancellationTokenRegistration second = deadline.Token.Register(() => throw new InvalidOperationException("route"));

        _clock.Advance(Limit);

        Assert.True(deadline.IsExpired);
        Assert.True(reached);
    }

    [Fact]
    public void A_cancellation_that_neither_asked_for_comes_back_as_it_is()
    {
        using RemoteDeadline deadline = Start(Limit);
        var foreign = new OperationCanceledException("the route's own");

        Assert.Same(foreign, deadline.Translate(foreign));
    }

    [Fact]
    public void A_negative_limit_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Start(TimeSpan.FromSeconds(-1)));

    private RemoteDeadline Start(TimeSpan limit, CancellationToken caller = default) =>
        new(limit, RemotePhase.Connecting, Endpoint, _clock, caller);
}
