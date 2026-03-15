using System.Runtime.CompilerServices;

namespace Darkraise;

/// <summary>
/// Represents progress information for an operation.
/// </summary>
public record Reporter(
    ProgressStatus Status,
    double Percentage = 0,
    string? Task = null,
    string? Message = null,
    Dictionary<string, object>? AdditionalData = null)
{
    /// <summary>
    /// A pre-created completed reporter instance.
    /// </summary>
    public static readonly Reporter Completed = new(ProgressStatus.Completed);

    /// <summary>
    /// Creates a completed reporter.
    /// </summary>
    public static Reporter Complete([CallerMemberName] string? task = null)
        => new(ProgressStatus.Completed, 1.0, task);

    /// <summary>
    /// Creates a started reporter.
    /// </summary>
    public static Reporter Start([CallerMemberName] string? task = null)
        => new(ProgressStatus.Started, 0, task);

    /// <summary>
    /// Creates a running reporter with the specified percentage.
    /// </summary>
    public static Reporter Running(double percentage, [CallerMemberName] string? task = null)
        => new(ProgressStatus.Running, percentage, task);

    /// <summary>
    /// Creates a failed reporter with the specified reason.
    /// </summary>
    public static Reporter Faulted(string reason, [CallerMemberName] string? task = null)
        => new(ProgressStatus.Failed, Task: task, Message: reason);

    /// <summary>
    /// Creates a paused reporter.
    /// </summary>
    public static Reporter Pause(double percentage, [CallerMemberName] string? task = null)
        => new(ProgressStatus.Paused, percentage, task);

    /// <inheritdoc />
    public override string ToString()
    {
        string taskName = Task ?? "Process";
        return Status switch
        {
            ProgressStatus.Running => $"{taskName}: {Math.Round(Percentage * 100, 2)}%",
            ProgressStatus.Cancelled or ProgressStatus.Completed or ProgressStatus.Started
                => $"{taskName} has been {Status}",
            ProgressStatus.Paused => $"{taskName} is paused at {Math.Round(Percentage * 100, 2)}%",
            ProgressStatus.Failed => $"{taskName} failed: {Message ?? "unexpected error"}",
            ProgressStatus.SubTaskRunning => taskName,
            ProgressStatus.SubTaskFinished => $"{taskName} finished",
            _ => $"{taskName}'s status is undetermined",
        };
    }
}
