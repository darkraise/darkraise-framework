using Darkraise.Imaging.Scheduling;
using Xunit;

namespace Darkraise.Imaging.Tests.Scheduling;

// Occupies every worker of an engine until disposed, so whatever is started meanwhile stays queued.
internal sealed class HeldWorkers : IDisposable
{
    private readonly ManualResetEventSlim _release = new();

    public HeldWorkers(EngineRuntime engine)
    {
        using var held = new CountdownEvent(engine.Workers.ThreadCount);
        for (int i = 0; i < engine.Workers.ThreadCount; i++)
        {
            engine.Workers.Enqueue(
                EngineJob.FromAction(
                    JobLane.Interactive,
                    _ =>
                    {
                        held.Signal();
                        _release.Wait(CancellationToken.None);
                    }
                ),
                CancellationToken.None
            );
        }
        Assert.True(held.Wait(HangGuard.Timeout, TestContext.Current.CancellationToken));
    }

    // The event is left to the collector: a worker may still be inside its Wait.
    public void Dispose() => _release.Set();
}
