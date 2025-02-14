using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Darkraise;

public class Reporter(ProgressStatus status, string? task = null, double percentage = 0)
{
    public string Task { get; } = task ?? "Process";
    public ProgressStatus Status { get; } = status;
    public double Percentage { get; } = percentage;
    public string? AdditionalInfo { get; set; }
    public Dictionary<string, object> AdditionalData { get; set; } = [];

    public override string ToString()
    {
        return Status switch
        {
            ProgressStatus.Running => $"{Task}: {Math.Round(Percentage * 100, 2)}%",
            ProgressStatus.Canceled or ProgressStatus.Completed or ProgressStatus.Started => $"{Task} has been {Status}",
            ProgressStatus.Paused => $"{Task} is paused at {Math.Round(Percentage * 100, 2)}%",
            ProgressStatus.Failed => $"{Task} was failed due to unexpected error",
            ProgressStatus.SubTaskRunning => Task,
            _ => $"{Task}'s status is undetermined",
        };
    }

    public static readonly Reporter Completed = new(ProgressStatus.Completed);

    public static Reporter Complete([CallerMemberName] string? function = null)
    {
        return new(ProgressStatus.Completed, function ?? "Unknown");
    }

    public static Reporter Start([CallerMemberName] string? function = null)
    {
        return new(ProgressStatus.Started, function ?? "Unknown");
    }

    public static Reporter Faulted(string reason, [CallerMemberName] string? function = null)
    {
        return new(ProgressStatus.Failed, function ?? "Unknown") { AdditionalInfo = reason };
    }
}
