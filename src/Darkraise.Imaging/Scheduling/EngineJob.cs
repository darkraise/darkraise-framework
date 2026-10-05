namespace Darkraise.Imaging.Scheduling;

public enum JobLane
{
    Interactive = 0,
    Refine = 1,
    Background = 2,
}

internal readonly struct EngineJobContext(
    WorkerPool pool,
    JobLane lane,
    CancellationToken cancellation
)
{
    public CancellationToken Cancellation { get; } = cancellation;
    public bool ShouldYield =>
        Lane != JobLane.Interactive && Pool.HasQueuedWork(JobLane.Interactive);
    internal WorkerPool Pool { get; } = pool;
    internal JobLane Lane { get; } = lane;
}

internal interface IEngineJob
{
    JobLane Lane { get; }
    bool RunSlice(in EngineJobContext ctx); // true = finished, false = requeue
}

internal static class EngineJob
{
    public static IEngineJob FromAction(JobLane lane, Action<EngineJobContext> action) =>
        new DelegateJob(
            lane,
            ctx =>
            {
                action(ctx);
                return true;
            }
        );

    public static IEngineJob Sliced(JobLane lane, Func<EngineJobContext, bool> slice) =>
        new DelegateJob(lane, slice);

    private sealed class DelegateJob(JobLane lane, Func<EngineJobContext, bool> slice) : IEngineJob
    {
        public JobLane Lane => lane;

        public bool RunSlice(in EngineJobContext ctx) => slice(ctx);
    }
}
