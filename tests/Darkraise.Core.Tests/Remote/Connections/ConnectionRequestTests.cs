using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

public sealed class ConnectionRequestTests
{
    private static readonly RemoteEndpoint Target = new("host.example", 22);
    private static readonly RemoteEndpoint Proxy = new("proxy.example", 1080);

    [Fact]
    public void A_request_needs_no_more_than_a_target()
    {
        var request = new ConnectionRequest(Target);

        Assert.Equal(Target, request.Target);
        Assert.Same(RemoteLimits.Default, request.Limits);
        Assert.Null(request.Logger);
        Assert.Null(request.Progress);
        Assert.Same(TimeProvider.System, request.Time);
        Assert.Null(request.Deadline);
    }

    // A route that goes on to another one hands the request on this way, its clock and its deadline included.
    [Fact]
    public void Another_target_keeps_the_rest_of_the_request()
    {
        var clock = new ManualClock();
        using var deadline = new RemoteDeadline(
            TimeSpan.FromSeconds(1),
            RemotePhase.Connecting,
            Target,
            clock,
            CancellationToken.None
        );
        var request = new ConnectionRequest(Target)
        {
            Limits = new RemoteLimits { MaxProxyResponseLength = 1_000 },
            Logger = new RecordingLogger(),
            Progress = new RecordingProgress(),
            Time = clock,
            Deadline = deadline,
        };

        ConnectionRequest next = request with { Target = Proxy };

        Assert.Equal(Proxy, next.Target);
        Assert.Equal(Target, request.Target);
        Assert.Same(request.Limits, next.Limits);
        Assert.Same(request.Logger, next.Logger);
        Assert.Same(request.Progress, next.Progress);
        Assert.Same(clock, next.Time);
        Assert.Same(deadline, next.Deadline);
    }

    [Fact]
    public void A_target_and_limits_are_not_null()
    {
        var request = new ConnectionRequest(Target);

        Assert.Throws<ArgumentNullException>(() => new ConnectionRequest(null!));
        Assert.Equal("Target", Assert.Throws<ArgumentNullException>(() => request with { Target = null! }).ParamName);
        Assert.Equal("Limits", Assert.Throws<ArgumentNullException>(() => request with { Limits = null! }).ParamName);
    }

    [Fact]
    public void Entering_a_phase_moves_the_deadline_on_and_tells_the_application()
    {
        var clock = new ManualClock();
        using var deadline = new RemoteDeadline(
            TimeSpan.FromSeconds(1),
            RemotePhase.Connecting,
            Target,
            clock,
            CancellationToken.None
        );
        var progress = new RecordingProgress();
        var request = new ConnectionRequest(Target) { Deadline = deadline, Progress = progress };

        request.Enter(RemotePhase.ProxyHandshake, Proxy);

        Assert.Equal(RemotePhase.ProxyHandshake, deadline.Phase);
        Assert.Equal([new RemoteProgress(RemotePhase.ProxyHandshake, Proxy)], progress.Steps);
        clock.Advance(TimeSpan.FromSeconds(1));
        var timeout = Assert.IsType<RemoteTimeoutException>(deadline.Translate(new OperationCanceledException(deadline.Token)));
        Assert.Equal(Proxy, timeout.Endpoint);
    }
}
