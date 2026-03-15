namespace Darkraise;

public static class ProgressExtensions
{
    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status)
    {
        progress?.Report(new(status));
    }

    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status, double percentage, string? task = null)
    {
        progress?.Report(new(status, percentage, task));
    }

    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status, double percentage)
    {
        progress?.Report(new(status, percentage));
    }

    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status, string task)
    {
        progress?.Report(new(status, Task: task));
    }
}
