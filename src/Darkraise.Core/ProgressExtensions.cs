using System;

namespace Darkraise;

public static class ProgressExtensions
{
    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status)
    {
        progress?.Report(new Reporter(status, null));
    }

    public static void Report(
        this IProgress<Reporter>? progress,
        ProgressStatus status,
        string? task = null,
        double percentage = 0
    )
    {
        progress?.Report(new Reporter(status, task, percentage));
    }

    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status, double percentage = 0)
    {
        progress?.Report(new Reporter(status, null, percentage));
    }
}
