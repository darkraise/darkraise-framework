using System.Diagnostics;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[CollectionDefinition("TriggerManagerThread", DisableParallelization = true)]
public class TriggerManagerThreadCollectionDefinition;

[Collection("TriggerManagerThread")]
public class TriggerManagerStopTests
{
    [Fact]
    public void Stop_FromAnActionOnTheMessageThread_DoesNotWaitForItself()
    {
        using var manager = new TriggerManager(new TriggerOptions { UseThreadPool = false });
        using var done = new ManualResetEventSlim();
        var elapsed = TimeSpan.MaxValue;
        manager.RunAsync();

        manager.EnqueueForTest(() =>
        {
            var clock = Stopwatch.StartNew();
            manager.Stop();
            elapsed = clock.Elapsed;
            done.Set();
        });

        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "the action never ran");
        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"Stop took {elapsed}");
    }
}
