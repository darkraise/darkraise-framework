namespace Darkraise.Tests.Win32UI;

using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;

public class ForwardedArgumentsTests
{
    private sealed class RecordingApp : DarkraiseApplication
    {
        public List<string[]> Forwarded { get; } = [];

        protected override void ConfigureServices(IServiceRegistry services) { }

        protected override void OnArgumentsForwarded(IReadOnlyList<string> args) => Forwarded.Add([.. args]);
    }

    [Fact]
    public void AnApplicationThatNeverRanHasNoArguments()
    {
        Assert.Empty(new RecordingApp().Arguments);
    }

    [Fact]
    public void ForwardingIsOffByDefault()
    {
        Assert.False(new ApplicationConfiguration().ForwardArguments);
    }

    [Fact]
    public void Dispatch_WithArguments_ReachesOnArgumentsForwarded()
    {
        var app = new RecordingApp();

        app.DispatchForwardedArguments(["a.png", "b.png"]);

        Assert.Equal(new[] { new[] { "a.png", "b.png" } }, app.Forwarded);
    }

    [Fact]
    public void Dispatch_WithNoArguments_DoesNotCallOnArgumentsForwarded()
    {
        var app = new RecordingApp();

        app.DispatchForwardedArguments([]);

        Assert.Empty(app.Forwarded);
    }

    [Fact]
    public void ForwardsBeforeStartup_AreHeld_ThenDispatchedInArrivalOrder()
    {
        var app = new RecordingApp();

        app.ReceiveForwardedArguments(["first.png"]);
        app.ReceiveForwardedArguments(["second.png"]);
        Assert.Empty(app.Forwarded);

        app.ReleaseHeldForwards();

        Assert.Equal(new[] { new[] { "first.png" }, new[] { "second.png" } }, app.Forwarded);
    }

    private sealed class ReenteringApp : DarkraiseApplication
    {
        public List<string> Events { get; } = [];

        protected override void ConfigureServices(IServiceRegistry services) { }

        protected override void OnArgumentsForwarded(IReadOnlyList<string> args)
        {
            Events.Add($"enter {args[0]}");
            if (args[0] == "first.png")
                ReceiveForwardedArguments(["second.png"]);
            Events.Add($"leave {args[0]}");
        }
    }

    [Fact]
    public void AForwardArrivingInsideAHandler_WaitsForTheHandlerToFinish()
    {
        var app = new ReenteringApp();
        app.ReleaseHeldForwards();

        app.ReceiveForwardedArguments(["first.png"]);

        Assert.Equal(["enter first.png", "leave first.png", "enter second.png", "leave second.png"], app.Events);
    }

    [Fact]
    public void ForwardsAfterStartup_DispatchAtOnce()
    {
        var app = new RecordingApp();
        app.ReleaseHeldForwards();

        app.ReceiveForwardedArguments(["late.png"]);

        Assert.Equal(new[] { new[] { "late.png" } }, app.Forwarded);
    }
}
