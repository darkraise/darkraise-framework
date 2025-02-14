namespace Darkraise;

public enum ProgressStatus
{
    Unknown = 0,
    Started,
    Running,
    Completed,
    Paused,
    Canceled,
    Failed,
    SubTaskRunning,
    SubTaskFinished,
}
