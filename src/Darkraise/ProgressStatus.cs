namespace Darkraise;

/// <summary>
/// Represents the status of a progress operation.
/// </summary>
public enum ProgressStatus
{
    Unknown = 0,
    Started,
    Running,
    Completed,
    Paused,
    Cancelled,
    Failed,
    SubTaskRunning,
    SubTaskFinished,
}
