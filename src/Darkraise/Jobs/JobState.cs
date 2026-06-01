namespace Darkraise.Jobs;

/// <summary>
/// Represents the state of a background job.
/// </summary>
public enum JobState
{
    Enqueued,
    Scheduled,
    Processing,
    Succeeded,
    Failed,
    Deleted,
    AwaitingParent,
}
