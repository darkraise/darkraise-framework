namespace Darkraise.Imaging.Scheduling;

public enum JobLane
{
    Interactive = 0,
    Refine = 1,
    Background = 2,
}

internal readonly struct EngineJobContext(WorkerPool pool, JobLane lane, CancellationToken cancellation)
{
    public CancellationToken Cancellation { get; } = cancellation;
    public bool ShouldYield => Lane != JobLane.Interactive && Pool.HasQueuedWork(JobLane.Interactive);
    internal WorkerPool Pool { get; } = pool;
    internal JobLane Lane { get; } = lane;
}

internal interface IEngineJob
{
    JobLane Lane { get; }
    bool RunSlice(in EngineJobContext ctx); // true = finished, false = requeue

    // Called instead of any further slice when the pool is disposed with the job still queued.
    void Abandon(Exception reason);
}

internal static class EngineJob
{
    // A job that something waits for, or that owns a pin, passes `abandoned`: without it a disposed pool drops the
    // job silently and nothing completes the wait or releases the pin.
    public static IEngineJob FromAction(JobLane lane, Action<EngineJobContext> action, Action<Exception>? abandoned = null) =>
        new DelegateJob(
            lane,
            ctx =>
            {
                action(ctx);
                return true;
            },
            abandoned
        );

    public static IEngineJob Sliced(JobLane lane, Func<EngineJobContext, bool> slice, Action<Exception>? abandoned = null) =>
        new DelegateJob(lane, slice, abandoned);

    private sealed class DelegateJob(JobLane lane, Func<EngineJobContext, bool> slice, Action<Exception>? abandoned) : IEngineJob
    {
        public JobLane Lane => lane;

        public bool RunSlice(in EngineJobContext ctx) => slice(ctx);

        public void Abandon(Exception reason) => abandoned?.Invoke(reason);
    }
}
