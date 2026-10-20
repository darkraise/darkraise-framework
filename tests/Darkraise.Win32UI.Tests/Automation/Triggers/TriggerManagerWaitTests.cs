using System.Diagnostics;
using Darkraise.Win32UI.Automation.Triggers;
using static Darkraise.Win32UI.Tests.Automation.Triggers.TriggerTesting;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[Collection("TriggerManagerThread")]
public class TriggerManagerWaitTests
{
    [Fact]
    public void AnIdleManager_BlocksInItsWait()
    {
        using var manager = new TriggerManager();
        manager.RunAsync();
        Until(() => manager.IsWaiting, "the wait");
        var before = manager.WaitCount;

        Thread.Sleep(300);

        Assert.True(manager.IsWaiting);
        Assert.InRange(manager.WaitCount - before, 0, 2);
    }

    [Fact]
    public void AnEnqueuedAction_WakesTheWait_AndRuns()
    {
        using var manager = new TriggerManager(new TriggerOptions { UseThreadPool = false });
        using var ran = new ManualResetEventSlim();
        manager.RunAsync();
        Until(() => manager.IsWaiting, "the wait");

        manager.EnqueueForTest(ran.Set);

        Assert.True(ran.Wait(TimeSpan.FromSeconds(5)), "the action never ran");
    }

    [Fact]
    public void Stop_WhileWaiting_ReturnsPromptly()
    {
        var manager = new TriggerManager();
        manager.RunAsync();
        Until(() => manager.IsWaiting, "the wait");

        var clock = Stopwatch.StartNew();
        manager.Stop();

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"Stop took {clock.Elapsed}");
        manager.Dispose();
    }

    [Fact]
    public void Stop_RightAfterRunAsync_EndsTheLoop()
    {
        for (var i = 0; i < 20; i++)
        {
            var manager = new TriggerManager();
            manager.RunAsync();
            var clock = Stopwatch.StartNew();
            manager.Stop();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"Stop took {clock.Elapsed} on start {i}");
            manager.Dispose();
        }
    }
}
