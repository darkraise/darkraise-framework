namespace Darkraise;

public static class ProgressExtensions
{
    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status)
    {
        progress?.Report(new(status));
    }

    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status, double percentage, string message)
    {
        progress?.Report(new(status, percentage, message));
    }

    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status, double percentage)
    {
        progress?.Report(new(status, percentage));
    }

    public static void Report(this IProgress<Reporter>? progress, ProgressStatus status, string message)
    {
        progress?.Report(new(status, 0, message));
    }
}
